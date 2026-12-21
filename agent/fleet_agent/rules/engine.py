"""Kural motoru (ADR-09, FR-10): bildirimsel kuralları araçta, ağdan bağımsız değerlendirir.

``evaluate`` saf bir fonksiyondur: kural + önceki durum + örnek → yeni durum + olaylar + güvenli
eylemler. Saat örneğin kendi zaman damgasıdır (``sample.ts``); alarmın ``occurredAt`` değeri bu
yüzden sunucuya ulaştığı an değil, araçta koşulun gerçekleştiği andır. Testler deterministiktir.

Bir kuralın yaşamı::

    koşul yanlış ──(koşul doğru)──▶ bekliyor ──(for_seconds doldu, bekleme süresi geçti)──▶ etkin
         ▲                             │                                                     │
         └───────(koşul düştü)─────────┴───────────(koşul düştü: AlarmCleared)───────────────┘

- Etkin alarm koşul sürdükçe yeniden üretilmez (bir kez tetiklenir).
- ``cooldown_seconds``: son tetiklemeden bu kadar süre geçmeden aynı kural yeniden tetiklenmez;
  gürültülü bir ölçüm eşiğin etrafında gidip gelse de alarm yağmuru olmaz.
"""

from __future__ import annotations

from collections.abc import Callable, Iterable, Mapping
from dataclasses import dataclass, field, replace
from typing import Any

from fleet_agent.models import AgentEvent, Rule, SafeAction, TelemetrySample, new_id
from fleet_agent.rules.operators import compare

EVENT_ALARM_RAISED = "AlarmRaised"
EVENT_ALARM_CLEARED = "AlarmCleared"

CLEARED_CONDITION = "condition_cleared"
CLEARED_RULE_REMOVED = "rule_removed"

RULE_STATE_KEY = "rule_states"
"""Kural durumlarının outbox ``kv`` tablosundaki anahtarı (yeniden başlatmada etkin alarm unutulmaz)."""


@dataclass(frozen=True, slots=True)
class RuleState:
    true_since: int | None = None
    """Koşulun kesintisiz doğru olduğu ilk an (epoch ms); koşul yanlışsa ``None``."""
    alarm_id: str | None = None
    """Etkin tetiklemenin kimliği; etkin değilse ``None``."""
    announced: bool = False
    """Etkin tetikleme için ``AlarmRaised`` üretildi mi (kuralda ``raise_alarm`` eylemi varsa)."""
    last_triggered_at: int | None = None
    """Son tetikleme anı; bekleme süresi buna göre ölçülür."""

    def to_dict(self) -> dict[str, Any]:
        return {
            "trueSince": self.true_since,
            "alarmId": self.alarm_id,
            "announced": self.announced,
            "lastTriggeredAt": self.last_triggered_at,
        }

    @classmethod
    def from_dict(cls, data: Mapping[str, Any]) -> RuleState:
        return cls(
            true_since=data.get("trueSince"),
            alarm_id=data.get("alarmId"),
            announced=bool(data.get("announced", False)),
            last_triggered_at=data.get("lastTriggeredAt"),
        )


@dataclass(frozen=True, slots=True)
class Evaluation:
    state: RuleState
    events: tuple[AgentEvent, ...] = ()
    safe_actions: tuple[SafeAction, ...] = ()


def _raises_alarm(rule: Rule) -> bool:
    return any(a.type == "raise_alarm" for a in rule.actions)


def _safe_actions(rule: Rule) -> tuple[SafeAction, ...]:
    return tuple(a.action for a in rule.actions if a.type == "safe_action" and a.action is not None)


def cleared_event(rule: Rule, state: RuleState, at_ms: int, value: float | None, reason: str) -> AgentEvent:
    return AgentEvent(
        type=EVENT_ALARM_CLEARED,
        occurred_at=at_ms,
        data={
            "alarmId": state.alarm_id,
            "ruleId": rule.id,
            "metric": rule.metric,
            "value": None if value is None else round(value, 3),
            "reason": reason,
        },
    )


def evaluate(
    rule: Rule,
    state: RuleState,
    sample: TelemetrySample,
    *,
    id_factory: Callable[[], str] = new_id,
) -> Evaluation:
    """Tek kuralı tek örnekle değerlendirir. Yan etkisi yoktur."""
    now = sample.ts
    value = sample.m.value(rule.metric)

    if not compare(rule.op, value, rule.threshold):
        if state.alarm_id is None:
            return Evaluation(replace(state, true_since=None))
        cleared = (cleared_event(rule, state, now, value, CLEARED_CONDITION),) if state.announced else ()
        return Evaluation(replace(state, true_since=None, alarm_id=None, announced=False), cleared)

    since = state.true_since if state.true_since is not None else now
    held = replace(state, true_since=since)
    if state.alarm_id is not None:
        return Evaluation(held)  # zaten etkin: bir kez tetiklenir
    if now - since < rule.for_seconds * 1000:
        return Evaluation(held)  # koşul henüz yeterince uzun sürmedi
    last = state.last_triggered_at
    if last is not None and now - last < rule.cooldown_seconds * 1000:
        return Evaluation(held)  # bekleme süresi dolmadı

    alarm_id = id_factory()
    actions = _safe_actions(rule)
    announce = _raises_alarm(rule)
    events: tuple[AgentEvent, ...] = ()
    if announce:
        events = (
            AgentEvent(
                type=EVENT_ALARM_RAISED,
                occurred_at=now,
                data={
                    "alarmId": alarm_id,
                    "ruleId": rule.id,
                    "severity": rule.severity,
                    "metric": rule.metric,
                    "op": rule.op,
                    "value": round(value, 3),
                    "threshold": rule.threshold,
                    "actions": [a.value for a in actions],
                },
            ),
        )
    return Evaluation(
        RuleState(true_since=since, alarm_id=alarm_id, announced=announce, last_triggered_at=now),
        events,
        actions,
    )


@dataclass(frozen=True, slots=True)
class RuleOutcome:
    events: list[AgentEvent] = field(default_factory=list)
    safe_actions: list[SafeAction] = field(default_factory=list)


class RuleEngine:
    """Yüklü kuralları ve her kuralın durumunu tutar; ``evaluate``'i bütün kurallar için çağırır."""

    def __init__(self, id_factory: Callable[[], str] = new_id) -> None:
        self._id_factory = id_factory
        self._rules: dict[str, Rule] = {}
        self._states: dict[str, RuleState] = {}

    @property
    def rules(self) -> list[Rule]:
        return list(self._rules.values())

    def state_of(self, rule_id: str) -> RuleState:
        return self._states.get(rule_id, RuleState())

    def load(self, rules: Iterable[Rule], now_ms: int) -> list[AgentEvent]:
        """Kural kümesini değiştirir. Aynı kimlikli kuralın durumu korunur; kaldırılan kuralın etkin
        alarmı ``AlarmCleared{reason: rule_removed}`` ile kapanır (sunucuda asılı alarm kalmaz)."""
        incoming = {r.id: r for r in rules}
        events = [
            cleared_event(self._rules[rule_id], state, now_ms, None, CLEARED_RULE_REMOVED)
            for rule_id, state in self._states.items()
            if rule_id not in incoming and state.announced and rule_id in self._rules
        ]
        self._states = {rule_id: self._states.get(rule_id, RuleState()) for rule_id in incoming}
        self._rules = incoming
        return events

    def evaluate(self, sample: TelemetrySample) -> RuleOutcome:
        outcome = RuleOutcome()
        for rule_id, rule in self._rules.items():
            result = evaluate(rule, self.state_of(rule_id), sample, id_factory=self._id_factory)
            self._states[rule_id] = result.state
            outcome.events.extend(result.events)
            outcome.safe_actions.extend(result.safe_actions)
        return outcome

    def snapshot(self) -> dict[str, dict[str, Any]]:
        return {rule_id: state.to_dict() for rule_id, state in self._states.items()}

    def restore(self, snapshot: Mapping[str, Mapping[str, Any]]) -> None:
        """Kalıcı durumu geri yükler; yalnız yüklü kurallar için (bilinmeyen kimlikler yok sayılır)."""
        for rule_id, data in snapshot.items():
            if rule_id in self._rules:
                self._states[rule_id] = RuleState.from_dict(data)
