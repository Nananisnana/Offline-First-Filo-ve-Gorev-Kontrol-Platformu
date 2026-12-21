"""Basit araç fiziği (havuz çerçevesi, yerel metre: 50 × 25 m).

Durum: ``x, y, depth, heading, speed, battery_pct, temp_c``. Her adımda araç hedef waypoint'e
``max_yaw_rate`` ile döner, ``cruise_speed``'e doğru hızlanır, derinliği ``max_vz`` ile değiştirir.
Batarya ``k_idle + k_thrust·speed²`` ile azalır; sıcaklık yükle orantılı bir değere gecikmeyle yaklaşır.
Ölçümlere tohumlanabilir Gauss gürültüsü eklenir. Yön: 0° = +y (kuzey), saat yönünde artar.
"""

from __future__ import annotations

import math
import random
from dataclasses import dataclass, field

from fleet_agent.models import Metrics, Waypoint

POOL_WIDTH_M = 50.0
POOL_LENGTH_M = 25.0
MAX_DEPTH_M = 5.0


@dataclass(frozen=True)
class SimParams:
    cruise_speed: float = 1.0  # m/s
    acceleration: float = 0.5  # m/s²
    max_yaw_rate: float = 45.0  # derece/s
    max_vz: float = 0.3  # m/s
    waypoint_radius: float = 1.0  # m
    k_idle: float = 0.01  # %/s
    k_thrust: float = 0.05  # %/s per (m/s)²
    drain_factor: float = 1.0  # hata enjeksiyonu: battery_fast_drain bunu büyütür
    temp_ambient: float = 30.0  # °C (elektronik bölmesi)
    temp_load_gain: float = 10.0  # tam hızda ortama eklenen °C
    temp_tau_s: float = 30.0  # sıcaklık zaman sabiti
    noise: bool = True


@dataclass
class SimState:
    x: float = 5.0
    y: float = 5.0
    depth: float = 0.0
    heading: float = 90.0
    speed: float = 0.0
    battery_pct: float = 100.0
    temp_c: float = 30.0


@dataclass
class StepResult:
    """Bir adımda olan kayda değer şeyler (görev ilerlemesi için)."""

    reached_target: bool = False


@dataclass
class VehicleModel:
    params: SimParams
    state: SimState
    rng: random.Random = field(default_factory=random.Random)

    MAX_SUBSTEP_S = 0.1

    def advance(self, dt: float, target: Waypoint | None, *, ascend: bool = False) -> StepResult:
        """Durumu ``dt`` saniye ilerletir; uzun aralıklar küçük adımlara bölünür.

        ``ascend``: hedef yokken yüzeye doğru ``max_vz`` ile yüksel (güvenli eylem: yüzeye çık).
        """
        result = StepResult()
        remaining = max(0.0, dt)
        while remaining > 1e-9:
            h = min(self.MAX_SUBSTEP_S, remaining)
            if self._step(h, target, ascend):
                result.reached_target = True
                target = None  # hedefe varıldı; bu turun kalanında dur
            remaining -= h
        return result

    def _step(self, dt: float, target: Waypoint | None, ascend: bool = False) -> bool:
        p, s = self.params, self.state
        reached = False
        if target is not None and s.battery_pct > 0:
            dx, dy = target.x - s.x, target.y - s.y
            if math.hypot(dx, dy) <= p.waypoint_radius and abs(target.depth - s.depth) <= 0.3:
                reached = True
                desired_speed = 0.0
            else:
                desired_heading = math.degrees(math.atan2(dx, dy)) % 360.0
                s.heading = _turn_towards(s.heading, desired_heading, p.max_yaw_rate * dt)
                desired_speed = min(p.cruise_speed, target.speed)
                s.depth = _approach(s.depth, target.depth, p.max_vz * dt)
        else:
            desired_speed = 0.0
            if ascend:
                s.depth = _approach(s.depth, 0.0, p.max_vz * dt)
        s.speed = _approach(s.speed, desired_speed, p.acceleration * dt)

        rad = math.radians(s.heading)
        s.x = _clamp(s.x + s.speed * math.sin(rad) * dt, 0.0, POOL_WIDTH_M)
        s.y = _clamp(s.y + s.speed * math.cos(rad) * dt, 0.0, POOL_LENGTH_M)
        s.depth = _clamp(s.depth, 0.0, MAX_DEPTH_M)

        drain = (p.k_idle + p.k_thrust * s.speed**2) * p.drain_factor * dt
        s.battery_pct = max(0.0, s.battery_pct - drain)

        load = (s.speed / p.cruise_speed) ** 2 if p.cruise_speed > 0 else 0.0
        temp_target = p.temp_ambient + p.temp_load_gain * load
        s.temp_c += (temp_target - s.temp_c) * min(1.0, dt / p.temp_tau_s)
        return reached

    def measure(self) -> Metrics:
        """Durumun gürültülü ölçümü (sensör okuması)."""
        s = self.state

        def n(sd: float) -> float:
            return self.rng.gauss(0.0, sd) if self.params.noise else 0.0

        return Metrics(
            battery_pct=round(_clamp(s.battery_pct + n(0.02), 0.0, 100.0), 2),
            depth_m=round(max(0.0, s.depth + n(0.02)), 3),
            heading_deg=round((s.heading + n(0.5)) % 360.0, 1),
            speed_mps=round(max(0.0, s.speed + n(0.01)), 3),
            pos_x=round(s.x + n(0.03), 2),
            pos_y=round(s.y + n(0.03), 2),
            temp_c=round(s.temp_c + n(0.05), 2),
        )


def _clamp(v: float, lo: float, hi: float) -> float:
    return max(lo, min(hi, v))


def _approach(current: float, target: float, max_delta: float) -> float:
    if abs(target - current) <= max_delta:
        return target
    return current + math.copysign(max_delta, target - current)


def _turn_towards(current: float, target: float, max_delta: float) -> float:
    diff = (target - current + 540.0) % 360.0 - 180.0  # [-180, 180)
    if abs(diff) <= max_delta:
        return target % 360.0
    return (current + math.copysign(max_delta, diff)) % 360.0
