"""Drainer: boşaltma sırası, eşzamanlılık sınırı ve kopmada yeniden gönderim."""

import asyncio
import json
from collections.abc import AsyncIterator, Callable
from pathlib import Path
from typing import Any

import pytest

from fleet_agent.models import Metrics, TelemetrySample
from fleet_agent.outbox import Outbox
from fleet_agent.uplink import Drainer, NotConnectedError


def sample(ts: int) -> TelemetrySample:
    m = Metrics(battery_pct=90, depth_m=1, heading_deg=0, speed_mps=0.5, pos_x=1, pos_y=2, temp_c=30)
    return TelemetrySample(ts=ts, m=m)


class FakeLink:
    """Sahte broker bağlantısı: yayınları kaydeder; istenirse gecikir ya da koparak hata verir."""

    def __init__(self, delay_s: float = 0.0) -> None:
        self.connected = asyncio.Event()
        self.connected.set()
        self.delay_s = delay_s
        self.sent: list[tuple[str, dict[str, Any]]] = []
        self.fail_on_call: int | None = None
        self.calls = 0

    async def publish(self, suffix: str, payload: str, *, retain: bool = False) -> None:
        self.calls += 1
        call = self.calls
        await asyncio.sleep(self.delay_s)
        if self.fail_on_call is not None and call >= self.fail_on_call:
            self.connected.clear()
            raise NotConnectedError("bağlantı koptu")
        self.sent.append((suffix, json.loads(payload)))

    def telemetry_seqs(self) -> list[int]:
        return [s["seq"] for suffix, msg in self.sent if suffix == "telemetry" for s in msg["samples"]]


@pytest.fixture
async def outbox(tmp_path: Path) -> AsyncIterator[Outbox]:
    async with Outbox(tmp_path / "outbox.db") as ob:
        yield ob


async def eventually(condition: Callable[[], bool], within_s: float = 5.0) -> None:
    """Koşul doğru olana kadar yoklar (dış gözlemci gibi; testte olay kancası eklememek için)."""
    async with asyncio.timeout(within_s):
        while not condition():  # noqa: ASYNC110
            await asyncio.sleep(0.01)


async def stop(task: asyncio.Task[None]) -> None:
    task.cancel()
    with pytest.raises(asyncio.CancelledError):
        await task


async def run_until_empty(drainer: Drainer) -> None:
    task = asyncio.create_task(drainer.run())
    try:
        await eventually(lambda: drainer.outbox.pending_count == 0)
    finally:
        await stop(task)


async def test_once_olaylar_sonra_telemetri_bosaltilir(outbox: Outbox) -> None:
    for ts in range(450):
        await outbox.add_sample(sample(ts))
    await outbox.add_event("AlarmRaised", {"ruleId": "low-battery"})
    link = FakeLink()

    await run_until_empty(Drainer(outbox, link, "veh-01", idle_wait_s=0.01))

    assert link.sent[0][0] == "events"
    assert link.sent[0][1]["events"][0]["type"] == "AlarmRaised"
    assert link.sent[0][1]["vehicleId"] == "veh-01"
    assert [len(m["samples"]) for s, m in link.sent if s == "telemetry"] == [200, 200, 50]
    assert sorted(link.telemetry_seqs()) == list(range(1, 451))


async def test_ayni_anda_en_cok_dort_onaysiz_mesaj(outbox: Outbox) -> None:
    for ts in range(2000):
        await outbox.add_sample(sample(ts))
    link = FakeLink(delay_s=0.02)
    drainer = Drainer(outbox, link, "veh-01", idle_wait_s=0.01)

    await run_until_empty(drainer)

    assert drainer.max_inflight_seen == 4
    assert sorted(link.telemetry_seqs()) == list(range(1, 2001))


async def test_kopmada_onaysiz_satirlar_kalir_ve_yeniden_gonderilir(outbox: Outbox) -> None:
    for ts in range(1000):
        await outbox.add_sample(sample(ts))
    link = FakeLink(delay_s=0.01)
    link.fail_on_call = 3  # üçüncü mesajdan itibaren bağlantı yok
    drainer = Drainer(outbox, link, "veh-01", idle_wait_s=0.01)

    task = asyncio.create_task(drainer.run())
    await asyncio.sleep(0.2)
    assert 0 < outbox.pending_count < 1000  # bir kısmı gitti, kalanı diskte bekliyor
    sent_before = set(link.telemetry_seqs())

    link.fail_on_call = None  # bağlantı geri geldi
    link.connected.set()
    await eventually(lambda: outbox.pending_count == 0)
    await stop(task)

    received = link.telemetry_seqs()
    assert set(received) == set(range(1, 1001))  # kayıp yok
    assert sent_before <= set(received)
    # Onaylanmış satırlar ikinci oturumda yeniden gönderilmez
    assert len(received) == 1000


async def test_birikmis_kuyruk_bitince_bildirir(outbox: Outbox) -> None:
    for ts in range(300):
        await outbox.add_sample(sample(ts))
    calls: list[int] = []

    async def on_drained() -> None:
        calls.append(outbox.pending_count)

    drainer = Drainer(outbox, FakeLink(), "veh-01", idle_wait_s=0.01, on_drained=on_drained)
    task = asyncio.create_task(drainer.run())
    await eventually(lambda: bool(calls))
    await stop(task)
    assert calls == [0]


async def test_bosta_yeni_veri_gelince_uyanir(outbox: Outbox) -> None:
    link = FakeLink()
    drainer = Drainer(outbox, link, "veh-01", idle_wait_s=10.0)  # uzun bekleme: yalnız olay uyandırır
    task = asyncio.create_task(drainer.run())
    await asyncio.sleep(0.05)
    await outbox.add_sample(sample(1))
    await eventually(lambda: bool(link.sent), within_s=2.0)
    await stop(task)
    assert link.telemetry_seqs() == [1]


async def test_ornekleme_surerken_de_yetisildigi_bildirilir(outbox: Outbox) -> None:
    """Boşaltma sırasında yeni örnekler gelmeye devam eder; bekleyen tam 0 olmasa da yetişilmiş sayılır."""
    for ts in range(600):
        await outbox.add_sample(sample(ts))
    calls: list[int] = []

    async def on_drained() -> None:
        calls.append(outbox.pending_count)

    async def keep_sampling() -> None:
        ts = 1000
        while True:
            await outbox.add_sample(sample(ts))
            ts += 1
            await asyncio.sleep(0.005)

    drainer = Drainer(outbox, FakeLink(delay_s=0.002), "veh-01", idle_wait_s=10.0, on_drained=on_drained)
    producer = asyncio.create_task(keep_sampling())
    task = asyncio.create_task(drainer.run())
    await eventually(lambda: bool(calls))
    await stop(task)
    await stop(producer)
    assert len(calls) == 1
    assert calls[0] <= 5
