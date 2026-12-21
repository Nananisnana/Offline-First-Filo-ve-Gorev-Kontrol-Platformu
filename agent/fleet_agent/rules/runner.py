"""``RuleRunner``: her örnekte kuralları değerlendirir, sonucu outbox'a yazar, güvenli eylemi uygular.

Sampler örneği diske yazdıktan sonra bunu çağırır (``on_sample``). Ağ hiç devreye girmez: alarm
olayı outbox'a yazılır ve bağlantı dönünce telemetriden önce gönderilir (FR-10, UC-16).

Olaylar ile kural durumu tek SQLite işleminde yazılır; süreç arada çökse bile "alarm gönderilecek"
ile "kural etkin" kayıtları ayrışmaz, yeniden başlatmada aynı alarm ikinci kez üretilmez.
"""

from __future__ import annotations

import json
from collections.abc import Mapping, Sequence
from typing import Protocol

import structlog

from fleet_agent.models import AgentEvent, TelemetrySample
from fleet_agent.ports import SafeActionExecutor
from fleet_agent.rules.engine import EVENT_ALARM_RAISED, RULE_STATE_KEY, RuleEngine

log = structlog.get_logger("rules")


class RuleEventStore(Protocol):
    async def add_events(
        self, events: Sequence[AgentEvent], *, kv: Mapping[str, str] | None = None
    ) -> object: ...


class RuleRunner:
    def __init__(self, engine: RuleEngine, store: RuleEventStore, vehicle: object) -> None:
        self.engine = engine
        self.store = store
        self._safe = vehicle if isinstance(vehicle, SafeActionExecutor) else None
        self.alarms_raised = 0

    async def on_sample(self, sample: TelemetrySample) -> None:
        outcome = self.engine.evaluate(sample)
        if outcome.events:
            snapshot = json.dumps(self.engine.snapshot())  # await'ten önce: durum ile olay aynı an
            await self.store.add_events(outcome.events, kv={RULE_STATE_KEY: snapshot})
            for event in outcome.events:
                if event.type == EVENT_ALARM_RAISED:
                    self.alarms_raised += 1
                log.info(
                    "alarm_raised" if event.type == EVENT_ALARM_RAISED else "alarm_cleared",
                    occurred_at=event.occurred_at,
                    **event.data,
                )
        for action in outcome.safe_actions:
            if self._safe is None:
                log.warning("safe_action_unsupported", action=action.value)
                continue
            try:
                await self._safe.safe_action(action)
            except Exception:  # eylem hatası örneklemeyi durdurmaz
                log.exception("safe_action_failed", action=action.value)
