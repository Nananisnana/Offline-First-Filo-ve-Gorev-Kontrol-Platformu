"""Senaryo dosyası (``sim/scenarios/*.yaml``): başlangıç durumu, parametreler, hata enjeksiyonu."""

from __future__ import annotations

from pathlib import Path
from typing import Literal

import yaml
from pydantic import BaseModel, Field


class InitialState(BaseModel):
    x: float = 5.0
    y: float = 5.0
    depth: float = 0.0
    heading: float = 90.0
    battery_pct: float = Field(default=100.0, ge=0, le=100)
    temp_c: float = 30.0


class Fault(BaseModel):
    type: Literal["battery_fast_drain"]
    after_s: float = Field(default=0.0, ge=0)
    factor: float = Field(default=10.0, gt=0)


class Scenario(BaseModel):
    name: str
    seed: int | None = None
    initial: InitialState = InitialState()
    vehicles: dict[str, InitialState] = Field(
        default_factory=dict, description="Araç başına başlangıç durumu (aynı senaryoda farklı konumlar)"
    )
    params: dict[str, float | bool] = Field(default_factory=dict)
    faults: list[Fault] = Field(default_factory=list)

    def initial_for(self, vehicle_id: str) -> InitialState:
        return self.vehicles.get(vehicle_id, self.initial)


def load_scenario(path: Path) -> Scenario:
    with path.open(encoding="utf-8") as f:
        data = yaml.safe_load(f) or {}
    return Scenario.model_validate(data)
