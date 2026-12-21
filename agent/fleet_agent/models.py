"""Ajanın veri tipleri ve MQTT mesaj şemaları (v1).

Mesaj şemalarının tek kaynağı bu dosyadır: ``python -m fleet_agent.schemas.export`` buradan
``docs/schemas/*.json`` üretir; .NET tarafı kendi mesajlarını bu şemalara karşı doğrular (DRY).
Kablo üzerinde alan adları camelCase'tir; telemetri metrik adları (``battery_pct`` ...) snake_case kalır.
"""

from __future__ import annotations

import uuid
from enum import StrEnum
from typing import Any, Literal, get_args

from pydantic import BaseModel, ConfigDict, Field, model_validator
from pydantic.alias_generators import to_camel

SCHEMA_VERSION: Literal[1] = 1

MetricName = Literal["battery_pct", "depth_m", "heading_deg", "speed_mps", "pos_x", "pos_y", "temp_c"]
METRIC_NAMES: tuple[str, ...] = get_args(MetricName)


def new_id() -> str:
    return str(uuid.uuid4())


class WireModel(BaseModel):
    """Kablo modeli: Python'da snake_case, JSON'da camelCase."""

    model_config = ConfigDict(alias_generator=to_camel, populate_by_name=True)

    def to_json(self) -> str:
        return self.model_dump_json(by_alias=True)


# --- Telemetri ---------------------------------------------------------------------------------


class Metrics(BaseModel):
    battery_pct: float
    depth_m: float
    heading_deg: float
    speed_mps: float
    pos_x: float
    pos_y: float
    temp_c: float

    def value(self, metric: str) -> float:
        if metric not in METRIC_NAMES:
            raise KeyError(metric)
        return float(getattr(self, metric))


class TelemetrySample(BaseModel):
    """Adaptörün ürettiği tek örnek. Sıra numarasını (``seq``) adaptör değil outbox verir."""

    ts: int = Field(description="Örneğin alındığı an, epoch milisaniye")
    m: Metrics


class SampleRecord(TelemetrySample):
    seq: int = Field(ge=1)


class TelemetryMessage(WireModel):
    """``fleet/{vehicleId}/telemetry``: 1..200 örneklik toplu mesaj."""

    v: Literal[1] = SCHEMA_VERSION
    vehicle_id: str
    sent_at: int
    samples: list[SampleRecord] = Field(min_length=1, max_length=200)


# --- Olaylar -----------------------------------------------------------------------------------


class AgentEvent(WireModel):
    """Araçta oluşan bir olgu (görev ilerlemesi, alarm, veri düşürme). ``event_id`` araçta üretilir;
    sunucu aynı olayı ikinci kez eklemez (yinelemeye dayanıklı alıcı)."""

    event_id: str = Field(default_factory=new_id)
    type: str
    occurred_at: int = Field(description="Olayın araçta oluştuğu an, epoch milisaniye")
    data: dict[str, Any] = Field(default_factory=dict)


class EventRecord(AgentEvent):
    seq: int = Field(ge=1)


class EventsMessage(WireModel):
    """``fleet/{vehicleId}/events``."""

    v: Literal[1] = SCHEMA_VERSION
    vehicle_id: str
    events: list[EventRecord] = Field(min_length=1)


# --- Durum -------------------------------------------------------------------------------------


class MissionSummary(WireModel):
    id: str
    state: str
    wp: int = -1


class StateMessage(WireModel):
    """``fleet/{vehicleId}/state`` (retained). Bağlantı koparsa broker LWT ile ``online=false`` yazar."""

    v: Literal[1] = SCHEMA_VERSION
    vehicle_id: str
    online: bool
    reason: str | None = None
    agent_version: str | None = None
    adapter: str | None = None
    capabilities: list[str] = Field(default_factory=list)
    last_seq: int = 0
    pending_outbox: int = 0
    config_version: int = 0
    mission: MissionSummary | None = None


# --- Komutlar ----------------------------------------------------------------------------------


class SafeAction(StrEnum):
    STOP = "stop"
    SURFACE = "surface"


class CommandEnvelope(WireModel):
    """``fleet/{vehicleId}/cmd``: operatör isteğinin ağ üzerinde taşınan hali (Command deseni)."""

    v: Literal[1] = SCHEMA_VERSION
    cmd_id: str
    type: str
    issued_at: int
    expires_at: int
    issued_by: str
    args: dict[str, Any] = Field(default_factory=dict)


class AckStatus(StrEnum):
    ACCEPTED = "accepted"
    REJECTED = "rejected"
    EXECUTED = "executed"
    FAILED = "failed"
    EXPIRED = "expired"
    DUPLICATE = "duplicate"


class CommandAck(WireModel):
    """``fleet/{vehicleId}/cmd-ack``."""

    v: Literal[1] = SCHEMA_VERSION
    cmd_id: str
    vehicle_id: str
    status: AckStatus
    at: int
    detail: str | None = None


# --- Görev -------------------------------------------------------------------------------------


class Waypoint(BaseModel):
    x: float
    y: float
    depth: float = Field(ge=0)
    speed: float = Field(gt=0)


class MissionSpec(WireModel):
    mission_id: str
    waypoints: list[Waypoint] = Field(min_length=1)


# --- Kurallar ve yapılandırma ------------------------------------------------------------------

Operator = Literal["<", ">", "<=", ">=", "=="]


class RuleAction(WireModel):
    type: Literal["raise_alarm", "safe_action"]
    action: SafeAction | None = None

    @model_validator(mode="after")
    def _action_matches_type(self) -> RuleAction:
        if (self.type == "safe_action") != (self.action is not None):
            raise ValueError("action yalnız safe_action eyleminde ve orada zorunlu")
        return self


class Rule(WireModel):
    """Bildirimsel kural: ``metric op threshold``, ``for_seconds`` boyunca doğruysa tetiklenir (ADR-09)."""

    id: str = Field(min_length=1)
    metric: MetricName
    op: Operator
    threshold: float
    for_seconds: int = Field(default=0, ge=0)
    cooldown_seconds: int = Field(default=60, ge=0)
    severity: Literal["info", "warning", "critical"] = "warning"
    actions: list[RuleAction] = Field(default_factory=lambda: [RuleAction(type="raise_alarm")])


class ConfigMessage(WireModel):
    """``fleet/{vehicleId}/config`` (retained): kurallar + örnekleme aralığı + sürüm.

    ``sample_interval_s`` boşsa araç kendi ayarını (``SAMPLE_INTERVAL_S``) korur.
    """

    v: Literal[1] = SCHEMA_VERSION
    config_version: int = Field(ge=0)
    sample_interval_s: float | None = Field(default=None, gt=0)
    rules: list[Rule] = Field(default_factory=list)
