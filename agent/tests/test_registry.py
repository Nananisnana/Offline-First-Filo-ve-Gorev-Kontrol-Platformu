import pytest

from fleet_agent.adapters.registry import AdapterRegistry, UnknownAdapterError
from fleet_agent.config import AgentSettings


def test_sim_adaptoru_adindan_uretilir(settings: AgentSettings) -> None:
    assert AdapterRegistry.create("sim", settings).name == "sim"


def test_bilinmeyen_adaptor_anlasilir_hata_verir(settings: AgentSettings) -> None:
    with pytest.raises(UnknownAdapterError, match="bilinenler"):
        AdapterRegistry.create("mavlink", settings)
