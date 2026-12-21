"""MQTT bağlantısı (istemci-sunucu: araç yalnız dışarı bağlanır, hiçbir port dinlemez; ADR-06).

- MQTT 5, ``clean_start=False`` + oturum süresi: araç çevrimdışıyken verilen komutlar
  broker'daki kalıcı oturumda bekler.
- LWT: bağlantı beklenmedik koparsa broker ``fleet/{id}/state``'e ``online=false`` yazar (retained).
- Bağlantı hatasında üstel bekleme ile yeniden bağlanır.
- ``Drainer`` outbox'ı boşaltır: önce olaylar ve komut onayları, sonra 200'lük telemetri; aynı anda
  en çok 4 onaysız mesaj. Satır yalnız PUBACK gelince ``acked`` olur (ADR-05).
"""

from __future__ import annotations

import asyncio
import contextlib
import time
from collections.abc import Awaitable, Callable
from typing import Protocol

import aiomqtt
import structlog
from paho.mqtt.packettypes import PacketTypes
from paho.mqtt.properties import Properties
from pydantic import ValidationError

from fleet_agent.backoff import Backoff
from fleet_agent.config import AgentSettings
from fleet_agent.models import (
    CommandEnvelope,
    EventRecord,
    EventsMessage,
    SampleRecord,
    StateMessage,
    TelemetryMessage,
)
from fleet_agent.outbox import KIND_CMD_ACK, KIND_EVENT, KIND_TELEMETRY, Batch, Outbox

log = structlog.get_logger("uplink")

SESSION_EXPIRY_S = 7 * 24 * 3600
KEEPALIVE_S = 5
PUBLISH_TIMEOUT_S = 10.0
MAX_INFLIGHT = 4
DRAIN_LOG_THRESHOLD = 50
"""Bu kadar ya da daha fazla satır birikmişse, yetişildiğinde ``outbox_drained`` bildirilir."""
CAUGHT_UP_ROWS = 5
"""Bekleyen satır bu sayıya inince kuyruğa yetişilmiş sayılır (örnekleme sürdüğü için tam 0 beklenmez)."""


class NotConnectedError(RuntimeError):
    pass


def topic(vehicle_id: str, suffix: str) -> str:
    return f"fleet/{vehicle_id}/{suffix}"


CommandHandler = Callable[[CommandEnvelope], Awaitable[object]]
ConfigHandler = Callable[[bytes | bytearray | str], Awaitable[object]]


class Uplink:
    def __init__(
        self,
        settings: AgentSettings,
        state_provider: Callable[[], StateMessage],
        backoff: Backoff | None = None,
        on_command: CommandHandler | None = None,
        on_config: ConfigHandler | None = None,
    ) -> None:
        self.settings = settings
        self.vehicle_id = settings.vehicle_id
        self._state_provider = state_provider
        self._on_command = on_command
        self._on_config = on_config
        self._backoff = backoff or Backoff(initial=1.0, maximum=60.0)
        self._client: aiomqtt.Client | None = None
        self.connected = asyncio.Event()

    def _make_client(self) -> aiomqtt.Client:
        will_payload = StateMessage(vehicle_id=self.vehicle_id, online=False, reason="lwt").to_json()
        connect_props = Properties(PacketTypes.CONNECT)  # type: ignore[no-untyped-call]
        connect_props.SessionExpiryInterval = SESSION_EXPIRY_S
        return aiomqtt.Client(
            hostname=self.settings.mqtt_host,
            port=self.settings.mqtt_port,
            username=self.settings.mqtt_user,
            password=self.settings.mqtt_password,
            identifier=self.vehicle_id,
            protocol=aiomqtt.ProtocolVersion.V5,
            clean_start=False,
            keepalive=KEEPALIVE_S,
            properties=connect_props,
            will=aiomqtt.Will(topic(self.vehicle_id, "state"), will_payload, qos=1, retain=True),
            timeout=10,
        )

    async def run(self) -> None:
        while True:
            try:
                async with self._make_client() as client:
                    self._client = client
                    self._backoff.reset()
                    # Kalıcı oturum: abonelik broker'da kalır; çevrimdışıyken gelen komutlar
                    # bağlanınca teslim edilir. ``config`` retained: her abonelikte son sürüm gelir.
                    await client.subscribe(topic(self.vehicle_id, "cmd"), qos=1)
                    await client.subscribe(topic(self.vehicle_id, "config"), qos=1)
                    await self.publish_state()
                    self.connected.set()
                    log.info("mqtt_connected", host=self.settings.mqtt_host)
                    async for message in client.messages:
                        await self._dispatch(str(message.topic), message.payload)
            except aiomqtt.MqttError as exc:
                was_connected = self.connected.is_set()
                self.connected.clear()
                self._client = None
                delay = self._backoff.next()
                log.warning(
                    "mqtt_disconnected" if was_connected else "mqtt_connect_failed",
                    error=str(exc),
                    retry_in_s=round(delay, 1),
                )
                await asyncio.sleep(delay)

    async def _dispatch(self, message_topic: str, payload: object) -> None:
        """Gelen mesajı işler. Bozuk bir mesaj ya da işleyici hatası bağlantıyı düşürmez."""
        if message_topic == topic(self.vehicle_id, "config"):
            await self._dispatch_config(payload)
            return
        if message_topic != topic(self.vehicle_id, "cmd") or self._on_command is None:
            return
        try:
            raw = payload.decode() if isinstance(payload, bytes | bytearray) else str(payload)
            envelope = CommandEnvelope.model_validate_json(raw)
        except (ValidationError, UnicodeDecodeError) as exc:
            log.warning("command_invalid", error=str(exc)[:200])
            return
        try:
            await self._on_command(envelope)
        except Exception:
            log.exception("command_handler_failed", cmd_id=envelope.cmd_id)

    async def _dispatch_config(self, payload: object) -> None:
        if self._on_config is None:
            return
        data = payload if isinstance(payload, bytes | bytearray | str) else str(payload)
        try:
            await self._on_config(data)
        except Exception:
            log.exception("config_handler_failed")

    async def publish(self, suffix: str, payload: str, *, retain: bool = False) -> None:
        """QoS 1 yayın; broker PUBACK verene kadar bekler. Bağlantı yoksa ``NotConnectedError``."""
        client = self._client
        if client is None:
            raise NotConnectedError(self.vehicle_id)
        try:
            await client.publish(
                topic(self.vehicle_id, suffix), payload, qos=1, retain=retain, timeout=PUBLISH_TIMEOUT_S
            )
        except aiomqtt.MqttError as exc:
            raise NotConnectedError(str(exc)) from exc

    async def publish_state(self) -> None:
        await self.publish("state", self._state_provider().to_json(), retain=True)


# --- Boşaltma ----------------------------------------------------------------------------------


class Publisher(Protocol):
    """Drainer'ın gördüğü bağlantı yüzü (test için sahte gerçekleme verilebilir)."""

    connected: asyncio.Event

    async def publish(self, suffix: str, payload: str, *, retain: bool = False) -> None: ...


_SUFFIX = {KIND_TELEMETRY: "telemetry", KIND_EVENT: "events", KIND_CMD_ACK: "cmd-ack"}


def encode_batch(vehicle_id: str, batch: Batch, sent_at_ms: int) -> tuple[str, str]:
    """Outbox satırlarını MQTT mesajına çevirir: (konu son eki, JSON gövde)."""
    if batch.kind == KIND_TELEMETRY:
        samples = [SampleRecord.model_validate_json(r.payload) for r in batch.rows]
        msg = TelemetryMessage(vehicle_id=vehicle_id, sent_at=sent_at_ms, samples=samples)
        return _SUFFIX[KIND_TELEMETRY], msg.to_json()
    if batch.kind == KIND_EVENT:
        events = [EventRecord.model_validate_json(r.payload) for r in batch.rows]
        return _SUFFIX[KIND_EVENT], EventsMessage(vehicle_id=vehicle_id, events=events).to_json()
    if batch.kind == KIND_CMD_ACK:
        return _SUFFIX[KIND_CMD_ACK], batch.rows[0].payload
    raise ValueError(f"bilinmeyen outbox türü: {batch.kind}")


class Drainer:
    """Bağlantı sürdükçe outbox'ı boşaltır.

    Her bağlantı bir "oturum"dur: imleçler sıfırdan başlar, yani önceki bağlantıda gönderilmiş ama
    onayı gelmemiş satırlar yeniden gönderilir (en az bir kez teslim; tekilliği sunucu sağlar).
    İlk gönderim hatasında oturum biter; yoldaki gönderimler iptal edilir, satırları onaysız kalır.
    """

    def __init__(
        self,
        outbox: Outbox,
        link: Publisher,
        vehicle_id: str,
        *,
        max_inflight: int = MAX_INFLIGHT,
        idle_wait_s: float = 1.0,
        on_drained: Callable[[], Awaitable[None]] | None = None,
        clock: Callable[[], float] = time.time,
    ) -> None:
        if max_inflight < 1:
            raise ValueError("max_inflight >= 1 olmalı")
        self.outbox = outbox
        self.link = link
        self.vehicle_id = vehicle_id
        self.max_inflight = max_inflight
        self.idle_wait_s = idle_wait_s
        self._on_drained = on_drained
        self._clock = clock
        self._inflight = 0
        self._backlog_peak = 0
        self._backlog_since = 0.0
        self.max_inflight_seen = 0
        self.messages_sent = 0

    async def run(self) -> None:
        while True:
            await self.link.connected.wait()
            try:
                await self.drain_session()
            except* NotConnectedError as group:
                log.info("drain_paused", error=str(group.exceptions[0]), pending=self.outbox.pending_count)
            except* Exception:
                # Beklenmeyen hata (ör. bozuk satır, disk) boşaltmayı öldürmez; loglanır ve yeniden denenir.
                log.exception("drain_failed", pending=self.outbox.pending_count)
            # Bağlantı bayrağı henüz düşmediyse hemen yeniden denememek için kısa bekleme.
            await asyncio.sleep(0.5)

    async def drain_session(self) -> None:
        sem = asyncio.Semaphore(self.max_inflight)
        cursor_priority = 0
        cursor_telemetry = 0
        # Süre bağlantı anından ölçülür: "bağlanınca biriken kuyruk kaç saniyede boşaldı" (NFR-1).
        self._backlog_peak = 0
        self._track_backlog()
        async with asyncio.TaskGroup() as tg:
            while True:
                await sem.acquire()
                self.outbox.changed.clear()
                batch = await self.outbox.next_batch(
                    after_priority=cursor_priority, after_telemetry=cursor_telemetry
                )
                if batch is None:
                    sem.release()
                    with contextlib.suppress(TimeoutError):
                        await asyncio.wait_for(self.outbox.changed.wait(), self.idle_wait_s)
                    continue
                if batch.kind == KIND_TELEMETRY:
                    cursor_telemetry = batch.last_id
                else:
                    cursor_priority = batch.last_id
                self._track_backlog()
                tg.create_task(self._send(batch, sem))

    def _track_backlog(self) -> None:
        pending = self.outbox.pending_count
        if pending > self._backlog_peak:
            if self._backlog_peak == 0:
                self._backlog_since = self._clock()
            self._backlog_peak = pending

    async def _send(self, batch: Batch, sem: asyncio.Semaphore) -> None:
        self._inflight += 1
        self.max_inflight_seen = max(self.max_inflight_seen, self._inflight)
        try:
            suffix, payload = encode_batch(self.vehicle_id, batch, int(self._clock() * 1000))
            await self.link.publish(suffix, payload)
            await self.outbox.mark_acked(batch)
            self.messages_sent += 1
            if self._backlog_peak and self.outbox.pending_count <= CAUGHT_UP_ROWS:
                peak, since = self._backlog_peak, self._backlog_since
                self._backlog_peak = 0
                if peak >= DRAIN_LOG_THRESHOLD:
                    await self._drained(peak, self._clock() - since)
        finally:
            self._inflight -= 1
            sem.release()

    async def _drained(self, rows: int, duration_s: float) -> None:
        log.info("outbox_drained", rows=rows, duration_s=round(duration_s, 2))
        if self._on_drained is not None:
            with contextlib.suppress(NotConnectedError):
                await self._on_drained()
