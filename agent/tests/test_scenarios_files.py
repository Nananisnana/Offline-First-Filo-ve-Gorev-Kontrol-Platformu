from pathlib import Path

import pytest

from fleet_agent.adapters.sim.scenario import load_scenario
from tests.conftest import SIM_DIR


@pytest.mark.parametrize("path", sorted((SIM_DIR / "scenarios").glob("*.yaml")), ids=lambda p: p.name)
def test_repodaki_senaryolar_gecerlidir(path: Path) -> None:
    scenario = load_scenario(path)
    assert scenario.name == path.stem
