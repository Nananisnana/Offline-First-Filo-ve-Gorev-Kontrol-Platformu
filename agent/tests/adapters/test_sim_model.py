import random

import pytest

from fleet_agent.adapters.sim.model import (
    POOL_LENGTH_M,
    POOL_WIDTH_M,
    SimParams,
    SimState,
    VehicleModel,
)
from fleet_agent.models import Waypoint


def model(**params: float) -> VehicleModel:
    return VehicleModel(SimParams(noise=False, **params), SimState(x=5, y=5, heading=0), random.Random(0))


def test_hedef_yokken_arac_durur_ve_batarya_bosta_azalir() -> None:
    m = model(k_idle=0.01)
    m.advance(100, target=None)
    assert m.state.speed == 0
    assert m.state.battery_pct == pytest.approx(99.0)


def test_arac_hedefe_doner_ilerler_ve_varinca_bildirir() -> None:
    m = model()
    target = Waypoint(x=20, y=5, depth=1.0, speed=1.0)  # doğuda: yön 90°
    result = m.advance(1.0, target)
    assert not result.reached_target
    assert 0 < m.state.heading <= 90
    reached = any(m.advance(1.0, target).reached_target for _ in range(60))
    assert reached
    assert m.state.x == pytest.approx(20, abs=1.0)
    assert m.state.depth == pytest.approx(1.0, abs=0.3)


def test_hizli_bosalma_hatasi_bataryayi_kat_kat_azaltir() -> None:
    normal, fault = model(k_idle=0.01), model(k_idle=0.01, drain_factor=10)
    normal.advance(10, None)
    fault.advance(10, None)
    assert (100 - fault.state.battery_pct) == pytest.approx(10 * (100 - normal.state.battery_pct))


def test_konum_havuz_sinirlari_icinde_kalir() -> None:
    m = model(cruise_speed=3.0)
    m.advance(120, Waypoint(x=500, y=-500, depth=50, speed=3.0))
    assert 0 <= m.state.x <= POOL_WIDTH_M
    assert 0 <= m.state.y <= POOL_LENGTH_M


def test_ayni_tohum_ayni_olcumleri_uretir() -> None:
    def run() -> list[float]:
        m = VehicleModel(SimParams(), SimState(), random.Random(42))
        return [m.measure().battery_pct for _ in range(5)]

    assert run() == run()


def test_sicaklik_hizla_artar_ve_durunca_ortama_doner() -> None:
    m = model(temp_ambient=30, temp_load_gain=10, temp_tau_s=10)
    m.state.temp_c = 30
    m.advance(30, Waypoint(x=50, y=5, depth=0, speed=1.0))  # hedefe varmadan, tam hızda
    hot = m.state.temp_c
    assert hot > 35
    m.advance(120, None)
    assert m.state.temp_c < hot
