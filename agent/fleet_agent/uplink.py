"""MQTT bağlantısı (istemci-sunucu: araç yalnız dışarı bağlanır, hiçbir port dinlemez; ADR-06).

- MQTT 5, ``clean_start=False`` + oturum süresi: araç çevrimdışıyken verilen komutlar
  broker'daki kalıcı oturumda bekler.
- LWT: bağlantı beklenmedik koparsa broker ``fleet/{id}/state``'e ``online=false`` yazar (retained).
- Bağlantı hatasında üstel bekleme ile yeniden bağlanır.
"""

from __future__ import annotations

import asyncio
from collections.abc import Callable

import aiomqtt
import structlog
from paho.mqtt.packettypes import PacketTypes
from paho.mqtt.properties import Properties

from fleet_agent.backoff import Backoff
from fleet_agent.config import AgentSettings
from fleet_agent.models import StateMessage

log = structlog.get_logger("uplink")

SESSION_EXPIRY_S = 7 * 24 * 3600
KEEPALIVE_S = 5
PUBLISH_TIMEOUT_S = 10.0


class NotConnectedError(RuntimeError):
    pass


def topic(vehicle_id: str, suffix: str) -> str:
    return f"fleet/{vehicle_id}/{suffix}"


class Uplink:
    def __init__(
        self,
        settings: AgentSettings,
        state_provider: Callable[[], StateMessage],
        backoff: Backoff | None = None,
    ) -> None:
        self.settings = settings
        self.vehicle_id = settings.vehicle_id
        self._state_provider = state_provider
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
                    await self.publish_state()
                    self.connected.set()
                    log.info("mqtt_connected", host=self.settings.mqtt_host)
                    # Bağlantı kopana kadar gelen mesajları dinle (komut/config aboneliği sonraki fazlarda).
                    async for _message in client.messages:
                        pass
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
