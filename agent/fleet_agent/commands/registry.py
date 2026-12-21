"""``CommandFactory``: komut tipi adından doğru ``Command`` sınıfını üretir (Factory deseni).

Sunucudaki ``CommandTypes`` sabitleriyle aynı adlar kullanılır (plan 6.4).
"""

from __future__ import annotations

from fleet_agent.commands.base import Command
from fleet_agent.commands.handlers import (
    AgentPingCommand,
    MissionAbortCommand,
    MissionAssignCommand,
    MissionPauseCommand,
    MissionResumeCommand,
    MissionStartCommand,
    VehicleStopCommand,
    VehicleSurfaceCommand,
)
from fleet_agent.models import CommandEnvelope

_COMMANDS: dict[str, type[Command]] = {
    cls.type: cls
    for cls in (
        MissionAssignCommand,
        MissionStartCommand,
        MissionPauseCommand,
        MissionResumeCommand,
        MissionAbortCommand,
        VehicleStopCommand,
        VehicleSurfaceCommand,
        AgentPingCommand,
    )
}


class UnknownCommandError(ValueError):
    pass


class CommandFactory:
    @staticmethod
    def types() -> list[str]:
        return sorted(_COMMANDS)

    @staticmethod
    def from_envelope(envelope: CommandEnvelope) -> Command:
        """Zarfı komut nesnesine çevirir.

        Bilinmeyen tip ``UnknownCommandError``, geçersiz argüman ``ValueError`` fırlatır.
        """
        try:
            cls = _COMMANDS[envelope.type]
        except KeyError:
            raise UnknownCommandError(envelope.type) from None
        return cls(envelope)
