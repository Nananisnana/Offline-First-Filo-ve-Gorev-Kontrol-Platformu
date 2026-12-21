"""``EventPump``: adaptörün olay kuyruğunu (``MissionExecutor.events``) outbox'a taşır.

Adaptör outbox'ı tanımaz (import-linter P2); olayları yalnız kendi kuyruğuna koyar. Outbox'a yazılan
olay, ağ yokken de diskte bekler ve bağlantı dönünce telemetriden önce gönderilir (ADR-05).
"""

from __future__ import annotations

import asyncio
from collections.abc import Awaitable, Callable
from typing import Any, Protocol

import structlog

from fleet_agent.models import AgentEvent

log = structlog.get_logger("event_pump")


class EventSink(Protocol):
    async def add_event(
        self, event_type: str, data: dict[str, Any], occurred_at: int | None = None
    ) -> object: ...


class EventPump:
    def __init__(
        self,
        queue: asyncio.Queue[AgentEvent],
        sink: EventSink,
        on_event: Callable[[AgentEvent], Awaitable[None]] | None = None,
    ) -> None:
        self.queue = queue
        self.sink = sink
        self._on_event = on_event
        self.pumped = 0

    async def run(self) -> None:
        while True:
            event = await self.queue.get()
            try:
                await self.sink.add_event(event.type, event.data, occurred_at=event.occurred_at)
                self.pumped += 1
                if self._on_event is not None:
                    await self._on_event(event)
            except Exception:
                log.exception("event_pump_failed", type=event.type)
            finally:
                self.queue.task_done()
