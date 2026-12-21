"""Kayıt oynatıcı adaptör: kayıtlı bir CSV telemetri dosyasını oynatır (ikinci araç türü, ADR-08).

Yalnız ``TelemetrySource``'u gerçekler: kayıt oynatıcı görev yürütemez ve güvenli eylem uygulayamaz,
bu yüzden o arayüzleri hiç almaz (ISP). Yetenek listesi bundan türetilir (``["telemetry"]``);
görev ya da acil komut gelirse ``CommandExecutor`` onu ``rejected/unsupported`` ile reddeder,
bu sınıfta "desteklenmiyor" istisnası yoktur (LSP).

Oynatma zamana bağlıdır: ``start()``'tan bu yana geçen süre kaydın içindeki konumu belirler, kayıt
sonuna gelince başa döner. Örnekleme aralığı ne olursa olsun kayıt gerçek hızında oynar. Zaman
damgası kayıttaki değil şimdiki saattir ve ardışık okumalarda kesin artar (sözleşme).

CSV sütunları: ``t_offset_s, battery_pct, depth_m, heading_deg, speed_mps, pos_x, pos_y, temp_c``.
"""

from __future__ import annotations

import bisect
import csv
import itertools
import math
import time
from collections.abc import Callable, Sequence
from dataclasses import dataclass
from pathlib import Path

from fleet_agent.config import AgentSettings
from fleet_agent.models import METRIC_NAMES, Metrics, TelemetrySample
from fleet_agent.ports import TelemetrySource

Clock = Callable[[], float]  # epoch saniye

DEFAULT_RECORDING = "pool_run_01.csv"
COLUMNS: tuple[str, ...] = ("t_offset_s", *METRIC_NAMES)


class RecordingError(ValueError):
    """Kayıt dosyası okunamıyor ya da biçimi yanlış (açılışta, anlaşılır mesajla)."""


@dataclass(frozen=True)
class RecordedRow:
    t_offset_s: float
    metrics: Metrics


def load_recording(path: Path) -> list[RecordedRow]:
    """CSV'yi okur ve doğrular: başlık birebir ``COLUMNS``, sayılar sonlu, ``t_offset_s`` kesin artan."""
    try:
        with path.open(newline="", encoding="utf-8") as f:
            reader = csv.reader(f)
            header = next(reader, None)
            if header is None or tuple(h.strip() for h in header) != COLUMNS:
                raise RecordingError(f"{path.name}: başlık {','.join(COLUMNS)} olmalı, gelen: {header}")
            rows: list[RecordedRow] = []
            for line_no, raw in enumerate(reader, start=2):
                if not raw:
                    continue
                rows.append(_parse_row(path.name, line_no, raw))
    except OSError as exc:
        raise RecordingError(f"Kayıt dosyası okunamadı: {path} ({exc.strerror})") from exc
    if not rows:
        raise RecordingError(f"{path.name}: hiç satır yok")
    for prev, cur in itertools.pairwise(rows):
        if cur.t_offset_s <= prev.t_offset_s:
            raise RecordingError(
                f"{path.name}: t_offset_s kesin artmalı ({prev.t_offset_s} → {cur.t_offset_s})"
            )
    return rows


def _parse_row(name: str, line_no: int, raw: list[str]) -> RecordedRow:
    if len(raw) != len(COLUMNS):
        raise RecordingError(f"{name}:{line_no}: {len(COLUMNS)} sütun bekleniyordu, {len(raw)} geldi")
    try:
        values = [float(v) for v in raw]
    except ValueError as exc:
        raise RecordingError(f"{name}:{line_no}: sayı olmayan değer ({exc})") from exc
    if not all(math.isfinite(v) for v in values):
        raise RecordingError(f"{name}:{line_no}: sonlu olmayan değer")
    offset, *metrics = values
    return RecordedRow(offset, Metrics(**dict(zip(METRIC_NAMES, metrics, strict=True))))


class ReplayAdapter(TelemetrySource):
    """Kayıtlı telemetriyi döngü halinde oynatır (Strategy'nin ikinci gerçeklemesi; Adapter: CSV satırı →
    ``TelemetrySample``)."""

    name = "replay"

    def __init__(self, rows: Sequence[RecordedRow], *, clock: Clock = time.time) -> None:
        if not rows:
            raise RecordingError("Boş kayıt oynatılamaz")
        self._rows = list(rows)
        self._offsets = [r.t_offset_s for r in self._rows]
        # Döngü süresi: son satırdan sonra bir adım daha (başa dönünce son ve ilk kare üst üste binmez)
        step = self._offsets[-1] - self._offsets[-2] if len(self._offsets) > 1 else 1.0
        self.duration_s = self._offsets[-1] - self._offsets[0] + step
        self._clock = clock
        self._t0: float | None = None
        self._last_ts_ms = 0

    @classmethod
    def from_settings(cls, settings: AgentSettings) -> ReplayAdapter:
        return cls(load_recording(settings.recordings_dir / (settings.recording or DEFAULT_RECORDING)))

    async def start(self) -> None:
        self._t0 = self._clock()

    async def stop(self) -> None:
        self._t0 = None

    def row_at(self, elapsed_s: float) -> RecordedRow:
        """``start()``'tan ``elapsed_s`` saniye sonra oynatılan satır (kaydın sonunda başa döner)."""
        position = self._offsets[0] + (max(0.0, elapsed_s) % self.duration_s)
        index = bisect.bisect_right(self._offsets, position) - 1
        return self._rows[max(0, index)]

    async def read_sample(self) -> TelemetrySample:
        if self._t0 is None:  # start() çağrılmadan okunursa şimdiden başla
            await self.start()
        assert self._t0 is not None
        now = self._clock()
        row = self.row_at(now - self._t0)
        ts = max(int(now * 1000), self._last_ts_ms + 1)
        self._last_ts_ms = ts
        return TelemetrySample(ts=ts, m=row.metrics)
