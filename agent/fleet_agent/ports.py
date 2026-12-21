"""Araç arayüzleri (ADR-08).

Tek büyük ``VehicleAdapter`` yerine üç küçük arayüz (ISP): her adaptör yalnız yapabildiğini
gerçekler, hiçbir gerçekleme "desteklenmiyor" hatası fırlatmaz (LSP). Çekirdek yalnız bu
arayüzlere bağımlıdır, somut adaptörlere değil (DIP; import-linter P1).
"""

from __future__ import annotations

import asyncio
from abc import ABC, abstractmethod

from fleet_agent.models import AgentEvent, MissionSpec, MissionSummary, SafeAction, TelemetrySample


class TelemetrySource(ABC):
    """Strategy deseninin arayüzü: ``Sampler`` hangi araçtan örnek aldığını bilmez."""

    name: str

    @abstractmethod
    async def start(self) -> None: ...

    @abstractmethod
    async def stop(self) -> None: ...

    @abstractmethod
    async def read_sample(self) -> TelemetrySample:
        """Bir örnek döndürür; ardışık çağrılarda ``ts`` tekdüze artar."""


class MissionError(Exception):
    """Görev isteği aracın şu anki durumunda yapılamaz (ör. görev yokken başlat). Komut ``failed`` olur."""

    def __init__(self, detail: str) -> None:
        super().__init__(detail)
        self.detail = detail


class MissionExecutor(ABC):
    """Görev yürütebilen araç. Görev ilerledikçe ``events`` kuyruğuna olay koyar
    (``MissionAccepted``, ``MissionStarted``, ``WaypointReached`` …; ``data`` en az ``missionId`` taşır).
    Yapılamayan istekte ``MissionError`` fırlatır."""

    events: asyncio.Queue[AgentEvent]

    @abstractmethod
    def mission_summary(self) -> MissionSummary | None:
        """Yüklü görevin özeti (``state`` mesajına girer); görev yoksa ``None``."""

    @abstractmethod
    async def load_mission(self, mission: MissionSpec) -> None: ...

    @abstractmethod
    async def start_mission(self) -> None: ...

    @abstractmethod
    async def pause_mission(self) -> None: ...

    @abstractmethod
    async def resume_mission(self) -> None: ...

    @abstractmethod
    async def abort_mission(self, reason: str) -> None: ...


class SafeActionExecutor(ABC):
    """Acil güvenli eylem uygulayabilen araç (dur, yüzeye çık)."""

    @abstractmethod
    async def safe_action(self, action: SafeAction) -> None: ...


CAPABILITY_TELEMETRY = "telemetry"
CAPABILITY_MISSION = "mission"
CAPABILITY_SAFE_ACTION = "safe_action"


def capabilities_of(adapter: object) -> list[str]:
    """Yetenek listesi beyan edilmez, gerçeklenen arayüzlerden türetilir."""
    caps: list[str] = []
    if isinstance(adapter, TelemetrySource):
        caps.append(CAPABILITY_TELEMETRY)
    if isinstance(adapter, MissionExecutor):
        caps.append(CAPABILITY_MISSION)
    if isinstance(adapter, SafeActionExecutor):
        caps.append(CAPABILITY_SAFE_ACTION)
    return caps
