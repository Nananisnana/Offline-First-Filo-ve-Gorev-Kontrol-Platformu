"""Ajan ayarları (ortam değişkenlerinden, pydantic-settings)."""

from __future__ import annotations

from pathlib import Path

from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict


class AgentSettings(BaseSettings):
    model_config = SettingsConfigDict(case_sensitive=False, extra="ignore")

    vehicle_id: str = Field(min_length=1)
    vehicle_name: str | None = None
    adapter: str = "sim"

    mqtt_host: str = "mosquitto"
    mqtt_port: int = 1883
    mqtt_username: str | None = None  # boşsa vehicle_id (broker ACL'i %u = vehicleId)
    mqtt_password: str = ""

    data_dir: Path = Path("/data")
    scenarios_dir: Path = Path("/app/sim/scenarios")
    recordings_dir: Path = Path("/app/sim/recordings")
    scenario: str = "pool_basic.yaml"
    recording: str | None = None
    sample_interval_s: float = Field(default=1.0, gt=0)
    outbox_telemetry_cap: int = Field(default=100_000, ge=1)
    seed: int | None = None

    @property
    def mqtt_user(self) -> str:
        return self.mqtt_username or self.vehicle_id

    @property
    def outbox_path(self) -> Path:
        return self.data_dir / "outbox.db"
