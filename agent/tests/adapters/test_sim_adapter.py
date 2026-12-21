from fleet_agent.adapters.sim.adapter import SimAdapter
from fleet_agent.adapters.sim.scenario import Fault, InitialState, Scenario
from tests.conftest import FakeClock


async def test_okumalar_arasinda_gecen_sure_kadar_model_ilerler() -> None:
    clock = FakeClock()
    scenario = Scenario(
        name="t", params={"noise": False, "k_idle": 0.1}, initial=InitialState(battery_pct=50)
    )
    sim = SimAdapter(scenario, "veh-01", seed=1, clock=clock)
    await sim.start()
    first = await sim.read_sample()
    clock.advance(10)
    second = await sim.read_sample()
    assert second.ts - first.ts == 10_000
    assert second.m.battery_pct == 49.0


async def test_hata_enjeksiyonu_belirtilen_sureden_sonra_baslar() -> None:
    clock = FakeClock()
    scenario = Scenario(
        name="t",
        params={"noise": False, "k_idle": 0.1},
        faults=[Fault(type="battery_fast_drain", after_s=10, factor=10)],
    )
    sim = SimAdapter(scenario, "veh-01", clock=clock)
    await sim.start()
    clock.advance(5)
    assert (await sim.read_sample()).m.battery_pct == 99.5  # henüz normal
    clock.advance(6)
    s = await sim.read_sample()
    assert s.m.battery_pct < 99.5 - 0.1 * 6  # artık hızlı boşalıyor


async def test_arac_basina_baslangic_durumu_senaryodan_gelir() -> None:
    scenario = Scenario(
        name="t",
        params={"noise": False},
        vehicles={"veh-02": InitialState(x=5, y=12.5, battery_pct=96)},
    )
    sim = SimAdapter(scenario, "veh-02", clock=FakeClock())
    s = await sim.read_sample()
    assert (s.m.pos_y, s.m.battery_pct) == (12.5, 96.0)
