#!/usr/bin/env python3
"""Telemetri bütünlük denetimi: gönderilen = saklanan mı? (plan bölüm 9, NFR-1)

Bir aracın bir zaman penceresindeki örneklerini (örneğin araçtaki zaman damgasına göre) inceler:

- sıra boşlukları: ``seq - lag(seq) > 1`` (beklenen: 0 satır)
- açıklanmış düşürmeler: aracın ``DataDropped`` olayıyla bildirdiği aralıklar (outbox tavanı)
- kayıp: boşluk olup düşürmeyle açıklanmayan örnek sayısı
- kopya: ``count(*) - count(DISTINCT seq)`` (birincil anahtar yüzünden her zaman 0; yinelemeli
  teslimler ``ON CONFLICT DO NOTHING`` ile atlanır)
- araç tarafı: son ``state`` mesajındaki ``lastSeq`` ve ``pendingOutbox`` ile saklanan ``max(seq)``

Kullanım:
    python tools/check_integrity.py --vehicle veh-01 --since 5m
    python tools/check_integrity.py --vehicle veh-01 \
        --from 2026-12-21T10:00:00Z --to 2026-12-21T10:05:00Z --json

Çıkış kodu: kayıp ve açıklanmamış boşluk yoksa 0, varsa 1.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import sys
from dataclasses import asdict, dataclass, field
from datetime import UTC, datetime, timedelta
from pathlib import Path

import psycopg

REPO_ROOT = Path(__file__).resolve().parents[1]

_GAPS_SQL = """
WITH s AS (
  SELECT seq, lag(seq) OVER (ORDER BY seq) AS prev
  FROM telemetry.samples
  WHERE vehicle_id = %(v)s AND time >= %(from)s AND time <= %(to)s
)
SELECT prev + 1 AS gap_start, seq - 1 AS gap_end FROM s WHERE seq - prev > 1 ORDER BY gap_start
"""

_STATS_SQL = """
SELECT count(*), count(DISTINCT seq), min(seq), max(seq), min(received_at), max(received_at)
FROM telemetry.samples
WHERE vehicle_id = %(v)s AND time >= %(from)s AND time <= %(to)s
"""

_DROPS_SQL = """
SELECT from_seq, to_seq FROM telemetry.dropped_ranges
WHERE vehicle_id = %(v)s AND to_seq >= %(lo)s AND from_seq <= %(hi)s
"""

_AGENT_SQL = """
SELECT v.status, v.last_seq, v.pending_outbox, v.last_seen_at,
       (SELECT max(seq) FROM telemetry.samples s WHERE s.vehicle_id = v.vehicle_id),
       (SELECT count(*) FROM telemetry.samples s WHERE s.vehicle_id = v.vehicle_id),
       (SELECT coalesce(sum(count), 0) FROM telemetry.dropped_ranges d WHERE d.vehicle_id = v.vehicle_id)
FROM fleet.vehicles v WHERE v.vehicle_id = %(v)s
"""


@dataclass
class IntegrityReport:
    vehicle: str
    window_from: str
    window_to: str
    stored: int = 0
    min_seq: int | None = None
    max_seq: int | None = None
    expected: int = 0
    seq_gaps: int = 0
    gap_ranges: list[tuple[int, int]] = field(default_factory=list)
    declared_dropped: int = 0
    lost: int = 0
    dups: int = 0
    first_received_at: str | None = None
    last_received_at: str | None = None
    agent_status: str | None = None
    agent_last_seq: int | None = None
    agent_pending_outbox: int | None = None
    stored_max_seq_all_time: int | None = None
    stored_all_time: int | None = None
    missing_all_time: int | None = None
    """seq 1'den bu yana saklanmayan ve DataDropped ile açıklanmayan örnek sayısı (bilgi amaçlı)."""

    @property
    def ok(self) -> bool:
        """Açıklanmamış boşluk (kayıp) ve kopya yok."""
        return self.lost == 0 and self.dups == 0

    def to_dict(self) -> dict[str, object]:
        d = asdict(self)
        d["ok"] = self.ok
        return d


def load_env(path: Path = REPO_ROOT / ".env") -> dict[str, str]:
    """``.env`` dosyasını basitçe okur (yalnız ``ANAHTAR=değer`` satırları)."""
    env: dict[str, str] = {}
    if path.exists():
        for line in path.read_text(encoding="utf-8").splitlines():
            m = re.match(r"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)\s*$", line)
            if m and not line.lstrip().startswith("#"):
                env[m.group(1)] = m.group(2).strip().strip('"').strip("'")
    return env


def default_dsn() -> str:
    if dsn := os.environ.get("FLEET_PG_DSN"):
        return dsn
    password = os.environ.get("POSTGRES_PASSWORD") or load_env().get("POSTGRES_PASSWORD", "")
    host = os.environ.get("POSTGRES_HOST", "localhost")
    return f"host={host} port=5432 dbname=fleet user=fleet password={password}"


def parse_since(text: str) -> timedelta:
    m = re.fullmatch(r"(\d+)\s*([smh])", text.strip())
    if not m:
        raise argparse.ArgumentTypeError("--since örnekleri: 90s, 5m, 1h")
    n, unit = int(m.group(1)), m.group(2)
    return timedelta(seconds=n * {"s": 1, "m": 60, "h": 3600}[unit])


def _overlap(a: tuple[int, int], b: tuple[int, int]) -> int:
    lo, hi = max(a[0], b[0]), min(a[1], b[1])
    return max(0, hi - lo + 1)


def check(conn: psycopg.Connection, vehicle: str, start: datetime, end: datetime) -> IntegrityReport:
    params = {"v": vehicle, "from": start, "to": end}
    report = IntegrityReport(vehicle=vehicle, window_from=start.isoformat(), window_to=end.isoformat())
    with conn.cursor() as cur:
        cur.execute(_STATS_SQL, params)
        row = cur.fetchone()
        assert row is not None
        stored, distinct, min_seq, max_seq, first_rx, last_rx = row
        report.stored = int(stored)
        report.dups = int(stored) - int(distinct)
        report.min_seq, report.max_seq = min_seq, max_seq
        report.first_received_at = first_rx.isoformat() if first_rx else None
        report.last_received_at = last_rx.isoformat() if last_rx else None
        if min_seq is not None and max_seq is not None:
            report.expected = int(max_seq) - int(min_seq) + 1

            cur.execute(_GAPS_SQL, params)
            report.gap_ranges = [(int(a), int(b)) for a, b in cur.fetchall()]
            report.seq_gaps = sum(b - a + 1 for a, b in report.gap_ranges)

            cur.execute(_DROPS_SQL, {"v": vehicle, "lo": min_seq, "hi": max_seq})
            drops = [(int(a), int(b)) for a, b in cur.fetchall()]
            report.declared_dropped = sum(_overlap(g, d) for g in report.gap_ranges for d in drops)
            report.lost = report.seq_gaps - report.declared_dropped

        cur.execute(_AGENT_SQL, {"v": vehicle})
        agent = cur.fetchone()
        if agent:
            status, last_seq, pending, _, max_all, count_all, dropped_all = agent
            report.agent_status, report.agent_last_seq = status, last_seq
            report.agent_pending_outbox = pending
            report.stored_max_seq_all_time, report.stored_all_time = max_all, int(count_all)
            if max_all is not None:
                report.missing_all_time = int(max_all) - int(count_all) - int(dropped_all)
    return report


def print_report(r: IntegrityReport) -> None:
    print(f"Araç {r.vehicle} | pencere {r.window_from} .. {r.window_to}")
    print(f"  saklanan  : {r.stored}   (seq {r.min_seq}..{r.max_seq}, beklenen {r.expected})")
    print(f"  boşluk    : {r.seq_gaps} örnek {r.gap_ranges[:5]}{' …' if len(r.gap_ranges) > 5 else ''}")
    print(f"  düşürülen : {r.declared_dropped} (aracın DataDropped ile bildirdiği)")
    print(f"  kayıp     : {r.lost}")
    print(f"  kopya     : {r.dups}")
    print(
        f"  araç      : {r.agent_status}, state.lastSeq={r.agent_last_seq}, "
        f"pendingOutbox={r.agent_pending_outbox}, saklanan max(seq)={r.stored_max_seq_all_time}"
    )
    print(f"  baştan beri: {r.stored_all_time} saklandı, açıklanmayan eksik {r.missing_all_time}")
    print("  SONUÇ     : " + ("TAMAM — gönderilen = saklanan" if r.ok else "SORUN VAR"))


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--vehicle", required=True)
    ap.add_argument("--since", type=parse_since, help="şimdiden geriye pencere (ör. 5m)")
    ap.add_argument("--from", dest="start", type=datetime.fromisoformat)
    ap.add_argument("--to", dest="end", type=datetime.fromisoformat)
    ap.add_argument("--dsn", default=None, help="PostgreSQL bağlantısı (varsayılan: .env'den localhost)")
    ap.add_argument("--json", action="store_true", help="JSON çıktı")
    args = ap.parse_args(argv)

    end = args.end or datetime.now(UTC)
    start = args.start or end - (args.since or timedelta(minutes=5))
    with psycopg.connect(args.dsn or default_dsn()) as conn:
        report = check(conn, args.vehicle, start, end)
    if args.json:
        print(json.dumps(report.to_dict(), ensure_ascii=False, indent=2))
    else:
        print_report(report)
    return 0 if report.ok else 1


if __name__ == "__main__":
    sys.exit(main())
