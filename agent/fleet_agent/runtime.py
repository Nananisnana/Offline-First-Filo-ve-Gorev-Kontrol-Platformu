"""Bileşim kökü: bileşenleri kurar ve ``asyncio.TaskGroup`` ile birlikte çalıştırır.

Somut adaptörü registry üretir (Factory); runtime yalnız ``TelemetrySource`` arayüzünü görür.
``AgentRuntime`` bütün bileşenleri tanıyan tek sınıftır; bileşim kökü olduğu için SRP'den
bilinçli bir istisna olarak kabul edildi (plan bölüm 5).

Veri akışı (ADR-05): ``Sampler`` → ``Outbox`` (disk) → ``Drainer`` → ``Uplink`` (MQTT).
Sampler ağın durumunu bilmez; bağlantı yokken de diske yazmaya devam eder.
Komut yolu (ADR-10): ``Uplink`` (``cmd``) → ``CommandExecutor`` → adaptör → onay ``Outbox``'a.
Görev olayları: adaptörün ``events`` kuyruğu → ``EventPump`` → ``Outbox``.
Kurallar (ADR-09): retained ``config`` → ``ConfigSync`` → ``RuleEngine``; her örnek →
``RuleRunner`` → alarm olayları ``Outbox``'a, güvenli eylem adaptöre. Ağ gerekmez (FR-10).
"""

from __future__ import annotations

import asyncio
import contextlib
import signal

import structlog

from fleet_agent import __version__
from fleet_agent.adapters.registry import AdapterRegistry
from fleet_agent.commands.executor import CommandExecutor
from fleet_agent.config import AgentSettings
from fleet_agent.config_sync import ConfigSync
from fleet_agent.event_pump import EventPump
from fleet_agent.models import StateMessage
from fleet_agent.outbox import Outbox
from fleet_agent.ports import MissionExecutor, capabilities_of
from fleet_agent.rules.engine import RuleEngine
from fleet_agent.rules.runner import RuleRunner
from fleet_agent.sampler import Sampler
from fleet_agent.uplink import Drainer, NotConnectedError, Uplink

log = structlog.get_logger("runtime")

STATE_INTERVAL_S = 10.0
PURGE_INTERVAL_S = 60.0


class AgentRuntime:
    def __init__(self, settings: AgentSettings) -> None:
        self.settings = settings
        self.source = AdapterRegistry.create(settings.adapter, settings)
        self.capabilities = capabilities_of(self.source)
        self.outbox = Outbox(settings.outbox_path, telemetry_cap=settings.outbox_telemetry_cap)
        self.executor = CommandExecutor(self.source, self.outbox, settings.vehicle_id)
        self.rules = RuleEngine()
        self.rule_runner = RuleRunner(self.rules, self.outbox, self.source)
        self.config_sync = ConfigSync(
            self.rules,
            self.outbox,
            on_applied=self._publish_state_soon,
            on_sample_interval=self._set_interval,
        )
        self.uplink = Uplink(
            settings,
            state_provider=self.current_state,
            on_command=self.executor.handle,
            on_config=self.config_sync.handle,
        )
        self.event_pump = (
            EventPump(self.source.events, self.outbox) if isinstance(self.source, MissionExecutor) else None
        )
        self.drainer = Drainer(
            self.outbox, self.uplink, settings.vehicle_id, on_drained=self.uplink.publish_state
        )
        self.sampler = Sampler(
            self.source, self.outbox, settings.sample_interval_s, on_sample=self.rule_runner.on_sample
        )

    def current_state(self) -> StateMessage:
        return StateMessage(
            vehicle_id=self.settings.vehicle_id,
            online=True,
            agent_version=__version__,
            adapter=self.source.name,
            capabilities=self.capabilities,
            last_seq=self.outbox.last_telemetry_seq,
            pending_outbox=self.outbox.pending_count,
            config_version=self.config_sync.version,
            mission=self.source.mission_summary() if isinstance(self.source, MissionExecutor) else None,
        )

    def _set_interval(self, interval_s: float) -> None:
        self.sampler.set_interval(interval_s)

    async def _publish_state_soon(self) -> None:
        """Yeni yapılandırma uygulanınca sunucu "sürüm uygulandı" bilgisini beklemeden görsün."""
        with contextlib.suppress(NotConnectedError):
            await self.uplink.publish_state()

    async def _report_state(self) -> None:
        """10 sn'de bir durum yayını; bağlantı yokken biriken kuyruğu günlüğe yazar."""
        while True:
            await asyncio.sleep(STATE_INTERVAL_S)
            if self.uplink.connected.is_set():
                with contextlib.suppress(NotConnectedError):
                    await self.uplink.publish_state()
            else:
                log.info(
                    "offline_buffering",
                    pending=self.outbox.pending_count,
                    last_seq=self.outbox.last_telemetry_seq,
                )

    async def _purge_acked(self) -> None:
        while True:
            await asyncio.sleep(PURGE_INTERVAL_S)
            try:
                removed = await self.outbox.purge_acked()
                if removed:
                    log.debug("outbox_purged", rows=removed)
            except Exception:
                log.exception("outbox_purge_failed")

    async def run(self) -> None:
        log.info(
            "agent_starting",
            adapter=self.source.name,
            capabilities=self.capabilities,
            interval_s=self.settings.sample_interval_s,
        )
        await self.outbox.open()
        await self.config_sync.restore()  # ağ yokken de son kurallarla açılır
        await self.source.start()
        try:
            async with asyncio.TaskGroup() as tg:
                tg.create_task(self.uplink.run(), name="uplink")
                tg.create_task(self.drainer.run(), name="drainer")
                tg.create_task(self.sampler.run(), name="sampler")
                if self.event_pump is not None:
                    tg.create_task(self.event_pump.run(), name="event-pump")
                tg.create_task(self._report_state(), name="state-reporter")
                tg.create_task(self._purge_acked(), name="outbox-purge")
        finally:
            await self.source.stop()
            await self.outbox.close()
            log.info("agent_stopped")


async def run_until_signalled(runtime: AgentRuntime) -> None:
    """SIGTERM/SIGINT gelince görevleri iptal ederek düzgün kapanır (docker stop)."""
    task = asyncio.create_task(runtime.run())
    loop = asyncio.get_running_loop()
    for sig in (signal.SIGTERM, signal.SIGINT):
        loop.add_signal_handler(sig, task.cancel)
    with contextlib.suppress(asyncio.CancelledError):
        await task
