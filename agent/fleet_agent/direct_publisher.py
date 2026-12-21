"""Faz 1'in geçici hedefi: örneği hemen yayınlar.

Bağlantı yoksa örnek KAYBOLUR ve sıra numarasında boşluk oluşur. Bu bilinçli: yürüyen iskeletin
sorunu görünür kılması için. Faz 2'de yerini kalıcı SQLite ``Outbox`` alır (ADR-05).
"""

from __future__ import annotations

import time

import structlog

from fleet_agent.models import SampleRecord, TelemetryMessage, TelemetrySample
from fleet_agent.uplink import NotConnectedError, Uplink

log = structlog.get_logger("direct_publisher")


class DirectPublisher:
    def __init__(self, uplink: Uplink) -> None:
        self._uplink = uplink
        self.last_seq = 0
        self.dropped = 0

    async def add_sample(self, sample: TelemetrySample) -> None:
        self.last_seq += 1
        record = SampleRecord(seq=self.last_seq, ts=sample.ts, m=sample.m)
        msg = TelemetryMessage(
            vehicle_id=self._uplink.vehicle_id, sent_at=int(time.time() * 1000), samples=[record]
        )
        try:
            await self._uplink.publish("telemetry", msg.to_json())
        except NotConnectedError:
            self.dropped += 1
            if self.dropped == 1 or self.dropped % 50 == 0:
                log.warning("sample_dropped_offline", seq=self.last_seq, dropped=self.dropped)
