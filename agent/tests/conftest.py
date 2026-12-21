from pathlib import Path

import pytest

from fleet_agent.config import AgentSettings

REPO_ROOT = Path(__file__).resolve().parents[2]
SIM_DIR = REPO_ROOT / "sim"


@pytest.fixture
def settings(tmp_path: Path) -> AgentSettings:
    """Bütün adaptörlerin kurulabileceği tam bir test yapılandırması."""
    return AgentSettings(
        vehicle_id="veh-01",
        data_dir=tmp_path,
        scenarios_dir=SIM_DIR / "scenarios",
        recordings_dir=SIM_DIR / "recordings",
        scenario="pool_basic.yaml",
        recording="pool_run_01.csv",
        seed=1,
    )


class FakeClock:
    """Elle ilerletilen saat (epoch saniye)."""

    def __init__(self, start: float = 1_766_300_000.0) -> None:
        self.t = start

    def __call__(self) -> float:
        return self.t

    def advance(self, seconds: float) -> None:
        self.t += seconds
