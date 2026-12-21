"""Adaptör sözleşme testleri (LSP kanıtı).

Takım arayüz başınadır ve registry'deki BÜTÜN adaptörlere otomatik uygulanır: yeni bir adaptör
registry'ye eklendiği anda bu testler değişmeden onun için de koşar. Bir adaptör yalnız
gerçeklediği arayüzlerin takımını geçmek zorundadır.
"""

import itertools
import math

import pytest

from fleet_agent.adapters.registry import AdapterRegistry
from fleet_agent.config import AgentSettings
from fleet_agent.models import METRIC_NAMES, MissionSpec, TelemetrySample, Waypoint
from fleet_agent.ports import MissionExecutor, SafeActionExecutor, TelemetrySource
from tests.conftest import SIM_DIR


@pytest.fixture(params=AdapterRegistry.names())
def source(request: pytest.FixtureRequest, settings: AgentSettings) -> TelemetrySource:
    return AdapterRegistry.create(request.param, settings)


async def test_telemetry_source_adi_registry_adiyla_aynidir(source: TelemetrySource) -> None:
    assert source.name in AdapterRegistry.names()


async def test_telemetry_source_ornek_semayi_gecer(source: TelemetrySource) -> None:
    await source.start()
    sample = await source.read_sample()
    await source.stop()
    assert isinstance(sample, TelemetrySample)
    TelemetrySample.model_validate(sample.model_dump())
    for metric in METRIC_NAMES:
        assert math.isfinite(sample.m.value(metric))


async def test_telemetry_source_ts_tekduze_artar(source: TelemetrySource) -> None:
    await source.start()
    stamps = [(await source.read_sample()).ts for _ in range(50)]
    await source.stop()
    assert all(b > a for a, b in itertools.pairwise(stamps))


async def test_telemetry_source_yasam_dongusu_tekrarlanabilir(source: TelemetrySource) -> None:
    for _ in range(2):
        await source.start()
        await source.read_sample()
        await source.stop()
    await source.start()
    assert (await source.read_sample()).ts > 0
    await source.stop()


# --- MissionExecutor takımı: yalnız bu arayüzü gerçekleyen adaptörlere uygulanır -----------------


def _adapters_implementing(interface: type) -> list[str]:
    """Registry'deki adaptörlerden ``interface``'i gerçekleyenlerin adları (takım arayüz başınadır)."""
    settings = AgentSettings(
        vehicle_id="probe",
        scenarios_dir=SIM_DIR / "scenarios",
        recordings_dir=SIM_DIR / "recordings",
        recording="pool_run_01.csv",
    )
    return [n for n in AdapterRegistry.names() if isinstance(AdapterRegistry.create(n, settings), interface)]


@pytest.fixture(params=_adapters_implementing(MissionExecutor))
def mission_vehicle(request: pytest.FixtureRequest, settings: AgentSettings) -> MissionExecutor:
    adapter = AdapterRegistry.create(request.param, settings)
    assert isinstance(adapter, MissionExecutor) and isinstance(adapter, TelemetrySource)
    return adapter


async def test_mission_executor_gorev_yuklenir_baslar_waypoint_olaylari_sirayla_gelir(
    mission_vehicle: MissionExecutor,
) -> None:
    source = mission_vehicle
    assert isinstance(source, TelemetrySource)
    await source.start()
    here = (await source.read_sample()).m
    # Bütün waypoint'ler aracın bulunduğu yerde: her okumada bir tanesine varılır (gerçek saat yeter)
    wp = Waypoint(x=here.pos_x, y=here.pos_y, depth=here.depth_m, speed=0.5)
    await mission_vehicle.load_mission(MissionSpec(mission_id="contract", waypoints=[wp, wp, wp]))
    await mission_vehicle.start_mission()
    for _ in range(10):
        await source.read_sample()
    await source.stop()

    events = []
    while not mission_vehicle.events.empty():
        events.append(mission_vehicle.events.get_nowait())
    assert [e.type for e in events] == [
        "MissionAccepted",
        "MissionStarted",
        "WaypointReached",
        "WaypointReached",
        "WaypointReached",
        "MissionCompleted",
    ]
    assert [e.data.get("index") for e in events if e.type == "WaypointReached"] == [0, 1, 2]
    assert all(e.data["missionId"] == "contract" for e in events)
    summary = mission_vehicle.mission_summary()
    assert summary is not None and summary.state == "completed"


@pytest.fixture(params=_adapters_implementing(SafeActionExecutor))
def safe_vehicle(request: pytest.FixtureRequest, settings: AgentSettings) -> SafeActionExecutor:
    adapter = AdapterRegistry.create(request.param, settings)
    assert isinstance(adapter, SafeActionExecutor)
    return adapter


async def test_safe_action_executor_iki_eylemi_de_hatasiz_uygular(safe_vehicle: SafeActionExecutor) -> None:
    from fleet_agent.models import SafeAction

    for action in SafeAction:
        await safe_vehicle.safe_action(action)
