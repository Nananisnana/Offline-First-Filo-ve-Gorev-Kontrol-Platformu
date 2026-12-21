"""Outbox: ajanın veri merkezli çekirdeği (ADR-05, store-and-forward).

Sampler, kural motoru ve komut yürütücü birbirini çağırmaz; hepsi buraya yazar, yalnız ``Uplink``
okur. Kayıt diskte (SQLite, WAL) durduğu için ağ kesintisi ya da süreç çökmesi veri kaybettirmez.

Kurallar:

- Her telemetri örneği ve her olay kalıcı bir sıra numarası alır (``kv`` tablosundaki
  ``telemetry_seq`` / ``event_seq``). Yeniden başlatmada sayaç kaldığı yerden sürer; sunucu boşluğu
  ``seq - lag(seq) = 1`` ile denetler.
- Satır, broker PUBACK verene kadar silinmez (``acked=0``). Onaylananlar 60 sn'de bir temizlenir.
- Onaysız telemetri tavanı aşarsa en eski telemetri silinir ve ``DataDropped{fromSeq,toSeq}`` olayı
  yazılır. Olaylar ve komut onayları asla silinmez.
- Bütün yazımlar tek kilitle sıralanır: sayaç artışı ile satır ekleme aynı işlemde (transaction) olur.
- Yazımlar ``asyncio.shield`` ile korunur: çağıran iptal edilse de (ör. bağlantı koptu, yoldaki
  gönderim iptal edildi) başlamış işlem yarıda kalmaz; bellek içi sayaçlar diskle tutarlı kalır.
"""

from __future__ import annotations

import asyncio
import time
from collections.abc import Callable, Mapping, Sequence
from dataclasses import dataclass
from pathlib import Path
from typing import Any

import aiosqlite
import structlog

from fleet_agent.models import AgentEvent, CommandAck, EventRecord, SampleRecord, TelemetrySample

log = structlog.get_logger("outbox")

KIND_TELEMETRY = "telemetry"
KIND_EVENT = "event"
KIND_CMD_ACK = "cmd_ack"
PRIORITY_KINDS: tuple[str, ...] = (KIND_EVENT, KIND_CMD_ACK)

DEFAULT_TELEMETRY_CAP = 100_000
TELEMETRY_BATCH = 200
EVENT_BATCH = 50

EVENT_DATA_DROPPED = "DataDropped"

_SCHEMA = """
CREATE TABLE IF NOT EXISTS outbox (
    seq INTEGER PRIMARY KEY AUTOINCREMENT,
    kind TEXT NOT NULL,                      -- telemetry | event | cmd_ack
    payload TEXT NOT NULL,
    created_at REAL NOT NULL,
    acked INTEGER NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS ix_outbox_pending ON outbox(acked, kind, seq);
CREATE TABLE IF NOT EXISTS kv (key TEXT PRIMARY KEY, value TEXT);
CREATE TABLE IF NOT EXISTS processed_commands (
    cmd_id TEXT PRIMARY KEY, status TEXT, ack TEXT, processed_at REAL
);
"""


@dataclass(frozen=True, slots=True)
class OutboxRow:
    seq: int
    """Outbox satır numarası (yerel; telemetri/olay ``seq``'inden farklıdır)."""
    kind: str
    payload: str


@dataclass(frozen=True, slots=True)
class Batch:
    """Tek bir MQTT mesajına dönüşecek satırlar. Hepsi aynı türdendir."""

    kind: str
    rows: tuple[OutboxRow, ...]

    @property
    def ids(self) -> list[int]:
        return [r.seq for r in self.rows]

    @property
    def last_id(self) -> int:
        return self.rows[-1].seq

    def __len__(self) -> int:
        return len(self.rows)


class OutboxClosedError(RuntimeError):
    pass


class Outbox:
    def __init__(
        self,
        path: Path,
        *,
        telemetry_cap: int = DEFAULT_TELEMETRY_CAP,
        clock: Callable[[], float] = time.time,
    ) -> None:
        if telemetry_cap < 1:
            raise ValueError("telemetry_cap >= 1 olmalı")
        self.path = path
        self.telemetry_cap = telemetry_cap
        self._drop_chunk = max(1, telemetry_cap // 100)
        self._clock = clock
        self._db: aiosqlite.Connection | None = None
        self._lock = asyncio.Lock()
        self._telemetry_seq = 0
        self._event_seq = 0
        self._pending: dict[str, int] = {}
        self.dropped_total = 0
        self.changed = asyncio.Event()
        """Yeni satır eklenince kurulur; boşaltıcı boşta beklerken bununla uyanır."""

    # --- Yaşam döngüsü -------------------------------------------------------------------------

    async def open(self) -> None:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        db = await aiosqlite.connect(self.path)
        await db.execute("PRAGMA journal_mode=WAL")
        await db.execute("PRAGMA synchronous=NORMAL")
        await db.executescript(_SCHEMA)
        await db.commit()
        self._db = db
        self._telemetry_seq = await self._read_counter("telemetry_seq")
        self._event_seq = await self._read_counter("event_seq")
        self._pending = {kind: 0 for kind in (KIND_TELEMETRY, *PRIORITY_KINDS)}
        async with db.execute("SELECT kind, COUNT(*) FROM outbox WHERE acked = 0 GROUP BY kind") as cur:
            async for kind, count in cur:
                self._pending[str(kind)] = int(count)
        log.info(
            "outbox_opened",
            path=str(self.path),
            telemetry_seq=self._telemetry_seq,
            event_seq=self._event_seq,
            pending=self.pending_count,
        )

    async def close(self) -> None:
        async with self._lock:  # süren yazım bitsin
            if self._db is not None:
                await self._db.close()
                self._db = None

    async def __aenter__(self) -> Outbox:
        await self.open()
        return self

    async def __aexit__(self, *_: object) -> None:
        await self.close()

    @property
    def db(self) -> aiosqlite.Connection:
        if self._db is None:
            raise OutboxClosedError(str(self.path))
        return self._db

    # --- Durum ---------------------------------------------------------------------------------

    @property
    def last_telemetry_seq(self) -> int:
        return self._telemetry_seq

    @property
    def last_event_seq(self) -> int:
        return self._event_seq

    @property
    def pending_count(self) -> int:
        return sum(self._pending.values())

    @property
    def pending_telemetry(self) -> int:
        return self._pending.get(KIND_TELEMETRY, 0)

    # --- Yazma ---------------------------------------------------------------------------------

    async def add_sample(self, sample: TelemetrySample) -> SampleRecord:
        """Örneğe kalıcı ``seq`` verir ve diske yazar (Sampler'ın hedefi). Ağdan bağımsızdır."""
        return await asyncio.shield(self._add_sample(sample))

    async def add_event(
        self, event_type: str, data: dict[str, Any], occurred_at: int | None = None
    ) -> EventRecord:
        return await asyncio.shield(self._add_event(event_type, data, occurred_at))

    async def add_events(
        self, events: Sequence[AgentEvent], *, kv: Mapping[str, str] | None = None
    ) -> list[EventRecord]:
        """Olayları (kendi ``eventId`` ve ``occurredAt`` değerleriyle) ve isteğe bağlı ``kv``
        kayıtlarını tek işlemde yazar. Kural motoru alarm olayıyla kural durumunu birlikte saklar."""
        return await asyncio.shield(self._add_events(list(events), dict(kv or {})))

    async def add_cmd_ack(self, ack: CommandAck) -> None:
        await asyncio.shield(self._add_cmd_ack(ack))

    async def get_kv(self, key: str) -> str | None:
        async with self._lock, self.db.execute("SELECT value FROM kv WHERE key = ?", (key,)) as cur:
            row = await cur.fetchone()
        return None if row is None else str(row[0])

    async def _add_sample(self, sample: TelemetrySample) -> SampleRecord:
        async with self._lock:
            seq = self._telemetry_seq + 1
            record = SampleRecord(seq=seq, ts=sample.ts, m=sample.m)
            try:
                await self._insert(KIND_TELEMETRY, record.model_dump_json())
                await self._set_counter("telemetry_seq", seq)
                dropped, drop_event_seq = await self._enforce_cap()
                await self.db.commit()
            except BaseException:
                await self._rollback()
                raise
            self._telemetry_seq = seq
            self._pending[KIND_TELEMETRY] += 1 - dropped
            if drop_event_seq is not None:
                self._event_seq = drop_event_seq
                self._pending[KIND_EVENT] += 1
                self.dropped_total += dropped
        self.changed.set()
        return record

    async def _add_event(self, event_type: str, data: dict[str, Any], occurred_at: int | None) -> EventRecord:
        async with self._lock:
            record = self._new_event(event_type, data, occurred_at, seq=self._event_seq + 1)
            try:
                await self._insert(KIND_EVENT, record.to_json())
                await self._set_counter("event_seq", record.seq)
                await self.db.commit()
            except BaseException:
                await self._rollback()
                raise
            self._event_seq = record.seq
            self._pending[KIND_EVENT] += 1
        self.changed.set()
        return record

    async def _add_events(self, events: list[AgentEvent], kv: dict[str, str]) -> list[EventRecord]:
        async with self._lock:
            seq = self._event_seq
            records: list[EventRecord] = []
            try:
                for event in events:
                    seq += 1
                    record = EventRecord(seq=seq, **event.model_dump())
                    await self._insert(KIND_EVENT, record.to_json())
                    records.append(record)
                if records:
                    await self._set_counter("event_seq", seq)
                for key, value in kv.items():
                    await self._set_kv(key, value)
                await self.db.commit()
            except BaseException:
                await self._rollback()
                raise
            self._event_seq = seq
            self._pending[KIND_EVENT] += len(records)
        if records:
            self.changed.set()
        return records

    async def _add_cmd_ack(self, ack: CommandAck, *, record: bool = False) -> None:
        async with self._lock:
            try:
                if record:
                    await self.db.execute(
                        "INSERT INTO processed_commands (cmd_id, status, ack, processed_at) "
                        "VALUES (?, ?, ?, ?) "
                        "ON CONFLICT (cmd_id) DO UPDATE SET status = excluded.status, ack = excluded.ack, "
                        "processed_at = excluded.processed_at",
                        (ack.cmd_id, ack.status.value, ack.to_json(), self._clock()),
                    )
                await self._insert(KIND_CMD_ACK, ack.to_json())
                await self.db.commit()
            except BaseException:
                await self._rollback()
                raise
            self._pending[KIND_CMD_ACK] += 1
        self.changed.set()

    # --- İşlenmiş komutlar (CommandExecutor) ---------------------------------------------------

    async def record_cmd_ack(self, ack: CommandAck) -> None:
        """Komutun son durumunu ``processed_commands``'a yazar ve onayı kuyruğa koyar; ikisi tek işlemde.

        Böylece "komut işlendi" kaydı ile gönderilecek onay hiçbir an ayrışmaz: süreç arada çökse
        ya ikisi de vardır ya hiçbiri.
        """
        await asyncio.shield(self._add_cmd_ack(ack, record=True))

    async def processed_command(self, cmd_id: str) -> CommandAck | None:
        """Bu komut daha önce işlendiyse en son onayı (tekrar teslimde yürütmemek için)."""
        async with (
            self._lock,
            self.db.execute("SELECT ack FROM processed_commands WHERE cmd_id = ?", (cmd_id,)) as cur,
        ):
            row = await cur.fetchone()
        return CommandAck.model_validate_json(row[0]) if row else None

    # --- Okuma ve onay (yalnız Uplink) ---------------------------------------------------------

    async def next_batch(self, *, after_priority: int = 0, after_telemetry: int = 0) -> Batch | None:
        """Gönderilecek sıradaki toplu mesaj: önce olaylar ve komut onayları, sonra telemetri.

        ``after_*`` imleçleri, o an yolda olan (gönderilmiş ama onayı beklenen) satırları atlamak
        içindir. Olaylar en çok ``EVENT_BATCH``'lik, telemetri en çok ``TELEMETRY_BATCH``'lik gruplanır;
        her komut onayı ayrı mesajdır. Kilit altında okur: yarım kalmış bir yazımın satırını görmez.
        """
        async with self._lock:
            return await self._next_batch(after_priority, after_telemetry)

    async def _next_batch(self, after_priority: int, after_telemetry: int) -> Batch | None:
        async with self.db.execute(
            "SELECT seq, kind, payload FROM outbox WHERE acked = 0 AND kind IN (?, ?) AND seq > ? "
            "ORDER BY seq LIMIT ?",
            (*PRIORITY_KINDS, after_priority, EVENT_BATCH),
        ) as cur:
            priority = [OutboxRow(int(s), str(k), str(p)) for s, k, p in await cur.fetchall()]
        if priority:
            first = priority[0]
            if first.kind == KIND_CMD_ACK:
                return Batch(KIND_CMD_ACK, (first,))
            events: list[OutboxRow] = []
            for row in priority:
                if row.kind != KIND_EVENT:
                    break
                events.append(row)
            return Batch(KIND_EVENT, tuple(events))

        async with self.db.execute(
            "SELECT seq, kind, payload FROM outbox WHERE acked = 0 AND kind = ? AND seq > ? "
            "ORDER BY seq LIMIT ?",
            (KIND_TELEMETRY, after_telemetry, TELEMETRY_BATCH),
        ) as cur:
            telemetry = [OutboxRow(int(s), str(k), str(p)) for s, k, p in await cur.fetchall()]
        return Batch(KIND_TELEMETRY, tuple(telemetry)) if telemetry else None

    async def mark_acked(self, batch: Batch) -> None:
        """Broker PUBACK verdi: satırlar artık gönderilmiş sayılır (silme ``purge_acked``'de)."""
        await asyncio.shield(self._mark_acked(batch))

    async def _mark_acked(self, batch: Batch) -> None:
        ids = batch.ids
        async with self._lock:
            placeholders = ",".join("?" * len(ids))
            try:
                cur = await self.db.execute(
                    f"UPDATE outbox SET acked = 1 WHERE acked = 0 AND seq IN ({placeholders})", ids
                )
                await self.db.commit()
            except BaseException:
                await self._rollback()
                raise
            # Yolda iken tavan yüzünden silinmiş satırlar sayılmaz (rowcount yalnız güncellenenler).
            self._pending[batch.kind] = max(0, self._pending[batch.kind] - max(cur.rowcount, 0))

    async def purge_acked(self) -> int:
        async with self._lock:
            cur = await self.db.execute("DELETE FROM outbox WHERE acked = 1")
            await self.db.commit()
            return max(cur.rowcount, 0)

    # --- İç işler ------------------------------------------------------------------------------

    async def _enforce_cap(self) -> tuple[int, int | None]:
        """Tavan aşıldıysa en eski onaysız telemetriyi siler ve ``DataDropped`` olayı ekler.

        Her aşımda tek satır değil ``telemetry_cap // 100``'lük bir parça silinir; böylece tavanda
        her örnek için ayrı olay üretilmez. Döndürür: (silinen telemetri sayısı, olayın seq'i | None).
        Çağıranın işlemi (transaction) içinde çalışır; bellek içi sayaçları çağıran günceller.
        """
        over = self._pending[KIND_TELEMETRY] + 1 - self.telemetry_cap
        if over <= 0:
            return 0, None
        drop_n = max(over, self._drop_chunk)
        async with self.db.execute(
            "SELECT MAX(seq), MIN(json_extract(payload, '$.seq')), MAX(json_extract(payload, '$.seq')), "
            "COUNT(*) FROM (SELECT seq, payload FROM outbox WHERE acked = 0 AND kind = ? "
            "ORDER BY seq LIMIT ?)",
            (KIND_TELEMETRY, drop_n),
        ) as cur:
            row = await cur.fetchone()
        if row is None or not row[3]:
            return 0, None
        last_row, from_seq, to_seq, count = (int(v) for v in row)
        await self.db.execute(
            "DELETE FROM outbox WHERE acked = 0 AND kind = ? AND seq <= ?", (KIND_TELEMETRY, last_row)
        )
        event = self._new_event(
            EVENT_DATA_DROPPED,
            {"fromSeq": from_seq, "toSeq": to_seq, "count": count, "reason": "outbox_cap"},
            None,
            seq=self._event_seq + 1,
        )
        await self._insert(KIND_EVENT, event.to_json())
        await self._set_counter("event_seq", event.seq)
        log.warning(
            "telemetry_dropped", from_seq=from_seq, to_seq=to_seq, count=count, cap=self.telemetry_cap
        )
        return count, event.seq

    def _new_event(
        self, event_type: str, data: dict[str, Any], occurred_at: int | None, *, seq: int
    ) -> EventRecord:
        at = occurred_at if occurred_at is not None else int(self._clock() * 1000)
        return EventRecord(seq=seq, type=event_type, occurred_at=at, data=data)

    async def _rollback(self) -> None:
        """Yarım kalan işlemi geri alır; aksi halde sonraki commit yarım satırları da yazardı."""
        if self._db is not None:
            try:
                await self._db.rollback()
            except Exception:
                log.exception("outbox_rollback_failed")

    async def _insert(self, kind: str, payload: str) -> None:
        await self.db.execute(
            "INSERT INTO outbox (kind, payload, created_at) VALUES (?, ?, ?)",
            (kind, payload, self._clock()),
        )

    async def _read_counter(self, key: str) -> int:
        async with self.db.execute("SELECT value FROM kv WHERE key = ?", (key,)) as cur:
            row = await cur.fetchone()
        return int(row[0]) if row else 0

    async def _set_counter(self, key: str, value: int) -> None:
        await self._set_kv(key, str(value))

    async def _set_kv(self, key: str, value: str) -> None:
        await self.db.execute(
            "INSERT INTO kv (key, value) VALUES (?, ?) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
            (key, value),
        )
