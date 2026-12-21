"""UML sınıf diyagramlarını koda karşı denetler (plan 8.1: "diyagramlar kodla karşılaştırılarak doğrulanır").

Her `.puml` sınıf diyagramı için:

1. Diyagramdaki her tip (class / abstract class / interface / enum) kodda aynı adla bildirilmiş mi;
   soyut / arayüz / enum / record türü kodla uyuşuyor mu.
2. Tipte gösterilen her üye (nitelik, metot, enum değeri) tipin kod gövdesinde geçiyor mu.
3. Her kalıtım (`<|--`) ve gerçekleme (`<|..`, `..|>`) kenarı kodda var mı.
4. (Bilgi) Alan klasörlerinde bildirilmiş olup hiçbir diyagramda görünmeyen tipler.

Denetim adlarla yapılır, tip imzaları karşılaştırılmaz; amaç diyagramın koddan "kaymasını" yakalamak.
Kullanım: python tools/check_diagrams.py [--verbose]. Hata varsa çıkış kodu 1.
"""

from __future__ import annotations

import argparse
import re
import sys
from dataclasses import dataclass, field
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent

# diyagram → (dil, kaynak kökleri)
DIAGRAMS: dict[str, tuple[str, list[str]]] = {
    "docs/diagrams/cd1-domain.puml": (
        "cs",
        ["control-plane/src/Modules", "control-plane/src/FleetControl.SharedKernel"],
    ),
    "docs/diagrams/cd3-mission-state.puml": (
        "cs",
        ["control-plane/src/Modules/Missions", "control-plane/src/FleetControl.SharedKernel"],
    ),
    "docs/diagrams/cd2-agent.puml": ("py", ["agent/fleet_agent"]),
}

# Diyagramda olması beklenen tiplerin klasörleri (4. denetim; yalnız bilgi)
DOMAIN_DIRS = ["control-plane/src/Modules/*/Domain", "control-plane/src/FleetControl.SharedKernel/Domain"]

TYPE_HEADER = re.compile(
    r"^\s*(abstract\s+class|class|interface|enum|protocol)\s+(\w+)\s*(<<([^>]*)>>)?\s*(\{)?\s*$"
)
INHERIT_EDGES = [
    # (desen, ata grubu, çocuk grubu, tür)
    (re.compile(r"^\s*(\w+)\s*<\|--\s*(\w+)\s*$"), 1, 2, "kalıtım"),
    (re.compile(r"^\s*(\w+)\s*--\|>\s*(\w+)\s*$"), 2, 1, "kalıtım"),
    (re.compile(r"^\s*(\w+)\s*<\|\.\.\s*(\w+)\s*$"), 1, 2, "gerçekleme"),
    (re.compile(r"^\s*(\w+)\s*\.\.\|>\s*(\w+)\s*$"), 2, 1, "gerçekleme"),
]


@dataclass
class DiagramType:
    name: str
    kind: str  # class | abstract class | interface | enum
    stereotype: str | None
    members: list[str] = field(default_factory=list)


@dataclass
class CodeType:
    name: str
    file: Path
    kind: str  # class | record | interface | enum | struct
    is_abstract: bool
    header: str
    body: str


# --------------------------------------------------------------------------- diyagram


def parse_puml(path: Path) -> tuple[list[DiagramType], list[tuple[str, str, str]]]:
    types: list[DiagramType] = []
    edges: list[tuple[str, str, str]] = []
    current: DiagramType | None = None
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.split("'", 1)[0] if raw.lstrip().startswith("'") else raw
        if current is not None:
            if line.strip() == "}":
                current = None
                continue
            member = member_name(line, current.kind)
            if member:
                current.members.append(member)
            continue
        m = TYPE_HEADER.match(line)
        if m:
            kind = re.sub(r"\s+", " ", m.group(1))
            t = DiagramType(m.group(2), kind, (m.group(4) or "").strip() or None)
            types.append(t)
            if m.group(5):
                current = t
            continue
        for pattern, parent_group, child_group, edge_kind in INHERIT_EDGES:
            em = pattern.match(line)
            if em:
                edges.append((em.group(parent_group), em.group(child_group), edge_kind))
                break
    return types, edges


def member_name(line: str, kind: str) -> str | None:
    text = line.strip()
    if not text or text in ("--", "..", "==", "__") or text.startswith(('"', "'")):
        return None
    if kind == "enum":
        m = re.match(r"^(\w+)\s*$", text)
        return m.group(1) if m else None
    text = re.sub(r"^[+\-#~]\s*", "", text)
    text = re.sub(r"\{(static|abstract|classifier)\}\s*", "", text)
    if text.startswith("..."):
        return None
    m = re.match(r"^(\w+)\s*(\(|:|=|$)", text)
    return m.group(1) if m else None


# --------------------------------------------------------------------------- C#

CS_DECL = re.compile(
    r"^[ \t]*(?:\[[^\]]*\]\s*)*"
    r"(?P<mods>(?:(?:public|internal|private|protected|sealed|abstract|static|partial|readonly)\s+)*)"
    r"(?P<kind>class|record|interface|enum|struct)\s+(?P<name>\w+)",
    re.M,
)


def strip_cs_comments(text: str) -> str:
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    return re.sub(r"//[^\n]*", "", text)


def cs_span(text: str, start: int) -> tuple[str, str]:
    """Bildirimden başlayarak (başlık, gövde) döndürür.

    Konumsal record'larda gövde parametre listesini de içerir.
    """
    depth_paren = 0
    i = start
    while i < len(text):
        c = text[i]
        if c == "(":
            depth_paren += 1
        elif c == ")":
            depth_paren -= 1
        elif depth_paren == 0 and c in "{;":
            break
        i += 1
    header = text[start:i]
    if i >= len(text) or text[i] == ";":
        return header, header
    depth = 0
    j = i
    while j < len(text):
        if text[j] == "{":
            depth += 1
        elif text[j] == "}":
            depth -= 1
            if depth == 0:
                break
        j += 1
    return header, header + text[i : j + 1]


def index_cs(roots: list[str]) -> dict[str, list[CodeType]]:
    index: dict[str, list[CodeType]] = {}
    for root in roots:
        for file in sorted((ROOT / root).rglob("*.cs")):
            if any(part in ("bin", "obj") for part in file.parts):
                continue
            text = strip_cs_comments(file.read_text(encoding="utf-8"))
            for m in CS_DECL.finditer(text):
                header, body = cs_span(text, m.start("kind"))
                ct = CodeType(
                    name=m.group("name"),
                    file=file,
                    kind=m.group("kind"),
                    is_abstract="abstract" in m.group("mods").split(),
                    header=header,
                    body=body,
                )
                index.setdefault(ct.name, []).append(ct)
    return index


def cs_bases(ct: CodeType) -> list[str]:
    after = ct.header
    # konumsal record: parametre listesinden sonrası
    if ct.kind == "record" and "(" in after:
        depth = 0
        for k, c in enumerate(after):
            if c == "(":
                depth += 1
            elif c == ")":
                depth -= 1
                if depth == 0:
                    after = after[k + 1 :]
                    break
    else:
        after = after.split(ct.name, 1)[1]
        # birincil kurucu (class X(...) : Base)
        if after.lstrip().startswith("("):
            depth = 0
            for k, c in enumerate(after):
                if c == "(":
                    depth += 1
                elif c == ")":
                    depth -= 1
                    if depth == 0:
                        after = after[k + 1 :]
                        break
    if ":" not in after:
        return []
    bases = after.split(":", 1)[1].split(" where ", 1)[0]
    return [re.sub(r"\(.*", "", b).strip().split("<")[0] for b in bases.split(",") if b.strip()]


# --------------------------------------------------------------------------- Python

PY_DECL = re.compile(r"^class\s+(\w+)\s*(\((?P<bases>[^)]*)\))?\s*:", re.M)


def index_py(roots: list[str]) -> dict[str, list[CodeType]]:
    index: dict[str, list[CodeType]] = {}
    for root in roots:
        for file in sorted((ROOT / root).rglob("*.py")):
            text = file.read_text(encoding="utf-8")
            for m in PY_DECL.finditer(text):
                nxt = re.search(r"^(?=[^\s#@)\]}])", text[m.end() :], re.M)
                body = text[m.start() : m.end() + (nxt.start() if nxt else len(text))]
                bases = m.group("bases") or ""
                is_abc = bool(re.search(r"\b(ABC|Protocol)\b", bases)) or "@abstractmethod" in body
                kind = "enum" if re.search(r"\b(Enum|StrEnum|IntEnum)\b", bases) else "class"
                ct = CodeType(m.group(1), file, kind, is_abc, m.group(0), body)
                index.setdefault(ct.name, []).append(ct)
    return index


def py_bases(ct: CodeType) -> list[str]:
    m = re.search(r"\((.*)\)", ct.header)
    if not m:
        return []
    parts = [b.strip() for b in m.group(1).split(",")]
    return [b.split("[")[0].split(".")[-1] for b in parts if b and "=" not in b]


# --------------------------------------------------------------------------- denetim


def kind_problem(dt: DiagramType, ct: CodeType, lang: str) -> str | None:
    stereo = (dt.stereotype or "").lower()
    if dt.kind == "enum":
        return None if ct.kind == "enum" else f"diyagramda enum, kodda {ct.kind}"
    if lang == "cs":
        if dt.kind == "interface" and ct.kind != "interface":
            return f"diyagramda interface, kodda {ct.kind}"
        if dt.kind == "abstract class" and not ct.is_abstract:
            return "diyagramda soyut, kodda değil"
        if dt.kind == "class" and ct.is_abstract and ct.kind != "record":
            return "kodda soyut, diyagramda değil"
        if "record" in stereo and ct.kind != "record":
            return f"diyagramda <<record>>, kodda {ct.kind}"
    else:
        if dt.kind in ("interface", "abstract class") and not ct.is_abstract:
            return "diyagramda soyut/arayüz, kodda ABC değil"
    return None


def pick(candidates: list[CodeType], dt: DiagramType) -> CodeType:
    def score(c: CodeType) -> int:
        return sum(1 for m in dt.members if re.search(rf"\b{re.escape(m)}\b", c.body))

    return max(candidates, key=score)


def check(path: str, lang: str, roots: list[str], verbose: bool) -> tuple[int, set[str]]:
    types, edges = parse_puml(ROOT / path)
    index = index_cs(roots) if lang == "cs" else index_py(roots)
    errors: list[str] = []
    found: dict[str, CodeType] = {}
    members_total = 0
    for dt in types:
        if dt.stereotype and dt.stereotype.startswith("dict"):
            # Sözlük olarak gösterilen modül düzeyi nesne (ör. OPERATORS): ad kaynakta geçmeli
            sources = (f.read_text(encoding="utf-8") for r in roots for f in (ROOT / r).rglob("*.py"))
            if not any(dt.name in text for text in sources):
                errors.append(f"{dt.name}: kodda bulunamadı")
            continue
        candidates = index.get(dt.name)
        if not candidates:
            errors.append(f"{dt.name}: kodda bildirimi yok")
            continue
        ct = pick(candidates, dt)
        found[dt.name] = ct
        problem = kind_problem(dt, ct, lang)
        if problem:
            errors.append(f"{dt.name}: {problem} ({ct.file.relative_to(ROOT)})")
        for member in dt.members:
            members_total += 1
            if not re.search(rf"\b{re.escape(member)}\b", ct.body):
                errors.append(f"{dt.name}.{member}: üye kodda yok ({ct.file.relative_to(ROOT)})")
    for parent, child, edge_kind in edges:
        ct = found.get(child)
        if ct is None:
            continue
        bases = cs_bases(ct) if lang == "cs" else py_bases(ct)
        if parent not in bases:
            errors.append(f"{child} → {parent}: {edge_kind} kodda yok (kodda: {', '.join(bases) or '—'})")
    status = "TAMAM" if not errors else f"{len(errors)} HATA"
    print(f"{path}: {len(types)} tip, {members_total} üye, {len(edges)} kalıtım/gerçekleme kenarı → {status}")
    for e in errors:
        print(f"  ✗ {e}")
    if verbose:
        for name, ct in sorted(found.items()):
            print(f"  ✓ {name} ← {ct.file.relative_to(ROOT)}")
    return len(errors), {t.name for t in types}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--verbose", action="store_true", help="eşleşen dosyaları da yaz")
    args = parser.parse_args()

    total = 0
    shown: set[str] = set()
    for path, (lang, roots) in DIAGRAMS.items():
        n, names = check(path, lang, roots, args.verbose)
        total += n
        shown |= names

    missing = []
    for pattern in DOMAIN_DIRS:
        for d in ROOT.glob(pattern):
            for name, cts in index_cs([str(d.relative_to(ROOT))]).items():
                if name not in shown and not name.endswith("Exception"):
                    missing.extend(f"{name} ({ct.file.relative_to(ROOT)})" for ct in cts)
    if missing:
        print(f"Bilgi: alan klasörlerinde olup diyagramlarda gösterilmeyen {len(missing)} tip:")
        for m in sorted(missing):
            print(f"  · {m}")

    print("SONUÇ:", "diyagramlar kodla tutarlı" if total == 0 else f"{total} tutarsızlık")
    return 0 if total == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
