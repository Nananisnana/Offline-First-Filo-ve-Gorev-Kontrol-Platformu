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
from fleet_agent.models import METRIC_NAMES, TelemetrySample
from fleet_agent.ports import TelemetrySource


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
