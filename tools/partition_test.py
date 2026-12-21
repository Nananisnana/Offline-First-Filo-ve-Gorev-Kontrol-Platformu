#!/usr/bin/env python3
"""Otomatik bağlantı kesintisi (partition) testi — NFR-1'in ölçümü (plan bölüm 9).

Adımlar:
 1. Ön koşul: kontrol düzlemi hazır, araç çevrimiçi ve kuyruğu boş.
 2. ``docker network disconnect fleet-net <konteyner>``: araç broker'a ulaşamaz, örneklemeye devam eder.
 3. Panelin gördüğü durum (REST) çevrimdışı olana kadar geçen süre ölçülür (LWT, hedef ≤ 10 sn).
 4. ``outage_s`` dolunca ``docker network connect``; araç yeniden bağlanır ve outbox'ı boşaltır.
 5. Kesinti penceresindeki örnekler ``check_integrity`` ile denetlenir: kayıp, boşluk, kopya.
 6. Sonuç ``docs/measurements/partition-<tarih>.json`` dosyasına yazılır.

Komut adımı (ADR-10): araç çevrimdışıyken iki ``agent.ping`` gönderilir. Broker kalıcı oturumda ikisini de
saklar ve bağlantı dönünce teslim eder. Kısa ömürlü olanın (5 sn) süresi dolmuştur: araç onu yürütmeden
``expired`` onaylar (``expired_commands_executed`` = 0 olmalı). Uzun ömürlü olan yürütülür (``executed``).

Kullanım:
    python tools/partition_test.py 300                 # 5 dk, veh-01
    python tools/partition_test.py 30 --out /tmp/m     # CI
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import time
import urllib.request
from datetime import UTC, datetime, timedelta
from pathlib import Path
from typing import Any

import psycopg
from check_integrity import REPO_ROOT, IntegrityReport, check, default_dsn, print_report

NFR_OFFLINE_DETECT_S = 10.0
NFR_DRAIN_S = 30.0
SHORT_TTL_S = 5
OPEN_STATUSES = {"pending", "sent", "accepted"}
AGENT_RAN = {"accepted", "executed", "failed"}  # araç komutu yürütmeye başladıysa görülen durumlar


def log(msg: str) -> None:
    print(f"[{datetime.now().strftime('%H:%M:%S')}] {msg}", flush=True)


def docker(*args: str) -> str:
    return subprocess.run(["docker", *args], check=True, capture_output=True, text=True).stdout


def api_get(api: str, path: str) -> Any:
    with urllib.request.urlopen(f"{api}{path}", timeout=5) as res:
        return json.load(res)


def api_ok(api: str, path: str) -> bool:
    with urllib.request.urlopen(f"{api}{path}", timeout=5) as res:
        return bool(res.status == 200)


def api_post(api: str, path: str, body: dict[str, Any]) -> Any:
    req = urllib.request.Request(
        f"{api}{path}",
        data=json.dumps(body).encode(),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    with urllib.request.urlopen(req, timeout=5) as res:
        return json.load(res)


def send_ping(api: str, vehicle_id: str, ttl_s: int) -> str:
    body = {"type": "agent.ping", "ttlSeconds": ttl_s}
    return str(api_post(api, f"/api/vehicles/{vehicle_id}/commands", body)["cmdId"])


def command(api: str, vehicle_id: str, cmd_id: str) -> dict[str, Any]:
    for c in api_get(api, f"/api/vehicles/{vehicle_id}/commands?limit=200"):
        if c["cmdId"] == cmd_id:
            return dict(c)
    raise LookupError(f"komut bulunamadı: {cmd_id}")


def vehicle(api: str, vehicle_id: str) -> dict[str, Any]:
    result: dict[str, Any] = api_get(api, f"/api/vehicles/{vehicle_id}")
    return result


def wait_until(what: str, predicate: Any, timeout_s: float, interval_s: float = 0.25) -> float:
    """Koşul doğru olana kadar yoklar; geçen süreyi döner. Zaman aşımında hata verir."""
    start = time.monotonic()
    while True:
        try:
            if predicate():
                return time.monotonic() - start
        except Exception as exc:  # geçici HTTP/DB hataları yoklamayı durdurmaz
            last = exc
        else:
            last = None
        if time.monotonic() - start > timeout_s:
            raise TimeoutError(f"{what}: {timeout_s} sn içinde gerçekleşmedi ({last})")
        time.sleep(interval_s)


def sample_interval_s(container: str) -> float:
    env = docker("inspect", "-f", "{{range .Config.Env}}{{println .}}{{end}}", container)
    m = re.search(r"^SAMPLE_INTERVAL_S=([0-9.]+)$", env, re.MULTILINE)
    return float(m.group(1)) if m else 1.0


def agent_log_events(container: str, since: datetime) -> list[dict[str, Any]]:
    """Ajanın JSON günlük satırları (structlog)."""
    out = subprocess.run(
        ["docker", "logs", "--since", since.strftime("%Y-%m-%dT%H:%M:%S.%fZ"), container],
        capture_output=True,
        text=True,
        check=False,
    )
    events: list[dict[str, Any]] = []
    for line in (out.stdout + out.stderr).splitlines():
        try:
            item = json.loads(line)
        except ValueError:
            continue
        if isinstance(item, dict):
            events.append(item)
    return events


def first_event(events: list[dict[str, Any]], name: str) -> dict[str, Any] | None:
    return next((e for e in events if e.get("event") == name), None)


def git_commit() -> str:
    """Ölçüm anındaki commit; çalışma ağacında commit'lenmemiş kod değişikliği varsa ``+dirty`` eklenir."""
    try:
        commit = subprocess.run(
            ["git", "rev-parse", "--short", "HEAD"], cwd=REPO_ROOT, capture_output=True, text=True, check=True
        ).stdout.strip()
        dirty = subprocess.run(
            [
                "git",
                "status",
                "--porcelain",
                "--",
                "agent",
                "control-plane",
                "panel",
                "deploy",
                "docker-compose.yml",
            ],
            cwd=REPO_ROOT,
            capture_output=True,
            text=True,
            check=True,
        ).stdout.strip()
        return f"{commit}+dirty" if dirty else commit
    except (subprocess.CalledProcessError, FileNotFoundError):
        return "unknown"


def drained(conn: psycopg.Connection, vehicle_id: str, t0: datetime, t1: datetime) -> bool:
    """Kesinti penceresinin içi boşluksuz ve yeniden bağlandıktan sonraki örnekler de gelmiş mi?"""
    report = check(conn, vehicle_id, t0, t1)
    with conn.cursor() as cur:
        cur.execute(
            "SELECT count(*) FROM telemetry.samples WHERE vehicle_id = %s AND time > %s",
            (vehicle_id, t1 + timedelta(seconds=2)),
        )
        row = cur.fetchone()
    after = int(row[0]) if row else 0
    return report.stored > 0 and report.seq_gaps == 0 and after > 0


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("outage_s", type=float, help="kesinti süresi (saniye)")
    ap.add_argument("--vehicle", default="veh-01")
    ap.add_argument("--container", default=None, help="varsayılan: agent-sim-NN")
    ap.add_argument("--network", default="fleet-net")
    ap.add_argument("--api", default=os.environ.get("FLEET_API", "http://localhost:8080"))
    ap.add_argument("--dsn", default=None)
    ap.add_argument("--out", type=Path, default=REPO_ROOT / "docs" / "measurements")
    args = ap.parse_args(argv)
    container = args.container or f"agent-sim-{args.vehicle.split('-')[-1]}"
    dsn = args.dsn or default_dsn()

    interval = sample_interval_s(container)
    rate_hz = round(1.0 / interval, 3)
    log(f"Araç {args.vehicle} ({container}), {rate_hz} Hz, kesinti {args.outage_s:.0f} sn")

    # 1. Ön koşul
    wait_until("kontrol düzlemi hazır", lambda: api_ok(args.api, "/health/ready"), 120)
    wait_until("araç çevrimiçi", lambda: vehicle(args.api, args.vehicle)["online"], 120)
    with psycopg.connect(dsn, autocommit=True) as conn:
        wait_until(
            "araçtan yeni örnek geliyor",
            lambda: (
                check(conn, args.vehicle, datetime.now(UTC) - timedelta(seconds=5), datetime.now(UTC)).stored
                > 0
            ),
            60,
        )

        # 2. Kesinti
        t0 = datetime.now(UTC)
        docker("network", "disconnect", args.network, container)
        log("Ağ kesildi")
        try:
            # 3. Panel çevrimdışı görene kadar
            offline_s = wait_until(
                "çevrimdışı tespiti", lambda: not vehicle(args.api, args.vehicle)["online"], 60, 0.2
            )
            log(f"Çevrimdışı görüldü: {offline_s:.1f} sn")
            # Komut adımı: araç çevrimdışıyken bir kısa, bir uzun ömürlü komut
            short_cmd = send_ping(args.api, args.vehicle, SHORT_TTL_S)
            long_cmd = send_ping(args.api, args.vehicle, int(args.outage_s) + 300)
            log(f"Çevrimdışı araca komut: kısa {short_cmd} ({SHORT_TTL_S} sn), uzun {long_cmd}")
            remaining = args.outage_s - (datetime.now(UTC) - t0).total_seconds()
            if remaining > 0:
                log(f"Kesinti sürüyor, {remaining:.0f} sn bekleniyor…")
                time.sleep(remaining)
        finally:
            # 4. Bağlantı geri
            t1 = datetime.now(UTC)
            docker("network", "connect", args.network, container)
            log("Ağ geri geldi")

        reconnect_s = wait_until(
            "yeniden çevrimiçi", lambda: vehicle(args.api, args.vehicle)["online"], 180, 0.2
        )
        log(f"Yeniden çevrimiçi: {reconnect_s:.1f} sn (ajanın üstel bekleme süresi dahil)")
        wait_until("kuyruk boşaldı", lambda: drained(conn, args.vehicle, t0, t1), 180, 0.5)
        wait_until(
            "komutlar sonuçlandı",
            lambda: all(
                command(args.api, args.vehicle, c)["status"] not in OPEN_STATUSES
                for c in (short_cmd, long_cmd)
            ),
            60,
            0.5,
        )
        time.sleep(1.0)

        # 5. Bütünlük
        report: IntegrityReport = check(conn, args.vehicle, t0, t1)
        print_report(report)
        with conn.cursor() as cur:
            # Boşaltma süresi: kesintide üretilip bağlantı dönünce gelen ilk ve son örnek arası
            cur.execute(
                "SELECT min(received_at), max(received_at), count(*) FROM telemetry.samples "
                "WHERE vehicle_id = %s AND time >= %s AND time <= %s AND received_at >= %s",
                (args.vehicle, t0, t1, t1),
            )
            row = cur.fetchone()
    assert row is not None
    _first_rx, last_rx, backlog = row
    # Boşaltma süresi: ajanın yeniden bağlandığı an (kendi günlüğü) → kesintide üretilen son örneğin
    # sunucuya yazıldığı an. Ajan ile veritabanı aynı makinenin saatini kullanır.
    events = agent_log_events(container, t1)
    connected = first_event(events, "mqtt_connected")
    connected_at = datetime.fromisoformat(connected["timestamp"]) if connected else None
    drain_s = (
        round(max(0.0, (last_rx - connected_at).total_seconds()), 2) if last_rx and connected_at else None
    )
    short = command(args.api, args.vehicle, short_cmd)
    long = command(args.api, args.vehicle, long_cmd)
    ran = {e.get("cmd_id") for e in events if e.get("event") in {"command_executed", "command_failed"}}
    agent_saw_expired = any(
        e.get("event") == "command_expired" and e.get("cmd_id") == short_cmd for e in events
    )
    expired_executed = int(short["status"] in AGENT_RAN or short_cmd in ran)
    log(
        f"Kısa ömürlü komut: {short['status']} ({short['ackDetail']}); araç süresinin dolduğunu gördü: "
        f"{agent_saw_expired}. Uzun ömürlü komut: {long['status']} ({long['ackDetail']})"
    )
    drained_evt = first_event(events, "outbox_drained")
    agent_drain_s = float(drained_evt["duration_s"]) if drained_evt else None
    agent_drain_rows = int(drained_evt["rows"]) if drained_evt else None

    actual_outage = (t1 - t0).total_seconds()
    result = {
        "scenario": "partition",
        "date": t0.date().isoformat(),
        "started_at": t0.isoformat(timespec="seconds"),
        "vehicle": args.vehicle,
        "outage_s": round(actual_outage, 1),
        "rate_hz": rate_hz,
        "expected": report.expected,
        "expected_by_rate": round(actual_outage * rate_hz),
        "stored": report.stored,
        "lost": report.lost,
        "seq_gaps": report.seq_gaps,
        "dups": report.dups,
        "declared_dropped": report.declared_dropped,
        "backlog_rows": int(backlog),
        "drain_s": drain_s,
        "agent_drain_log_s": agent_drain_s,
        "agent_drain_log_rows": agent_drain_rows,
        "offline_detected_s": round(offline_s, 1),
        "reconnect_s": round(reconnect_s, 1),
        "expired_commands_executed": expired_executed,
        "commands": {
            "short_ttl_s": SHORT_TTL_S,
            "short_status": short["status"],
            "short_detail": short["ackDetail"],
            "short_agent_saw_expired": agent_saw_expired,
            "long_status": long["status"],
            "long_detail": long["ackDetail"],
        },
        "nfr1": {
            "lost_0": report.lost == 0,
            "gaps_0": report.seq_gaps == 0,
            "dups_0": report.dups == 0,
            "offline_detected_le_10s": offline_s <= NFR_OFFLINE_DETECT_S,
            "drain_le_30s": drain_s is not None and drain_s <= NFR_DRAIN_S,
        },
        "adr10": {
            "short_command_expired": short["status"] == "expired",
            "expired_commands_executed_0": expired_executed == 0,
            "queued_command_executed": long["status"] == "executed",
        },
        "env": {
            "commit": git_commit(),
            "runner": "github-actions" if os.environ.get("GITHUB_ACTIONS") else "local",
        },
    }
    result["passed"] = all(result["nfr1"].values()) and all(result["adr10"].values())  # type: ignore[union-attr]

    args.out.mkdir(parents=True, exist_ok=True)
    name = f"partition-{t0.strftime('%Y-%m-%d')}-{int(actual_outage)}s.json"
    path = args.out / name
    path.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    log(f"Ölçüm yazıldı: {path}")
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
