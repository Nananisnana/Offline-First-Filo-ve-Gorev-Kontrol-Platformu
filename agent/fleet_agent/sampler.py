"""Sampler: her ``interval_s`` saniyede kaynaktan bir örnek alır ve hedefe (sink) yazar.

Sampler yalnız örnekler (SRP); örneğin nereye gittiğini ve ağın durumunu bilmez. Örnek diske
yazıldıktan sonra ``on_sample`` (çalışma zamanında kural motoru) çağrılır; onun hatası örneği kaybettirmez.
Kaynak bir Strategy'dir: ``TelemetrySource`` arayüzünün hangi gerçeklemesi olduğu önemsizdir.
"""

from __future__ import annotations

import asyncio
import time
from collections.abc import Awaitable, Callable
from typing import Protocol

import structlog

from fleet_agent.models import TelemetrySample
from fleet_agent.ports import TelemetrySource

log = structlog.get_logger("sampler")


class SampleSink(Protocol):
    """Örneğin yazılacağı yer. Çalışma zamanında ``Outbox``; testte basit bir liste."""

    async def add_sample(self, sample: TelemetrySample) -> object: ...


class Sampler:
    def __init__(
        self,
        source: TelemetrySource,
        sink: SampleSink,
        interval_s: float,
        monotonic: Callable[[], float] = time.monotonic,
        on_sample: Callable[[TelemetrySample], Awaitable[None]] | None = None,
    ) -> None:
        if interval_s <= 0:
            raise ValueError("interval_s > 0 olmalı")
        self.source = source
        self.sink = sink
        self.interval_s = interval_s
        self._monotonic = monotonic
        self._on_sample = on_sample
        self.samples_taken = 0

    async def tick(self) -> TelemetrySample:
        sample = await self.source.read_sample()
        await self.sink.add_sample(sample)
        self.samples_taken += 1
        if self._on_sample is not None:
            try:
                await self._on_sample(sample)
            except Exception:
                log.exception("on_sample_failed")
        return sample

    def set_interval(self, interval_s: float) -> None:
        if interval_s <= 0:
            raise ValueError("interval_s > 0 olmalı")
        if interval_s != self.interval_s:
            log.info("sample_interval_changed", interval_s=interval_s)
            self.interval_s = interval_s

    async def run(self) -> None:
        next_at = self._monotonic()
        while True:
            try:
                await self.tick()
            except Exception:  # bir örnekteki hata örneklemeyi durdurmaz
                log.exception("sample_failed")
            next_at += self.interval_s
            delay = next_at - self._monotonic()
            if delay < -self.interval_s:  # çok geride kaldıysak yeniden hizalan
                next_at = self._monotonic()
                delay = 0.0
            await asyncio.sleep(max(0.0, delay))
