"""``ConfigSync``: sunucunun retained ``config`` mesajını kural motoruna uygular (FR-09, FR-10).

- Mesaj retained olduğu için araç her bağlandığında son yapılandırmayı alır; çevrimdışıyken
  yapılan değişiklik de bağlantı dönünce gelir.
- Aynı ``configVersion`` ikinci kez uygulanmaz. Farklı sürüm (sunucu veritabanı sıfırlandıysa
  daha küçük olabilir) uygulanır: kaynak gerçek sunucudur.
- Uygulanan yapılandırma outbox ``kv`` tablosuna yazılır; ajan yeniden başlarsa ağ olmadan da
  kurallarla açılır. Kaldırılan kuralların etkin alarmları için ``AlarmCleared`` olayları,
  yapılandırma ve kural durumu tek işlemde yazılır.
"""

from __future__ import annotations

import json
import time
from collections.abc import Awaitable, Callable, Mapping, Sequence
from typing import Protocol

import structlog
from pydantic import ValidationError

from fleet_agent.models import AgentEvent, ConfigMessage
from fleet_agent.rules.engine import RULE_STATE_KEY, RuleEngine

log = structlog.get_logger("config_sync")

CONFIG_KEY = "config"


class ConfigStore(Protocol):
    async def get_kv(self, key: str) -> str | None: ...

    async def add_events(
        self, events: Sequence[AgentEvent], *, kv: Mapping[str, str] | None = None
    ) -> object: ...


class ConfigSync:
    def __init__(
        self,
        engine: RuleEngine,
        store: ConfigStore,
        *,
        on_applied: Callable[[], Awaitable[None]] | None = None,
        on_sample_interval: Callable[[float], None] | None = None,
        clock: Callable[[], float] = time.time,
    ) -> None:
        self.engine = engine
        self.store = store
        self._on_applied = on_applied
        self._on_sample_interval = on_sample_interval
        self._clock = clock
        self.version = 0
        self._loaded = False

    async def restore(self) -> None:
        """Açılışta son uygulanan yapılandırmayı ve kural durumlarını diskten yükler."""
        raw = await self.store.get_kv(CONFIG_KEY)
        if raw is None:
            return
        try:
            message = ConfigMessage.model_validate_json(raw)
        except ValidationError:
            log.warning("config_restore_invalid")
            return
        self.engine.load(message.rules, int(self._clock() * 1000))
        states = await self.store.get_kv(RULE_STATE_KEY)
        if states:
            self.engine.restore(json.loads(states))
        self._apply_interval(message)
        self.version = message.config_version
        self._loaded = True
        log.info("config_restored", config_version=self.version, rules=len(message.rules))

    async def handle(self, payload: bytes | bytearray | str) -> bool:
        """Gelen ``config`` mesajını uygular; uygulandıysa ``True``. Bozuk mesaj kuralları değiştirmez."""
        raw = payload.decode() if isinstance(payload, bytes | bytearray) else payload
        if not raw.strip():
            return False  # retained mesaj silindi
        try:
            message = ConfigMessage.model_validate_json(raw)
        except ValidationError as exc:
            log.warning("config_invalid", error=str(exc)[:300])
            return False
        if self._loaded and message.config_version == self.version:
            return False
        if self._loaded and message.config_version < self.version:
            log.warning("config_version_regressed", applied=self.version, received=message.config_version)

        events = self.engine.load(message.rules, int(self._clock() * 1000))
        snapshot = json.dumps(self.engine.snapshot())
        await self.store.add_events(events, kv={CONFIG_KEY: message.to_json(), RULE_STATE_KEY: snapshot})
        self._apply_interval(message)
        self.version = message.config_version
        self._loaded = True
        log.info(
            "config_applied",
            config_version=self.version,
            rules=[r.id for r in message.rules],
            cleared=len(events),
        )
        if self._on_applied is not None:
            await self._on_applied()
        return True

    def _apply_interval(self, message: ConfigMessage) -> None:
        if message.sample_interval_s is not None and self._on_sample_interval is not None:
            self._on_sample_interval(message.sample_interval_s)
