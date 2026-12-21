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
