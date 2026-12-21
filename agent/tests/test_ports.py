import asyncio

from fleet_agent.models import AgentEvent, Metrics, MissionSpec, MissionSummary, SafeAction, TelemetrySample
from fleet_agent.ports import (
    MissionExecutor,
    SafeActionExecutor,
    TelemetrySource,
    capabilities_of,
)


class OnlyTelemetry(TelemetrySource):
    name = "only-telemetry"

    async def start(self) -> None: ...

    async def stop(self) -> None: ...

    async def read_sample(self) -> TelemetrySample:
        m = Metrics(battery_pct=1, depth_m=0, heading_deg=0, speed_mps=0, pos_x=0, pos_y=0, temp_c=20)
        return TelemetrySample(ts=1, m=m)


class FullVehicle(OnlyTelemetry, MissionExecutor, SafeActionExecutor):
    name = "full"

    def __init__(self) -> None:
        self.events: asyncio.Queue[AgentEvent] = asyncio.Queue()

    def mission_summary(self) -> MissionSummary | None:
        return None

    async def load_mission(self, mission: MissionSpec) -> None: ...

    async def start_mission(self) -> None: ...

    async def pause_mission(self) -> None: ...

    async def resume_mission(self) -> None: ...

    async def abort_mission(self, reason: str) -> None: ...

    async def safe_action(self, action: SafeAction) -> None: ...


def test_yetenekler_gerceklenen_arayuzlerden_turetilir() -> None:
    assert capabilities_of(OnlyTelemetry()) == ["telemetry"]
    assert capabilities_of(FullVehicle()) == ["telemetry", "mission", "safe_action"]


def test_hicbir_arayuzu_gerceklemeyen_nesnenin_yetenegi_yoktur() -> None:
    assert capabilities_of(object()) == []
