"""Command deseninin soyut komutu (ADR-10).

Operatör isteği ağ üzerinde bir zarf (``CommandEnvelope``) olarak gelir; ``CommandFactory`` onu tipine
uygun bir ``Command`` nesnesine çevirir. Komut, yürütmek için hangi araç arayüzüne ihtiyaç duyduğunu
``requires`` ile beyan eder: ``CommandExecutor`` (çağıran) adaptör o arayüzü gerçeklemiyorsa komutu
yürütmeden ``rejected`` (``unsupported``) yanıtlar. Araç arayüzleri komutun alıcısıdır (receiver).
"""

from __future__ import annotations

import builtins
from abc import ABC, abstractmethod
from typing import Any, ClassVar

from fleet_agent.models import CommandEnvelope


class CommandFailedError(Exception):
    """Komut yürütüldü ama başarısız oldu; ``detail`` onaya yazılır."""

    def __init__(self, detail: str) -> None:
        super().__init__(detail)
        self.detail = detail


class Command(ABC):
    type: ClassVar[str]
    requires: ClassVar[builtins.type[object]]
    """Gereken arayüz: ``MissionExecutor`` | ``SafeActionExecutor`` | ``TelemetrySource``."""

    def __init__(self, envelope: CommandEnvelope) -> None:
        self.envelope = envelope
        self.validate(envelope.args)

    @property
    def cmd_id(self) -> str:
        return self.envelope.cmd_id

    def validate(self, args: dict[str, Any]) -> None:  # noqa: B027 - isteğe bağlı kanca
        """Argümanları denetler; geçersizse ``ValueError`` (komut ``rejected``)."""

    @abstractmethod
    async def execute(self, vehicle: Any) -> str | None:
        """Komutu alıcıda yürütür; isteğe bağlı bir ayrıntı döndürür. ``vehicle`` ``requires`` tipindedir."""
