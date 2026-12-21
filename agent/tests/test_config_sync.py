"""ConfigSync ve RuleRunner: retained config uygulanır, kalıcıdır; alarm ağsız outbox'a yazılır."""

from __future__ import annotations

import json
from pathlib import Path

import pytest

from fleet_agent.config_sync import CONFIG_KEY, ConfigSync
from fleet_agent.models import ConfigMessage, Metrics, Rule, SafeAction, TelemetrySample
from fleet_agent.outbox import KIND_EVENT, Outbox
from fleet_agent.ports import SafeActionExecutor
from fleet_agent.rules.engine import EVENT_ALARM_CLEARED, EVENT_ALARM_RAISED, RULE_STATE_KEY, RuleEngine
from fleet_agent.rules.runner import RuleRunner
from tests.conftest import FakeClock

LOW_BATTERY = Rule.model_validate(
    {
        "id": "low-battery",
        "metric": "battery_pct",
        "op": "<",
        "threshold": 20,
        "cooldownSeconds": 300,
        "actions": [{"type": "raise_alarm"}, {"type": "safe_action", "action": "surface"}],
    }
)


def config(version: int, *rules: Rule, interval: float | None = None) -> str:
    return ConfigMessage(config_version=version, rules=list(rules), sample_interval_s=interval).to_json()


def sample(battery: float, ts: int = 1_000) -> TelemetrySample:
    m = Metrics(battery_pct=battery, depth_m=1, heading_deg=0, speed_mps=0, pos_x=0, pos_y=0, temp_c=30)
    return TelemetrySample(ts=ts, m=m)


class Vehicle(SafeActionExecutor):
    def __init__(self) -> None:
        self.actions: list[SafeAction] = []

    async def safe_action(self, action: SafeAction) -> None:
        self.actions.append(action)


async def pending_events(outbox: Outbox) -> list[dict[str, object]]:
    batch = await outbox.next_batch()
    if batch is None or batch.kind != KIND_EVENT:
        return []
    return [json.loads(r.payload) for r in batch.rows]


@pytest.fixture
async def outbox(tmp_path: Path):  # type: ignore[no-untyped-def]
    async with Outbox(tmp_path / "outbox.db", clock=FakeClock()) as box:
        yield box


async def test_config_uygulanir_ve_surum_raporlanir(outbox: Outbox) -> None:
    applied: list[int] = []
    engine = RuleEngine()
    sync = ConfigSync(engine, outbox)

    async def on_applied() -> None:
        applied.append(sync.version)

    sync._on_applied = on_applied
    assert await sync.handle(config(3, LOW_BATTERY).encode())
    assert sync.version == 3
    assert [r.id for r in engine.rules] == ["low-battery"]
    assert applied == [3]


async def test_ayni_surum_ikinci_kez_uygulanmaz(outbox: Outbox) -> None:
    sync = ConfigSync(RuleEngine(), outbox)
    assert await sync.handle(config(3, LOW_BATTERY))
    assert not await sync.handle(config(3))  # yeniden bağlanınca retained mesaj tekrar gelir
    assert len(sync.engine.rules) == 1


async def test_daha_kucuk_surum_de_uygulanir_kaynak_sunucudur(outbox: Outbox) -> None:
    sync = ConfigSync(RuleEngine(), outbox)
    await sync.handle(config(7, LOW_BATTERY))
    assert await sync.handle(config(1))
    assert sync.version == 1
    assert sync.engine.rules == []


async def test_bozuk_ya_da_bos_config_kurallari_degistirmez(outbox: Outbox) -> None:
    sync = ConfigSync(RuleEngine(), outbox)
    await sync.handle(config(2, LOW_BATTERY))
    assert not await sync.handle(b"{bozuk")
    assert not await sync.handle('{"v":1,"configVersion":3,"rules":[{"id":"x","metric":"altitude"}]}')
    assert not await sync.handle(b"")
    assert sync.version == 2
    assert len(sync.engine.rules) == 1


async def test_ornekleme_araligi_yalniz_verilirse_degisir(outbox: Outbox) -> None:
    intervals: list[float] = []
    sync = ConfigSync(RuleEngine(), outbox, on_sample_interval=intervals.append)
    await sync.handle(config(1))
    await sync.handle(config(2, interval=0.5))
    assert intervals == [0.5]


async def test_yeniden_baslatmada_kurallar_ve_etkin_alarm_diskten_gelir(tmp_path: Path) -> None:
    path = tmp_path / "outbox.db"
    async with Outbox(path) as box:
        engine = RuleEngine(id_factory=lambda: "a1")
        await ConfigSync(engine, box).handle(config(4, LOW_BATTERY))
        await RuleRunner(engine, box, Vehicle()).on_sample(sample(10))
        assert await box.get_kv(CONFIG_KEY) is not None

    async with Outbox(path) as box:  # ağ yok: kurallar yine yüklü
        engine = RuleEngine(id_factory=lambda: "a2")
        sync = ConfigSync(engine, box)
        await sync.restore()
        assert sync.version == 4
        assert [r.id for r in engine.rules] == ["low-battery"]
        assert engine.state_of("low-battery").alarm_id == "a1"
        assert not await sync.handle(config(4, LOW_BATTERY))  # aynı sürüm yeniden uygulanmaz


async def test_kural_kaldirilinca_temizleme_olayi_config_ile_ayni_islemde_yazilir(outbox: Outbox) -> None:
    engine = RuleEngine(id_factory=lambda: "a1")
    sync = ConfigSync(engine, outbox)
    await sync.handle(config(1, LOW_BATTERY))
    await RuleRunner(engine, outbox, Vehicle()).on_sample(sample(10))
    await sync.handle(config(2))
    events = await pending_events(outbox)
    assert [e["type"] for e in events] == [EVENT_ALARM_RAISED, EVENT_ALARM_CLEARED]
    assert events[1]["data"] == {
        "alarmId": "a1",
        "ruleId": "low-battery",
        "metric": "battery_pct",
        "value": None,
        "reason": "rule_removed",
    }
    assert json.loads(await outbox.get_kv(RULE_STATE_KEY) or "{}") == {}


async def test_runner_alarmi_ve_kural_durumunu_outboxa_yazar_guvenli_eylemi_uygular(outbox: Outbox) -> None:
    vehicle = Vehicle()
    engine = RuleEngine(id_factory=lambda: "a1")
    engine.load([LOW_BATTERY], 0)
    runner = RuleRunner(engine, outbox, vehicle)

    await runner.on_sample(sample(25, ts=1_000))
    assert outbox.pending_count == 0
    await runner.on_sample(sample(19.5, ts=2_000))
    await runner.on_sample(sample(19.0, ts=3_000))  # etkin: ikinci kez yok

    events = await pending_events(outbox)
    assert len(events) == 1
    assert events[0]["type"] == EVENT_ALARM_RAISED
    assert events[0]["occurredAt"] == 2_000
    assert events[0]["seq"] == 1
    assert vehicle.actions == [SafeAction.SURFACE]
    state = json.loads(await outbox.get_kv(RULE_STATE_KEY) or "{}")
    assert state["low-battery"]["alarmId"] == "a1"
    assert runner.alarms_raised == 1


async def test_guvenli_eylemi_olmayan_aracta_alarm_yine_uretilir(outbox: Outbox) -> None:
    engine = RuleEngine()
    engine.load([LOW_BATTERY], 0)
    await RuleRunner(engine, outbox, object()).on_sample(sample(10))
    assert [e["type"] for e in await pending_events(outbox)] == [EVENT_ALARM_RAISED]


async def test_add_events_olay_kimligini_ve_zamanini_korur_sayac_surer(outbox: Outbox) -> None:
    await outbox.add_event("DataDropped", {"fromSeq": 1, "toSeq": 2})
    engine = RuleEngine()
    engine.load([LOW_BATTERY], 0)
    outcome = engine.evaluate(sample(10, ts=42))
    records = await outbox.add_events(outcome.events, kv={"k": "v"})
    assert records[0].seq == 2
    assert records[0].event_id == outcome.events[0].event_id
    assert records[0].occurred_at == 42
    assert outbox.last_event_seq == 2
    assert await outbox.get_kv("k") == "v"
    assert await outbox.add_events([], kv={"k": "w"}) == []
    assert await outbox.get_kv("k") == "w"
