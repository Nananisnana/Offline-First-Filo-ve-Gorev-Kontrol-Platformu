"""Outbox birim testleri (plan bölüm 9: onaydan önce silinmez, sıra korunur, tavan + DataDropped)."""

import asyncio
import contextlib
import json
from collections.abc import AsyncIterator
from pathlib import Path

import pytest

from fleet_agent.models import AckStatus, CommandAck, EventRecord, Metrics, TelemetrySample
from fleet_agent.outbox import (
    EVENT_DATA_DROPPED,
    KIND_CMD_ACK,
    KIND_EVENT,
    KIND_TELEMETRY,
    TELEMETRY_BATCH,
    Outbox,
)


def sample(ts: int) -> TelemetrySample:
    m = Metrics(battery_pct=90, depth_m=1, heading_deg=0, speed_mps=0.5, pos_x=1, pos_y=2, temp_c=30)
    return TelemetrySample(ts=ts, m=m)


@pytest.fixture
async def outbox(tmp_path: Path) -> AsyncIterator[Outbox]:
    async with Outbox(tmp_path / "outbox.db") as ob:
        yield ob


async def drain_all(ob: Outbox) -> list[tuple[str, list[str]]]:
    """Bütün bekleyenleri sırayla okuyup onaylar; (tür, payload'lar) listesi döner."""
    out: list[tuple[str, list[str]]] = []
    while (batch := await ob.next_batch()) is not None:
        out.append((batch.kind, [r.payload for r in batch.rows]))
        await ob.mark_acked(batch)
    return out


async def test_seq_birden_baslar_ve_tekduze_artar(outbox: Outbox) -> None:
    records = [await outbox.add_sample(sample(ts)) for ts in range(5)]
    assert [r.seq for r in records] == [1, 2, 3, 4, 5]
    assert outbox.last_telemetry_seq == 5
    assert outbox.pending_count == 5


async def test_onaylanmadan_silinmez(outbox: Outbox) -> None:
    for ts in range(3):
        await outbox.add_sample(sample(ts))
    assert await outbox.purge_acked() == 0
    batch = await outbox.next_batch()
    assert batch is not None and len(batch) == 3

    await outbox.mark_acked(batch)
    assert outbox.pending_count == 0
    assert await outbox.next_batch() is None
    assert await outbox.purge_acked() == 3


async def test_yeniden_acilinca_sayaclar_ve_sira_korunur(tmp_path: Path) -> None:
    path = tmp_path / "outbox.db"
    async with Outbox(path) as ob:
        for ts in range(3):
            await ob.add_sample(sample(ts))
        await ob.add_event("Ping", {})
        first = await ob.next_batch()  # olay önce gelir
        assert first is not None and first.kind == KIND_EVENT
        await ob.mark_acked(first)

    async with Outbox(path) as ob:  # süreç yeniden başladı
        assert ob.last_telemetry_seq == 3
        assert ob.last_event_seq == 1
        assert ob.pending_count == 3
        rec = await ob.add_sample(sample(99))
        assert rec.seq == 4
        batch = await ob.next_batch()
        assert batch is not None
        assert [json.loads(p.payload)["seq"] for p in batch.rows] == [1, 2, 3, 4]


async def test_olaylar_ve_onaylar_telemetriden_once_gelir(outbox: Outbox) -> None:
    await outbox.add_sample(sample(1))
    await outbox.add_event("A", {"n": 1})
    await outbox.add_event("B", {"n": 2})
    ack = CommandAck(cmd_id="c1", vehicle_id="veh-01", status=AckStatus.EXPIRED, at=5)
    await outbox.add_cmd_ack(ack)
    await outbox.add_event("C", {"n": 3})

    kinds = [(kind, len(payloads)) for kind, payloads in await drain_all(outbox)]
    # A+B tek olay mesajı, onay tek başına, C ayrı mesaj, en son telemetri
    assert kinds == [(KIND_EVENT, 2), (KIND_CMD_ACK, 1), (KIND_EVENT, 1), (KIND_TELEMETRY, 1)]


async def test_telemetri_200_luk_gruplanir(outbox: Outbox) -> None:
    for ts in range(450):
        await outbox.add_sample(sample(ts))
    sizes = [len(p) for _, p in await drain_all(outbox)]
    assert sizes == [TELEMETRY_BATCH, TELEMETRY_BATCH, 50]


async def test_imlec_yoldaki_satirlari_atlar(outbox: Outbox) -> None:
    for ts in range(250):
        await outbox.add_sample(sample(ts))
    first = await outbox.next_batch()
    assert first is not None
    second = await outbox.next_batch(after_telemetry=first.last_id)
    assert second is not None
    assert set(first.ids).isdisjoint(second.ids)
    assert len(second) == 50


async def test_tavanda_en_eski_telemetri_silinir_ve_DataDropped_uretilir(tmp_path: Path) -> None:
    async with Outbox(tmp_path / "o.db", telemetry_cap=10) as ob:
        for ts in range(15):
            await ob.add_sample(sample(ts))
        assert ob.pending_telemetry == 10
        assert ob.dropped_total == 5
        assert ob.last_telemetry_seq == 15  # sayaç geri gitmez; boşluk olayla açıklanır

        sent = await drain_all(ob)
        events = [EventRecord.model_validate_json(p) for kind, ps in sent if kind == KIND_EVENT for p in ps]
        assert {e.type for e in events} == {EVENT_DATA_DROPPED}
        dropped = sorted(s for e in events for s in range(e.data["fromSeq"], e.data["toSeq"] + 1))
        assert dropped == [1, 2, 3, 4, 5]

        kept = [json.loads(p)["seq"] for kind, ps in sent if kind == KIND_TELEMETRY for p in ps]
        assert kept == list(range(6, 16))


async def test_tavan_olaylari_ve_onaylari_asla_silmez(tmp_path: Path) -> None:
    async with Outbox(tmp_path / "o.db", telemetry_cap=5) as ob:
        for i in range(3):
            await ob.add_event("Important", {"i": i})
        for ts in range(50):
            await ob.add_sample(sample(ts))
        sent = await drain_all(ob)
        important = [
            p for kind, ps in sent if kind == KIND_EVENT for p in ps if json.loads(p)["type"] == "Important"
        ]
        assert len(important) == 3


async def test_buyuk_tavanda_parca_parca_silinir(tmp_path: Path) -> None:
    async with Outbox(tmp_path / "o.db", telemetry_cap=200) as ob:  # parça = 200 // 100 = 2
        for ts in range(201):
            await ob.add_sample(sample(ts))
        assert ob.pending_telemetry == 199
        assert ob.dropped_total == 2
        assert ob.last_event_seq == 1  # tek olay, iki satır


async def test_olay_seq_kalici_ve_event_id_benzersiz(outbox: Outbox) -> None:
    a = await outbox.add_event("A", {})
    b = await outbox.add_event("B", {})
    assert (a.seq, b.seq) == (1, 2)
    assert a.event_id != b.event_id


async def test_iptal_edilen_onay_yarim_kalmaz(outbox: Outbox) -> None:
    """Bağlantı koptuğunda yoldaki gönderim iptal edilir; başlamış onay yine de tamamlanmalı.

    (Bu test bir hatayı yakaladı: iptal, UPDATE'i commit'siz bırakıyor, satır bir daha gönderilmiyor
    ve bekleyen sayısı hiç sıfırlanmıyordu.)
    """
    for ts in range(3):
        await outbox.add_sample(sample(ts))
    batch = await outbox.next_batch()
    assert batch is not None

    task = asyncio.create_task(outbox.mark_acked(batch))
    await asyncio.sleep(0)
    task.cancel()
    with contextlib.suppress(asyncio.CancelledError):
        await task

    assert await outbox.next_batch() is None  # kilidi bekler: iç işlem bitmiş olur
    assert outbox.pending_count == 0
