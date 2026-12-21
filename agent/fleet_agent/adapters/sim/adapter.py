"""Simüle araç adaptörü (Strategy deseninin bir gerçeklemesi)."""

from __future__ import annotations

import random
import time
import zlib
from collections.abc import Callable
from dataclasses import replace

from fleet_agent.adapters.sim.model import SimParams, SimState, VehicleModel
from fleet_agent.adapters.sim.scenario import Scenario, load_scenario
from fleet_agent.config import AgentSettings
from fleet_agent.models import TelemetrySample
from fleet_agent.ports import TelemetrySource

Clock = Callable[[], float]  # epoch saniye


class SimAdapter(TelemetrySource):
    """Fizik modelini zamanla ilerletir ve her okumada bir telemetri örneği üretir.

    Model, iki okuma arasında geçen gerçek süre kadar ilerletilir; saat dışarıdan verilebilir
    (testlerde sahte saat → deterministik sonuç).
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

    @classmethod
    def from_settings(cls, settings: AgentSettings) -> SimAdapter:
        scenario = load_scenario(settings.scenarios_dir / settings.scenario)
        return cls(scenario, settings.vehicle_id, seed=settings.seed)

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
        self.model.advance(now - self._last_t, target=None)
        self._last_t = now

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
