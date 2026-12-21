"""Simüle araç adaptörü: üç arayüzü de gerçekler (Strategy deseninin bir gerçeklemesi, ADR-08)."""

from __future__ import annotations

import asyncio
import random
import time
import zlib
from collections.abc import Callable
from dataclasses import dataclass, replace
from typing import Any

import structlog

from fleet_agent.adapters.sim.model import SimParams, SimState, VehicleModel
from fleet_agent.adapters.sim.scenario import Scenario, load_scenario
from fleet_agent.config import AgentSettings
from fleet_agent.models import AgentEvent, MissionSpec, MissionSummary, SafeAction, TelemetrySample, Waypoint
from fleet_agent.ports import MissionError, MissionExecutor, SafeActionExecutor, TelemetrySource

Clock = Callable[[], float]  # epoch saniye

log = structlog.get_logger("sim")

# Görev durumları (sunucudaki durum adlarıyla aynı, küçük harf)
ACCEPTED, RUNNING, PAUSED = "accepted", "running", "paused"
COMPLETED, ABORTED, FAILED = "completed", "aborted", "failed"
FINISHED = frozenset({COMPLETED, ABORTED, FAILED})


@dataclass
class _Mission:
    spec: MissionSpec
    state: str = ACCEPTED
    next_wp: int = 0
    """Sıradaki hedef waypoint."""

    @property
    def reached(self) -> int:
        return self.next_wp - 1

    @property
    def finished(self) -> bool:
        return self.state in FINISHED

    @property
    def target(self) -> Waypoint | None:
        if self.state != RUNNING or self.next_wp >= len(self.spec.waypoints):
            return None
        return self.spec.waypoints[self.next_wp]


class SimAdapter(TelemetrySource, MissionExecutor, SafeActionExecutor):
    """Fizik modelini zamanla ilerletir ve her okumada bir telemetri örneği üretir.

    Model, iki okuma arasında geçen gerçek süre kadar ilerletilir; saat dışarıdan verilebilir
    (testlerde sahte saat → deterministik sonuç). Görev yürütülürken araç sıradaki waypoint'e yönelir;
    waypoint yarıçapına girince ``WaypointReached``, son waypoint'te ``MissionCompleted`` olayı üretir.
    Olaylar ``events`` kuyruğuna konur; ``EventPump`` onları outbox'a taşır.
    """

    name = "sim"

    def __init__(
        self, scenario: Scenario, vehicle_id: str, *, seed: int | None = None, clock: Clock = time.time
    ) -> None:
        self.scenario = scenario
        self.vehicle_id = vehicle_id
        self._clock = clock
        base_seed = seed if seed is not None else scenario.seed
        # Aynı senaryodaki araçlar farklı gürültü üretsin: tohum araç kimliğiyle karıştırılır
        rng_seed = None if base_seed is None else base_seed ^ zlib.crc32(vehicle_id.encode())
        init = scenario.initial_for(vehicle_id)
        params = SimParams(**scenario.params)  # type: ignore[arg-type]
        self.model = VehicleModel(
            params=params,
            state=SimState(
                x=init.x,
                y=init.y,
                depth=init.depth,
                heading=init.heading,
                battery_pct=init.battery_pct,
                temp_c=init.temp_c,
            ),
            rng=random.Random(rng_seed),
        )
        self._base_params = params
        self._started_at: float | None = None
        self._last_t: float | None = None
        self._last_ts_ms = 0
        self.events: asyncio.Queue[AgentEvent] = asyncio.Queue()
        self._mission: _Mission | None = None
        self._surfacing = False

    @classmethod
    def from_settings(cls, settings: AgentSettings) -> SimAdapter:
        scenario = load_scenario(settings.scenarios_dir / settings.scenario)
        return cls(scenario, settings.vehicle_id, seed=settings.seed)

    # --- TelemetrySource ---------------------------------------------------------------------

    async def start(self) -> None:
        now = self._clock()
        self._started_at = now
        self._last_t = now

    async def stop(self) -> None:
        self._last_t = None

    async def read_sample(self) -> TelemetrySample:
        now = self._clock()
        if self._last_t is None:  # start() çağrılmadan okunursa şimdiden başla
            await self.start()
        assert self._last_t is not None and self._started_at is not None
        self._apply_faults(now - self._started_at)
        mission = self._mission
        step = self.model.advance(
            now - self._last_t, mission.target if mission else None, ascend=self._surfacing
        )
        self._last_t = now
        if mission is not None and mission.state == RUNNING:
            self._progress(mission, reached=step.reached_target)

        ts_ms = int(now * 1000)
        if ts_ms <= self._last_ts_ms:  # sözleşme: ts tekdüze artar
            ts_ms = self._last_ts_ms + 1
        self._last_ts_ms = ts_ms
        return TelemetrySample(ts=ts_ms, m=self.model.measure())

    def _apply_faults(self, elapsed_s: float) -> None:
        factor = 1.0
        for fault in self.scenario.faults:
            if fault.type == "battery_fast_drain" and elapsed_s >= fault.after_s:
                factor *= fault.factor
        if self.model.params.drain_factor != factor:
            self.model.params = replace(self._base_params, drain_factor=factor)

    # --- MissionExecutor ---------------------------------------------------------------------

    def mission_summary(self) -> MissionSummary | None:
        m = self._mission
        return None if m is None else MissionSummary(id=m.spec.mission_id, state=m.state, wp=m.reached)

    async def load_mission(self, mission: MissionSpec) -> None:
        current = self._mission
        if current is not None and not current.finished:
            raise MissionError("busy")
        self._mission = _Mission(mission)
        self._surfacing = False
        self._emit("MissionAccepted")

    async def start_mission(self) -> None:
        self._transition({ACCEPTED}, RUNNING, "MissionStarted")

    async def pause_mission(self) -> None:
        self._transition({RUNNING}, PAUSED, "MissionPaused")

    async def resume_mission(self) -> None:
        self._transition({PAUSED}, RUNNING, "MissionResumed")

    async def abort_mission(self, reason: str) -> None:
        self._transition({ACCEPTED, RUNNING, PAUSED}, ABORTED, "MissionAborted", reason=reason)

    # --- SafeActionExecutor ------------------------------------------------------------------

    async def safe_action(self, action: SafeAction) -> None:
        """Dur: hedefi bırak, yavaşla. Yüzeye çık: dur ve yüksel. Yürüyen görev varsa iptal edilir."""
        mission = self._mission
        if mission is not None and not mission.finished:
            self._transition(
                {ACCEPTED, RUNNING, PAUSED}, ABORTED, "MissionAborted", reason=f"safe_action:{action.value}"
            )
        self._surfacing = action == SafeAction.SURFACE
        log.warning("safe_action", action=action.value)

    # --- iç işler ----------------------------------------------------------------------------

    def _progress(self, mission: _Mission, *, reached: bool) -> None:
        if reached:
            index = mission.next_wp
            mission.next_wp += 1
            self._emit("WaypointReached", index=index)
            if mission.next_wp >= len(mission.spec.waypoints):
                mission.state = COMPLETED
                self._emit("MissionCompleted")
                return
        if self.model.state.battery_pct <= 0:
            mission.state = FAILED
            self._emit("MissionFailed", reason="battery_depleted")

    def _transition(self, allowed: set[str], to: str, event: str, **data: Any) -> None:
        mission = self._mission
        if mission is None:
            raise MissionError("no_mission")
        if mission.state not in allowed:
            raise MissionError(f"invalid_state:{mission.state}")
        mission.state = to
        self._emit(event, **data)

    def _emit(self, event_type: str, **data: Any) -> None:
        assert self._mission is not None
        event = AgentEvent(
            type=event_type,
            occurred_at=int(self._clock() * 1000),
            data={"missionId": self._mission.spec.mission_id, **data},
        )
        self.events.put_nowait(event)
        log.info("mission_event", type=event_type, mission_id=self._mission.spec.mission_id, **data)
