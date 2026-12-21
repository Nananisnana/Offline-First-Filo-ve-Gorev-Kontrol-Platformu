"""SimAdapter görev yürütme: waypoint'lere gider, olayları sırayla üretir."""

from __future__ import annotations

import math

import pytest

from fleet_agent.adapters.sim.adapter import SimAdapter
from fleet_agent.adapters.sim.scenario import InitialState, Scenario
from fleet_agent.models import AgentEvent, MissionSpec, SafeAction, Waypoint
from fleet_agent.ports import MissionError
from tests.conftest import FakeClock

MISSION_ID = "m-1"
SQUARE = [
    Waypoint(x=12, y=5, depth=1.0, speed=1.0),
    Waypoint(x=20, y=5, depth=1.5, speed=1.0),
    Waypoint(x=20, y=12, depth=1.0, speed=1.0),
    Waypoint(x=12, y=12, depth=0.5, speed=1.0),
]


def make(clock: FakeClock, **initial: float) -> SimAdapter:
    scenario = Scenario(
        name="t", params={"noise": False}, initial=InitialState(x=5, y=5, heading=90, **initial)
    )
    return SimAdapter(scenario, "veh-01", clock=clock)


def drain(sim: SimAdapter) -> list[AgentEvent]:
    out = []
    while not sim.events.empty():
        out.append(sim.events.get_nowait())
    return out


async def run_until(
    sim: SimAdapter, clock: FakeClock, done: str, max_s: float = 300, step: float = 0.5
) -> float:
    """Saati adım adım ilerletip örnek okur; ``done`` durumuna gelince geçen süreyi döner."""
    elapsed = 0.0
    while elapsed < max_s:
        clock.advance(step)
        elapsed += step
        await sim.read_sample()
        summary = sim.mission_summary()
        if summary is not None and summary.state == done:
            return elapsed
    raise AssertionError(f"{max_s} sn içinde {done} olmadı: {sim.mission_summary()}")


async def test_dort_waypointlik_gorev_tamamlanir_olaylar_sirali() -> None:
    clock = FakeClock()
    sim = make(clock)
    await sim.start()

    await sim.load_mission(MissionSpec(mission_id=MISSION_ID, waypoints=SQUARE))
    await sim.start_mission()
    elapsed = await run_until(sim, clock, "completed")

    events = drain(sim)
    assert [e.type for e in events] == [
        "MissionAccepted",
        "MissionStarted",
        "WaypointReached",
        "WaypointReached",
        "WaypointReached",
        "WaypointReached",
        "MissionCompleted",
    ]
    assert [e.data.get("index") for e in events if e.type == "WaypointReached"] == [0, 1, 2, 3]
    assert all(e.data["missionId"] == MISSION_ID for e in events)
    assert [e.occurred_at for e in events] == sorted(e.occurred_at for e in events)
    s = sim.model.state
    assert math.hypot(s.x - 12, s.y - 12) <= 1.0  # son waypoint'te
    assert 20 < elapsed < 120  # ~30 m yol, 1 m/s
    summary = sim.mission_summary()
    assert summary is not None and (summary.state, summary.wp) == ("completed", 3)


async def test_duraklatinca_ilerlemez_surdurunce_devam_eder() -> None:
    clock = FakeClock()
    sim = make(clock)
    await sim.load_mission(MissionSpec(mission_id=MISSION_ID, waypoints=SQUARE))
    await sim.start_mission()
    for _ in range(6):
        clock.advance(0.5)
        await sim.read_sample()
    await sim.pause_mission()
    for _ in range(20):  # yavaşlayıp durur
        clock.advance(0.5)
        await sim.read_sample()
    x_paused = sim.model.state.x
    for _ in range(10):
        clock.advance(0.5)
        await sim.read_sample()

    assert sim.model.state.speed == 0
    assert sim.model.state.x == x_paused
    await sim.resume_mission()
    await run_until(sim, clock, "completed")
    types = [e.type for e in drain(sim)]
    assert types[:4] == ["MissionAccepted", "MissionStarted", "MissionPaused", "MissionResumed"]


async def test_durumuna_uymayan_istek_hata_verir() -> None:
    sim = make(FakeClock())
    with pytest.raises(MissionError, match="no_mission"):
        await sim.start_mission()
    await sim.load_mission(MissionSpec(mission_id=MISSION_ID, waypoints=SQUARE))
    with pytest.raises(MissionError, match="invalid_state:accepted"):
        await sim.pause_mission()
    await sim.start_mission()
    with pytest.raises(MissionError, match="busy"):
        await sim.load_mission(MissionSpec(mission_id="m-2", waypoints=SQUARE))


async def test_biten_gorevden_sonra_yeni_gorev_yuklenebilir() -> None:
    sim = make(FakeClock())
    await sim.load_mission(MissionSpec(mission_id=MISSION_ID, waypoints=SQUARE))
    await sim.abort_mission("operator")
    await sim.load_mission(MissionSpec(mission_id="m-2", waypoints=SQUARE))
    summary = sim.mission_summary()
    assert summary is not None and (summary.id, summary.state) == ("m-2", "accepted")
    aborted = [e for e in drain(sim) if e.type == "MissionAborted"]
    assert aborted[0].data == {"missionId": MISSION_ID, "reason": "operator"}


async def test_yuzeye_cik_gorevi_iptal_eder_ve_arac_yukselir() -> None:
    clock = FakeClock()
    sim = make(clock, depth=2.0)
    await sim.load_mission(MissionSpec(mission_id=MISSION_ID, waypoints=SQUARE))
    await sim.start_mission()

    await sim.safe_action(SafeAction.SURFACE)
    for _ in range(40):
        clock.advance(0.5)
        await sim.read_sample()

    assert sim.model.state.depth == 0
    assert sim.model.state.speed == 0
    last = drain(sim)[-1]
    assert (last.type, last.data["reason"]) == ("MissionAborted", "safe_action:surface")


async def test_batarya_biterse_gorev_failed() -> None:
    clock = FakeClock()
    scenario = Scenario(
        name="t", params={"noise": False, "k_idle": 5.0}, initial=InitialState(x=5, y=5, battery_pct=3)
    )
    sim = SimAdapter(scenario, "veh-01", clock=clock)
    await sim.load_mission(MissionSpec(mission_id=MISSION_ID, waypoints=SQUARE))
    await sim.start_mission()
    await run_until(sim, clock, "failed", max_s=10)
    last = drain(sim)[-1]
    assert (last.type, last.data["reason"]) == ("MissionFailed", "battery_depleted")
