"""Bileşim kökü: bileşenleri kurar ve ``asyncio.TaskGroup`` ile birlikte çalıştırır.

Somut adaptörü registry üretir (Factory); runtime yalnız ``TelemetrySource`` arayüzünü görür.
``AgentRuntime`` bütün bileşenleri tanıyan tek sınıftır; bileşim kökü olduğu için SRP'den
bilinçli bir istisna olarak kabul edildi (plan bölüm 5).
"""

from __future__ import annotations

import asyncio
import contextlib
import signal

import structlog

from fleet_agent import __version__
from fleet_agent.adapters.registry import AdapterRegistry
from fleet_agent.config import AgentSettings
from fleet_agent.direct_publisher import DirectPublisher
from fleet_agent.models import StateMessage
from fleet_agent.ports import capabilities_of
from fleet_agent.sampler import Sampler
from fleet_agent.uplink import NotConnectedError, Uplink

log = structlog.get_logger("runtime")

STATE_INTERVAL_S = 10.0


class AgentRuntime:
    def __init__(self, settings: AgentSettings) -> None:
        self.settings = settings
        self.source = AdapterRegistry.create(settings.adapter, settings)
        self.capabilities = capabilities_of(self.source)
        self.uplink = Uplink(settings, state_provider=self.current_state)
        self.sink = DirectPublisher(self.uplink)
        self.sampler = Sampler(self.source, self.sink, settings.sample_interval_s)

    def current_state(self) -> StateMessage:
        return StateMessage(
            vehicle_id=self.settings.vehicle_id,
            online=True,
            agent_version=__version__,
            adapter=self.source.name,
            capabilities=self.capabilities,
            last_seq=self.sink.last_seq,
            pending_outbox=0,
            config_version=0,
        )

    async def _report_state(self) -> None:
        while True:
            await asyncio.sleep(STATE_INTERVAL_S)
            if self.uplink.connected.is_set():
                with contextlib.suppress(NotConnectedError):
                    await self.uplink.publish_state()

    async def run(self) -> None:
        log.info(
            "agent_starting",
            adapter=self.source.name,
            capabilities=self.capabilities,
            interval_s=self.settings.sample_interval_s,
        )
        await self.source.start()
        try:
            async with asyncio.TaskGroup() as tg:
                tg.create_task(self.uplink.run(), name="uplink")
                tg.create_task(self.sampler.run(), name="sampler")
                tg.create_task(self._report_state(), name="state-reporter")
        finally:
            await self.source.stop()
            log.info("agent_stopped")


async def run_until_signalled(runtime: AgentRuntime) -> None:
    """SIGTERM/SIGINT gelince görevleri iptal ederek düzgün kapanır (docker stop)."""
    task = asyncio.create_task(runtime.run())
    loop = asyncio.get_running_loop()
    for sig in (signal.SIGTERM, signal.SIGINT):
        loop.add_signal_handler(sig, task.cancel)
    with contextlib.suppress(asyncio.CancelledError):
        await task
