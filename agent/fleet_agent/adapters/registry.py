"""Adaptör registry'si (Factory deseni).

Araç türü yapılandırmadaki bir metin adından (``ADAPTER=sim``) üretilir. Çekirdek somut
adaptör sınıflarını hiç görmez (import-linter P1); yeni araç türü eklemek bu sözlüğe bir satır
eklemektir (OCP, NFR-2).
"""

from __future__ import annotations

from collections.abc import Callable

from fleet_agent.adapters.replay import ReplayAdapter
from fleet_agent.adapters.sim.adapter import SimAdapter
from fleet_agent.config import AgentSettings
from fleet_agent.ports import TelemetrySource

AdapterFactory = Callable[[AgentSettings], TelemetrySource]

_FACTORIES: dict[str, AdapterFactory] = {
    "sim": SimAdapter.from_settings,
    "replay": ReplayAdapter.from_settings,
}


class UnknownAdapterError(ValueError):
    pass


class AdapterRegistry:
    @staticmethod
    def names() -> list[str]:
        return sorted(_FACTORIES)

    @staticmethod
    def create(name: str, settings: AgentSettings) -> TelemetrySource:
        try:
            factory = _FACTORIES[name]
        except KeyError:
            known = ", ".join(AdapterRegistry.names())
            raise UnknownAdapterError(f"Bilinmeyen adaptör '{name}' (bilinenler: {known})") from None
        return factory(settings)
