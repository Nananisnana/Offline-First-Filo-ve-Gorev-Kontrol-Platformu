"""Mermaid sıra diyagramlarını rapor için PlantUML'e çevirir.

Kaynak her zaman docs/diagrams/seq-*.md içindeki Mermaid bloğudur (GitHub'da öyle görünür).
Mermaid sıra diyagramları uzun mesajları sarmadığı için çok katılımcılı diyagramlar basılı sayfada
okunamayacak kadar geniş çıkıyor; PlantUML `maxMessageSize` ile mesajları sarar ve dar kalır.

Kullanım (repo kökünden):
    python3 docs/report/mermaid_seq.py            # docs/report/img/seq-*.puml üretir
    java -jar plantuml.jar -tpng docs/report/img/seq-*.puml
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
SOURCES = ["seq-kesinti", "seq-komut", "seq-senkron"]

HEADER = """skinparam shadowing false
skinparam defaultFontName "DejaVu Sans"
skinparam defaultFontSize 12
skinparam maxMessageSize 150
skinparam dpi 200
skinparam ParticipantPadding 6
skinparam BoxPadding 6
skinparam responseMessageBelowArrow true
skinparam sequence {
  ArrowColor #334155
  LifeLineBorderColor #94A3B8
  ParticipantBorderColor #334155
  ParticipantBackgroundColor #F1F5F9
  ActorBorderColor #334155
  ActorBackgroundColor #F1F5F9
  GroupBorderColor #64748B
  GroupBackgroundColor #E2E8F0
}
skinparam note {
  BackgroundColor #FEF9C3
  BorderColor #A16207
}
hide footbox
"""

ARROWS = [
    ("-->>", "-->"),
    ("->>", "->"),
    ("--x", "-->x"),
    ("-x", "->x"),
    ("--)", "-->>"),
    ("-)", "->>"),
]


def label(text: str) -> str:
    return text.replace("<br/>", "\\n").replace("<br>", "\\n").strip()


def convert_line(line: str, opened: list[str]) -> str | None:
    s = line.strip()
    if not s or s == "sequenceDiagram":
        return None
    if s == "autonumber":
        return "autonumber"
    m = re.match(r"^(participant|actor)\s+(\w+)(?:\s+as\s+(.+))?$", s)
    if m:
        kind, alias, text = m.groups()
        return f'{kind} "{label(text or alias)}" as {alias}'
    m = re.match(r"^Note\s+(over|left of|right of)\s+([\w, ]+?)\s*:\s*(.*)$", s, flags=re.I)
    if m:
        pos, who, text = m.groups()
        who = ", ".join(w.strip() for w in who.split(","))
        return f"note {pos.lower()} {who} : {label(text)}"
    m = re.match(r"^(alt|loop|opt|par|critical|break)\b\s*(.*)$", s)
    if m:
        opened.append(m.group(1))
        return f"{m.group(1)} {label(m.group(2))}".rstrip()
    m = re.match(r"^rect\b", s)
    if m:
        opened.append("rect")
        return "group #FEF2F2 Kesinti"
    m = re.match(r"^(else|and)\b\s*(.*)$", s)
    if m:
        return f"else {label(m.group(2))}".rstrip()
    if s == "end":
        opened.pop()
        return "end"
    m = re.match(r"^(activate|deactivate)\s+(\w+)$", s)
    if m:
        return s
    m = re.match(r"^(\w+)\s*([-x>)]+)\s*(\w+)\s*:\s*(.*)$", s)
    if m:
        a, arrow, b, text = m.groups()
        for mm, pu in ARROWS:
            if arrow == mm:
                return f"{a} {pu} {b} : {label(text)}"
        raise ValueError(f"bilinmeyen ok: {arrow!r} ({s})")
    raise ValueError(f"çevrilemeyen satır: {s}")


def convert(name: str) -> str:
    md = (ROOT / "docs" / "diagrams" / f"{name}.md").read_text(encoding="utf-8")
    block = re.search(r"```mermaid\n(.*?)```", md, flags=re.S)
    if not block:
        raise SystemExit(f"{name}: mermaid bloğu yok")
    out = [
        f"@startuml {name}",
        f"' Otomatik üretildi: docs/report/mermaid_seq.py ← docs/diagrams/{name}.md",
        HEADER,
    ]
    opened: list[str] = []
    for line in block.group(1).splitlines():
        conv = convert_line(line, opened)
        if conv is not None:
            out.append(conv)
    if opened:
        raise SystemExit(f"{name}: kapanmamış blok {opened}")
    out.append("@enduml")
    return "\n".join(out) + "\n"


def main() -> int:
    for name in SOURCES:
        target = HERE / "img" / f"{name}.puml"
        target.write_text(convert(name), encoding="utf-8")
        print(f"→ {target.relative_to(ROOT)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
