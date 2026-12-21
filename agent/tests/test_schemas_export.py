"""docs/schemas dosyaları pydantic modelleriyle güncel mi (tek kaynak: models.py)."""

from __future__ import annotations

import pytest

from fleet_agent.schemas.export import DEFAULT_TARGET, SCHEMAS, render


@pytest.mark.parametrize("name", sorted(SCHEMAS))
def test_exported_schema_is_up_to_date(name: str) -> None:
    model, mode = SCHEMAS[name]
    path = DEFAULT_TARGET / f"{name}.schema.json"
    assert path.exists(), f"{path} yok: python -m fleet_agent.schemas.export"
    assert path.read_text(encoding="utf-8") == render(model, mode), (
        f"{path.name} modellerle uyumsuz: python -m fleet_agent.schemas.export çalıştırın"
    )


def test_every_mqtt_topic_has_a_schema() -> None:
    assert set(SCHEMAS) == {"telemetry", "events", "state", "cmd", "cmd-ack", "config"}
