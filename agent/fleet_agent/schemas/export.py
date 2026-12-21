"""MQTT mesaj şemalarını JSON Schema olarak dışa aktarır: ``python -m fleet_agent.schemas.export [hedef]``.

Şemaların tek kaynağı ``models.py``'deki pydantic modelleridir (DRY). Çıktı
``docs/schemas/<konu>.schema.json``; .NET sözleşme testi (``MessageSchemaTests``) sunucunun ürettiği ve
okuduğu mesajları bu dosyalara karşı doğrular; ajandaki test dosyaların modellerle güncel olduğunu denetler.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path
from typing import Any, Literal

from pydantic import BaseModel

from fleet_agent.models import (
    CommandAck,
    CommandEnvelope,
    ConfigMessage,
    EventsMessage,
    StateMessage,
    TelemetryMessage,
)

Mode = Literal["validation", "serialization"]

# MQTT konu soneki → (mesaj modeli, şema modu). Ajanın ürettiği mesajlar "serialization" (gönderdiği
# biçim), sunucunun ürettiği mesajlar "validation" (ajanın kabul ettiği biçim) modunda yazılır.
SCHEMAS: dict[str, tuple[type[BaseModel], Mode]] = {
    "telemetry": (TelemetryMessage, "serialization"),
    "events": (EventsMessage, "serialization"),
    "state": (StateMessage, "serialization"),
    "cmd-ack": (CommandAck, "serialization"),
    "cmd": (CommandEnvelope, "validation"),
    "config": (ConfigMessage, "validation"),
}

DEFAULT_TARGET = Path(__file__).resolve().parents[3] / "docs" / "schemas"


def _portable(node: Any, defs: dict[str, Any]) -> Any:
    """Şemayı eski taslakları okuyan doğrulayıcılar için sadeleştirir (anlamı değişmez).

    - ``{"$ref": "#/$defs/X"}`` tanımın kendisiyle değiştirilir (mesaj modelleri özyinelemeli değil),
      böylece her dosya kendi içinde yeterli olur.
    - ``const`` yanına eşdeğeri ``enum: [değer]`` eklenir (draft-4 doğrulayıcılar ``const``'u yok sayar).
    """
    if isinstance(node, list):
        return [_portable(item, defs) for item in node]
    if not isinstance(node, dict):
        return node
    ref = node.get("$ref")
    if isinstance(ref, str) and ref.startswith("#/$defs/"):
        siblings = {k: v for k, v in node.items() if k != "$ref"}
        return _portable({**defs[ref.removeprefix("#/$defs/")], **siblings}, defs)
    result = {k: _portable(v, defs) for k, v in node.items()}
    if "const" in result and "enum" not in result:
        result["enum"] = [result["const"]]
    return result


def render(model: type[BaseModel], mode: Mode) -> str:
    schema = model.model_json_schema(by_alias=True, mode=mode)
    defs = schema.pop("$defs", {})
    schema = {"$schema": "https://json-schema.org/draft/2020-12/schema", **_portable(schema, defs)}
    return json.dumps(schema, indent=2, ensure_ascii=False, sort_keys=True) + "\n"


def export(target: Path = DEFAULT_TARGET) -> list[Path]:
    target.mkdir(parents=True, exist_ok=True)
    written = []
    for name, (model, mode) in SCHEMAS.items():
        path = target / f"{name}.schema.json"
        path.write_text(render(model, mode), encoding="utf-8")
        written.append(path)
    return written


def main() -> None:
    target = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_TARGET
    for path in export(target):
        print(path)


if __name__ == "__main__":
    main()
