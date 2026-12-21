"""Kural motoru: işleçler, ``for_seconds``, bekleme süresi, bir kez tetiklenme ve temizlenme (plan §9)."""

from __future__ import annotations

import itertools
from collections.abc import Callable

import pytest
from pydantic import ValidationError

from fleet_agent.models import Metrics, Rule, RuleAction, SafeAction, TelemetrySample
from fleet_agent.rules.engine import (
    CLEARED_CONDITION,
    CLEARED_RULE_REMOVED,
    EVENT_ALARM_CLEARED,
    EVENT_ALARM_RAISED,
    RuleEngine,
    RuleState,
    evaluate,
)
from fleet_agent.rules.operators import OPERATORS, compare

T0 = 1_766_300_000_000


def sample(battery: float, at_s: float = 0.0, depth: float = 1.0) -> TelemetrySample:
    m = Metrics(battery_pct=battery, depth_m=depth, heading_deg=0, speed_mps=0, pos_x=0, pos_y=0, temp_c=30)
    return TelemetrySample(ts=T0 + int(at_s * 1000), m=m)


def low_battery(**kw: object) -> Rule:
    data: dict[str, object] = {
        "id": "low-battery",
        "metric": "battery_pct",
        "op": "<",
        "threshold": 20,
        "for_seconds": 0,
        "cooldown_seconds": 0,
    }
    data.update(kw)
    return Rule.model_validate(data)


def id_factory() -> Callable[[], str]:
    counter = itertools.count(1)
    return lambda: f"alarm-{next(counter)}"


@pytest.mark.parametrize(
    ("op", "value", "expected"),
    [
        ("<", 19.9, True),
        ("<", 20, False),
        ("<=", 20, True),
        (">", 20.1, True),
        (">", 20, False),
        (">=", 20, True),
        ("==", 20, True),
        ("==", 20.5, False),
    ],
)
def test_islecler(op: str, value: float, expected: bool) -> None:
    assert compare(op, value, 20) is expected


def test_bilinmeyen_islec_reddedilir() -> None:
    with pytest.raises(ValueError):
        compare("!=", 1, 2)
    assert set(OPERATORS) == {"<", "<=", ">", ">=", "=="}


def test_kosul_dogruysa_alarm_uretir_ve_olusma_ani_ornegin_zamanidir() -> None:
    result = evaluate(low_battery(), RuleState(), sample(18.4, at_s=7), id_factory=lambda: "a1")
    assert [e.type for e in result.events] == [EVENT_ALARM_RAISED]
    event = result.events[0]
    assert event.occurred_at == T0 + 7000  # ağa ulaştığı an değil, araçta oluştuğu an
    assert event.data == {
        "alarmId": "a1",
        "ruleId": "low-battery",
        "severity": "warning",
        "metric": "battery_pct",
        "op": "<",
        "value": 18.4,
        "threshold": 20,
        "actions": [],
    }
    assert result.state.alarm_id == "a1"


def test_kosul_yanlissa_olay_yok() -> None:
    result = evaluate(low_battery(), RuleState(), sample(50))
    assert result.events == ()
    assert result.state == RuleState()


def test_alarm_kosul_surdukce_bir_kez_tetiklenir_ve_kosul_dusunce_temizlenir() -> None:
    engine = RuleEngine(id_factory=id_factory())
    engine.load([low_battery()], T0)
    types = []
    for i, battery in enumerate([25, 19, 18, 17, 16, 21, 22]):
        types.extend(e.type for e in engine.evaluate(sample(battery, at_s=i)).events)
    assert types == [EVENT_ALARM_RAISED, EVENT_ALARM_CLEARED]


def test_temizleme_olayi_ayni_alarm_kimligini_ve_nedeni_tasir() -> None:
    engine = RuleEngine(id_factory=lambda: "a1")
    engine.load([low_battery()], T0)
    engine.evaluate(sample(10, at_s=0))
    cleared = engine.evaluate(sample(30, at_s=5)).events[0]
    assert cleared.data["alarmId"] == "a1"
    assert cleared.data["reason"] == CLEARED_CONDITION
    assert cleared.occurred_at == T0 + 5000


def test_for_seconds_dolmadan_tetiklenmez() -> None:
    rule = low_battery(for_seconds=10)
    state = RuleState()
    raised_at = None
    for i in range(0, 15):
        result = evaluate(rule, state, sample(15, at_s=i))
        state = result.state
        if result.events and raised_at is None:
            raised_at = i
    assert raised_at == 10


def test_for_seconds_icinde_kosul_kesilirse_sayac_sifirlanir() -> None:
    rule = low_battery(for_seconds=5)
    state = RuleState()
    timeline = [(0, 15), (3, 15), (4, 25), (5, 15), (9, 15), (10, 15)]
    raised = []
    for at, battery in timeline:
        result = evaluate(rule, state, sample(battery, at_s=at))
        state = result.state
        raised.extend(at for e in result.events if e.type == EVENT_ALARM_RAISED)
    assert raised == [10]  # 5. sn'de yeniden başlayan süre 10. sn'de doldu


def test_bekleme_suresi_gecmeden_yeniden_tetiklenmez() -> None:
    engine = RuleEngine()
    engine.load([low_battery(cooldown_seconds=60)], T0)
    timeline = [(0, 15), (5, 25), (10, 15), (59, 15), (60, 15), (61, 25), (62, 15)]
    raised = []
    for at, battery in timeline:
        events = engine.evaluate(sample(battery, at_s=at)).events
        raised.extend(at for e in events if e.type == EVENT_ALARM_RAISED)
    # 10. sn'de koşul yeniden doğru ama bekleme sürüyor; 60. sn'de doldu ve koşul hâlâ doğru.
    # 62. sn'de yeniden doğru ama son tetikleme 60. sn'de.
    assert raised == [0, 60]


def test_guvenli_eylem_alarmla_birlikte_doner() -> None:
    rule = low_battery(
        actions=[{"type": "raise_alarm"}, {"type": "safe_action", "action": "surface"}],
    )
    result = evaluate(rule, RuleState(), sample(10))
    assert result.safe_actions == (SafeAction.SURFACE,)
    assert result.events[0].data["actions"] == ["surface"]
    # Etkin alarm sürerken eylem tekrarlanmaz.
    again = evaluate(rule, result.state, sample(9, at_s=1))
    assert again.safe_actions == ()


def test_yalniz_guvenli_eylemli_kural_olay_uretmez_ama_bir_kez_uygular() -> None:
    rule = low_battery(actions=[{"type": "safe_action", "action": "stop"}])
    first = evaluate(rule, RuleState(), sample(10))
    assert first.events == ()
    assert first.safe_actions == (SafeAction.STOP,)
    cleared = evaluate(rule, first.state, sample(30, at_s=1))
    assert cleared.events == ()  # duyurulmamış alarm için temizleme olayı da yok
    assert cleared.state.alarm_id is None


def test_kaldirilan_kuralin_etkin_alarmi_temizlenir() -> None:
    engine = RuleEngine(id_factory=lambda: "a1")
    engine.load([low_battery(), low_battery(id="deep", metric="depth_m", op=">", threshold=5)], T0)
    engine.evaluate(sample(10))
    events = engine.load([low_battery(id="deep", metric="depth_m", op=">", threshold=5)], T0 + 9000)
    assert [(e.type, e.data["alarmId"], e.data["reason"]) for e in events] == [
        (EVENT_ALARM_CLEARED, "a1", CLEARED_RULE_REMOVED)
    ]
    assert events[0].occurred_at == T0 + 9000
    assert [r.id for r in engine.rules] == ["deep"]


def test_ayni_kimlikli_kural_yeniden_yuklenince_durum_korunur() -> None:
    engine = RuleEngine(id_factory=lambda: "a1")
    engine.load([low_battery()], T0)
    engine.evaluate(sample(10))
    assert engine.load([low_battery(severity="critical")], T0) == []
    assert engine.evaluate(sample(9, at_s=1)).events == []  # yeniden tetiklenmez
    assert engine.state_of("low-battery").alarm_id == "a1"


def test_durum_anlik_goruntuden_geri_yuklenir() -> None:
    engine = RuleEngine(id_factory=lambda: "a1")
    engine.load([low_battery()], T0)
    engine.evaluate(sample(10))
    snapshot = engine.snapshot()

    restarted = RuleEngine(id_factory=lambda: "a2")
    restarted.load([low_battery()], T0)
    restarted.restore(snapshot | {"silinmis-kural": RuleState().to_dict()})
    assert restarted.evaluate(sample(9, at_s=1)).events == []  # aynı alarm ikinci kez üretilmez
    cleared = restarted.evaluate(sample(30, at_s=2)).events
    assert cleared[0].data["alarmId"] == "a1"


def test_kural_dogrulamasi() -> None:
    with pytest.raises(ValidationError):
        low_battery(metric="altitude")
    with pytest.raises(ValidationError):
        low_battery(op="!=")
    with pytest.raises(ValidationError):
        RuleAction(type="safe_action")
    with pytest.raises(ValidationError):
        RuleAction(type="raise_alarm", action=SafeAction.STOP)
    assert low_battery().actions == [RuleAction(type="raise_alarm")]
