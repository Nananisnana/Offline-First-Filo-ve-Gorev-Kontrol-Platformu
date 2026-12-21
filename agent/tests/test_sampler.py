import pytest

from fleet_agent.models import Metrics, TelemetrySample
from fleet_agent.ports import TelemetrySource
from fleet_agent.sampler import Sampler


class CountingSource(TelemetrySource):
    name = "count"

    def __init__(self) -> None:
        self.n = 0

    async def start(self) -> None: ...

    async def stop(self) -> None: ...

    async def read_sample(self) -> TelemetrySample:
        self.n += 1
        m = Metrics(
            battery_pct=100 - self.n, depth_m=0, heading_deg=0, speed_mps=0, pos_x=0, pos_y=0, temp_c=0
        )
        return TelemetrySample(ts=self.n, m=m)


class ListSink:
    def __init__(self) -> None:
        self.items: list[TelemetrySample] = []

    async def add_sample(self, sample: TelemetrySample) -> None:
        self.items.append(sample)


async def test_her_tikta_kaynaktan_okur_ve_hedefe_yazar() -> None:
    sink = ListSink()
    sampler = Sampler(CountingSource(), sink, interval_s=1.0)
    for _ in range(3):
        await sampler.tick()
    assert [s.ts for s in sink.items] == [1, 2, 3]
    assert sampler.samples_taken == 3


async def test_ornek_yazildiktan_sonra_on_sample_cagrilir_hatasi_ornegi_kaybettirmez() -> None:
    sink = ListSink()
    seen: list[int] = []

    async def on_sample(sample: TelemetrySample) -> None:
        seen.append(sample.ts)
        if sample.ts == 2:
            raise RuntimeError("kural hatası")

    sampler = Sampler(CountingSource(), sink, interval_s=1.0, on_sample=on_sample)
    for _ in range(3):
        await sampler.tick()
    assert [s.ts for s in sink.items] == [1, 2, 3]
    assert seen == [1, 2, 3]


def test_ornekleme_araligi_degistirilebilir_gecersiz_deger_reddedilir() -> None:
    sampler = Sampler(CountingSource(), ListSink(), interval_s=1.0)
    sampler.set_interval(0.5)
    assert sampler.interval_s == 0.5
    with pytest.raises(ValueError):
        sampler.set_interval(0)
