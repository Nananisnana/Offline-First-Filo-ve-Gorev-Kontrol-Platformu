"""Somut komutlar. Her sınıf tek bir komut tipini yürütür; yeni komut = yeni sınıf + registry'de bir satır."""

from __future__ import annotations

import builtins
from abc import abstractmethod
from typing import Any, ClassVar

from pydantic import ValidationError

from fleet_agent.commands.base import Command, CommandFailedError
from fleet_agent.models import MissionSpec, SafeAction
from fleet_agent.ports import MissionError, MissionExecutor, SafeActionExecutor, TelemetrySource


def _mission_id(args: dict[str, Any]) -> str:
    mission_id = args.get("missionId")
    if not isinstance(mission_id, str) or not mission_id:
        raise ValueError("args.missionId gerekli")
    return mission_id


class MissionCommand(Command):
    """Yüklü görevi hedefleyen komutların ortak denetimi: komuttaki görev araçtaki görev mi?"""

    requires: ClassVar[builtins.type[object]] = MissionExecutor
    # Araçta bu görevin yüklü olması gerekir mi (yalnız mission.assign için False: görevi o yükler)
    requires_loaded: ClassVar[bool] = True

    def validate(self, args: dict[str, Any]) -> None:
        self.mission_id = _mission_id(args)

    def _ensure_loaded(self, vehicle: MissionExecutor) -> None:
        summary = vehicle.mission_summary()
        if summary is None or summary.id != self.mission_id:
            raise CommandFailedError("mission_not_loaded")

    async def execute(self, vehicle: Any) -> str | None:
        assert isinstance(vehicle, MissionExecutor)
        if self.requires_loaded:
            self._ensure_loaded(vehicle)
        try:
            await self.run(vehicle)
        except MissionError as exc:
            raise CommandFailedError(exc.detail) from exc
        return None

    @abstractmethod
    async def run(self, vehicle: MissionExecutor) -> None:
        """Alt sınıfın asıl işi (Template Method): denetimler ``execute``'ta yapıldıktan sonra çağrılır."""


class MissionAssignCommand(MissionCommand):
    type: ClassVar[str] = "mission.assign"
    requires_loaded: ClassVar[bool] = False

    def validate(self, args: dict[str, Any]) -> None:
        try:
            self.spec = MissionSpec.model_validate(args)
        except ValidationError as exc:
            raise ValueError(f"görev tanımı geçersiz: {exc.error_count()} hata") from exc
        self.mission_id = self.spec.mission_id

    async def run(self, vehicle: MissionExecutor) -> None:
        await vehicle.load_mission(self.spec)


class MissionStartCommand(MissionCommand):
    type: ClassVar[str] = "mission.start"

    async def run(self, vehicle: MissionExecutor) -> None:
        await vehicle.start_mission()


class MissionPauseCommand(MissionCommand):
    type: ClassVar[str] = "mission.pause"

    async def run(self, vehicle: MissionExecutor) -> None:
        await vehicle.pause_mission()


class MissionResumeCommand(MissionCommand):
    type: ClassVar[str] = "mission.resume"

    async def run(self, vehicle: MissionExecutor) -> None:
        await vehicle.resume_mission()


class MissionAbortCommand(MissionCommand):
    type: ClassVar[str] = "mission.abort"

    def validate(self, args: dict[str, Any]) -> None:
        super().validate(args)
        reason = args.get("reason")
        self.reason = reason if isinstance(reason, str) and reason else "operator"

    async def run(self, vehicle: MissionExecutor) -> None:
        await vehicle.abort_mission(self.reason)


class SafeActionCommand(Command):
    requires: ClassVar[builtins.type[object]] = SafeActionExecutor
    action: ClassVar[SafeAction]

    async def execute(self, vehicle: Any) -> str | None:
        assert isinstance(vehicle, SafeActionExecutor)
        await vehicle.safe_action(self.action)
        return None


class VehicleStopCommand(SafeActionCommand):
    type: ClassVar[str] = "vehicle.stop"
    action: ClassVar[SafeAction] = SafeAction.STOP


class VehicleSurfaceCommand(SafeActionCommand):
    type: ClassVar[str] = "vehicle.surface"
    action: ClassVar[SafeAction] = SafeAction.SURFACE


class AgentPingCommand(Command):
    """Bağlantı ve komut yolunu sınar; her adaptörle çalışır."""

    type: ClassVar[str] = "agent.ping"
    requires: ClassVar[builtins.type[object]] = TelemetrySource

    async def execute(self, vehicle: Any) -> str | None:
        return "pong"
