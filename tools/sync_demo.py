"""Saha → bulut senkron gösterimi ve NFR-4 ölçümü (ADR-07).

Senaryo:
  1. Ön koşul: saha ve bulut kontrol düzlemleri hazır, sahada senkron açık (``SYNC_CLOUD_URL``).
  2. Bulut kontrol düzlemi durdurulur (``docker stop control-plane-cloud``).
  3. Kesinti boyunca sahada iş sürer: görev oluşturulur/atanır/başlatılır, kural eklenir (alarm olayları),
     araçlar telemetri yollamaya devam eder. Sahanın bütün istekleri başarılı olmalı (saha buluta bağımlı
     değil); sahanın senkron durumu hatayı ve biriken kaydı göstermeli.
  4. T0 anında sahadaki kümeler sayılır: ``received_at``/``recorded_at`` ≤ T0 olan telemetri ve olaylar,
     okuma modeli, kural sürümü.
  5. Bulut yeniden başlatılır; aynı kümeler bulutta birebir aynı olana kadar geçen süre ölçülür (≤ 60 sn).
     Küme eşitliği özetle (satır sayısı + kimliklerin MD5'i) denetlenir: eksik de fazla (çift) kayıt da
     yakalanır.

Çıktı: ``docs/measurements/sync-<tarih>-<kesinti>s.json``. Çıkış kodu 0 = bütün denetimler geçti.

Kullanım (depo kökünde, iki compose projesi de ayakta):
  python tools/sync_demo.py --outage 45     # hızlı gösterim
  python tools/sync_demo.py --outage 300    # NFR-4 senaryosu (5 dk bulut kesintisi)
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import time
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

import psycopg

sys.path.insert(0, str(Path(__file__).resolve().parent))
from fleet_api import REPO_ROOT, Api, env_value

NFR4_TARGET_S = 60.0

# Bir küme = (ad, SQL). SQL T0'ı %(t0)s olarak alır; (satır sayısı, kimlik özetinin MD5'i) döner.
SETS: list[tuple[str, str]] = [
    (
        "telemetry",
        """SELECT count(*),
                  md5(coalesce(string_agg(vehicle_id || ':' || seq, ',' ORDER BY vehicle_id, seq), ''))
           FROM telemetry.samples WHERE received_at <= %(t0)s""",
    ),
    (
        "mission_events",
        """SELECT count(*), md5(coalesce(string_agg(event_id::text, ',' ORDER BY event_id), ''))
           FROM missions.events WHERE recorded_at <= %(t0)s""",
    ),
    (
        "alarm_events",
        """SELECT count(*), md5(coalesce(string_agg(event_id::text, ',' ORDER BY event_id), ''))
           FROM alarms.events WHERE recorded_at <= %(t0)s""",
    ),
    (
        # Okuma modeli: T0'a kadar olayı olan her görev bulutta da okuma modelinde (projeksiyon çalıştı)
        "missions_read_model",
        """SELECT count(*), md5(coalesce(string_agg(mission_id::text, ',' ORDER BY mission_id), ''))
           FROM missions.missions WHERE mission_id IN (SELECT stream_id FROM missions.events
                                                        WHERE recorded_at <= %(t0)s)""",
    ),
    (
        "rules",
        """SELECT config_version,
                  md5(coalesce((SELECT string_agg(rule_id || ':' || threshold, ',' ORDER BY rule_id)
                                FROM alarms.rules), ''))
           FROM alarms.config_state WHERE id = 1""",
    ),
]


def log(msg: str) -> None:
    print(f"[{datetime.now().strftime('%H:%M:%S')}] {msg}", flush=True)


def docker(*args: str) -> None:
    subprocess.run(["docker", *args], check=True, capture_output=True, text=True)


def dsn(port: int) -> str:
    password = env_value("POSTGRES_PASSWORD") or ""
    host = os.environ.get("POSTGRES_HOST", "127.0.0.1")
    return f"host={host} port={port} dbname=fleet user=fleet password={password}"


def is_ready(base: str) -> bool:
    try:
        return bool(Api(base).ready())
    except OSError:
        return False


def wait(what: str, predicate: Any, timeout_s: float, interval_s: float = 0.5) -> float:
    start = time.monotonic()
    while time.monotonic() - start < timeout_s:
        try:
            if predicate():
                return time.monotonic() - start
        except (OSError, psycopg.Error):
            pass
        time.sleep(interval_s)
    raise SystemExit(f"zaman aşımı: {what} ({timeout_s:.0f} sn)")


def snapshot(conn: psycopg.Connection, t0: datetime) -> dict[str, list[Any]]:
    result: dict[str, list[Any]] = {}
    with conn.cursor() as cur:
        for name, sql in SETS:
            cur.execute(sql, {"t0": t0})
            row = cur.fetchone()
            result[name] = [int(row[0]), row[1]] if row else [0, ""]
    return result


ACTIVE = {"assigned", "accepted", "running", "paused"}


def idle_vehicle(api: Api, preferred: str) -> str | None:
    """Çevrimiçi, görev yürütebilen ve aktif görevi olmayan bir araç (tercihen ``preferred``)."""
    _, vehicles = api.request("GET", "/api/vehicles")
    _, missions = api.request("GET", "/api/missions")
    busy = {m.get("vehicleId") for m in missions if m.get("state") in ACTIVE}
    idle = [
        v["vehicleId"]
        for v in vehicles
        if v.get("online") and "mission" in v.get("capabilities", []) and v["vehicleId"] not in busy
    ]
    return preferred if preferred in idle else (idle[0] if idle else None)


def field_activity(api: Api, vehicle_id: str | None, stamp: str) -> tuple[list[dict[str, Any]], str]:
    """Kesinti sırasında sahada yapılan işler. Her adımın HTTP durumu kaydedilir."""
    actions: list[dict[str, Any]] = []

    def step(name: str, method: str, path: str, body: Any = None) -> Any:
        status, resp = api.request(method, path, body)
        actions.append({"step": name, "status": status})
        log(f"  saha: {name} → {status}")
        return resp

    created = step(
        "görev oluştur",
        "POST",
        "/api/missions",
        {"name": f"Senkron gösterimi {stamp}", "waypoints": [{"x": 12, "y": 6, "depth": 1, "speed": 1}]},
    )
    mission_id = created["mission"]["missionId"] if isinstance(created, dict) else None
    if mission_id and vehicle_id:
        step("görevi ata", "POST", f"/api/missions/{mission_id}/assign", {"vehicleId": vehicle_id})
        # Araç görevi MQTT üzerinden kabul eder (saha içi yol; bulut kesintisinden etkilenmez)
        deadline = time.monotonic() + 15
        while time.monotonic() < deadline:
            if api.request("GET", f"/api/missions/{mission_id}")[1]["mission"]["state"] == "accepted":
                break
            time.sleep(0.25)
        step("görevi başlat", "POST", f"/api/missions/{mission_id}/start")
    rule_id = f"sync-demo-{stamp.replace(':', '')}"
    step(
        "kural ekle (alarm üretir)",
        "POST",
        "/api/rules",
        {
            "id": rule_id,
            "metric": "battery_pct",
            "op": "<",
            "threshold": 101,
            "forSeconds": 0,
            "cooldownSeconds": 600,
            "severity": "info",
            "actions": [{"type": "raise_alarm"}],
        },
    )
    return actions, rule_id


def git_commit() -> str:
    try:
        return subprocess.run(
            ["git", "rev-parse", "--short", "HEAD"], cwd=REPO_ROOT, capture_output=True, text=True, check=True
        ).stdout.strip()
    except (subprocess.CalledProcessError, FileNotFoundError):
        return "unknown"


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--outage", type=float, default=45, help="bulut kesintisi (saniye)")
    ap.add_argument("--field-api", default="http://127.0.0.1:8080")
    ap.add_argument("--cloud-api", default="http://127.0.0.1:8081")
    ap.add_argument("--field-port", type=int, default=5432)
    ap.add_argument("--cloud-port", type=int, default=5433)
    ap.add_argument("--cloud-container", default="control-plane-cloud")
    ap.add_argument("--vehicle", default="veh-02", help="kesintide göreve atanacak araç")
    ap.add_argument("--out", type=Path, default=REPO_ROOT / "docs" / "measurements")
    args = ap.parse_args(argv)

    # 1. Ön koşul
    wait("saha hazır", lambda: is_ready(args.field_api), 120)
    wait("bulut hazır", lambda: is_ready(args.cloud_api), 120)
    field = Api(args.field_api).login("operator")
    status = field.request("GET", "/api/sync/status")[1]
    if not status.get("enabled"):
        raise SystemExit("sahada senkron kapalı: .env'de SYNC_CLOUD_URL tanımlayıp control-plane'i başlatın")
    no_error = lambda: field.request("GET", "/api/sync/status")[1]["lastError"] is None  # noqa: E731
    wait("başlangıç senkronu (hata yok)", no_error, 60)
    log(f"Saha {status['instanceId']} → {status['cloudUrl']}, aralık {status['intervalSeconds']:.0f} sn")

    # 2. Bulut kesintisi
    log(f"Bulut durduruluyor ({args.cloud_container}), kesinti {args.outage:.0f} sn")
    docker("stop", args.cloud_container)
    outage_start = time.monotonic()
    time.sleep(2)
    vehicle_id = idle_vehicle(field, args.vehicle)
    log(f"  kesintide görev yürütecek araç: {vehicle_id or 'yok (yalnız taslak görev)'}")
    actions, demo_rule = field_activity(field, vehicle_id, datetime.now().strftime("%H:%M:%S"))

    # 3. Kesinti boyunca saha durumu
    during: dict[str, Any] = {}
    while time.monotonic() - outage_start < args.outage:
        during = field.request("GET", "/api/sync/status")[1]
        time.sleep(2)
    fleet_status, vehicles = field.request("GET", "/api/vehicles")
    actions.append({"step": "filo listesi", "status": fleet_status})
    log(
        f"  saha senkron durumu: hata={during.get('lastError')!r}, "
        f"art arda {during.get('consecutiveFailures')}, bekleyen {during.get('pendingTotal')}"
    )

    # 4. T0: sahadaki kümeler
    with psycopg.connect(dsn(args.field_port), autocommit=True) as fconn:
        with fconn.cursor() as cur:
            cur.execute("SELECT now()")
            row = cur.fetchone()
            assert row is not None
            t0: datetime = row[0]
        field_sets = snapshot(fconn, t0)
    log(f"T0 = {t0.isoformat()} saha: " + ", ".join(f"{k}={v[0]}" for k, v in field_sets.items()))

    # 5. Bulut geri gelir; yakınsama ölçülür
    docker("start", args.cloud_container)
    restart = time.monotonic()
    ready_s = wait("bulut yeniden hazır", lambda: is_ready(args.cloud_api), 120, 0.25)
    log(f"Bulut {ready_s:.1f} sn'de hazır; yakınsama bekleniyor")

    cloud_sets: dict[str, list[Any]] = {}
    converged_s: float | None = None
    with psycopg.connect(dsn(args.cloud_port), autocommit=True) as cconn:
        deadline = restart + 180
        while time.monotonic() < deadline:
            cloud_sets = snapshot(cconn, t0)
            if cloud_sets == field_sets:
                converged_s = time.monotonic() - restart
                break
            time.sleep(0.5)
        with cconn.cursor() as cur:
            cur.execute("SELECT stream, total_accepted, total_duplicates FROM sync.inbound ORDER BY stream")
            inbound = [{"stream": s, "accepted": int(a), "duplicates": int(d)} for s, a, d in cur.fetchall()]

    after = field.request("GET", "/api/sync/status")[1]
    # Gösterim kuralı (her araçta alarm üretir) ölçümden sonra kaldırılır; silme de senkronla buluta gider
    field.request("DELETE", f"/api/rules/{demo_rule}")
    checks = {
        "field_unaffected": all(200 <= a["status"] < 300 for a in actions),
        "field_reported_error_during_outage": bool(during.get("lastError")),
        "field_backlog_during_outage": int(during.get("pendingTotal") or 0) > 0,
        "converged": converged_s is not None,
        "nfr4_within_60s": converged_s is not None and converged_s <= NFR4_TARGET_S,
        "sets_identical_no_loss_no_duplicates": cloud_sets == field_sets,
        "field_error_cleared": after.get("lastError") is None,
    }
    passed = all(checks.values())

    result = {
        "kind": "sync_demo",
        "nfr": "NFR-4",
        "measured_at": datetime.now(UTC).isoformat(),
        "commit": git_commit(),
        "outage_s": args.outage,
        "t0": t0.isoformat(),
        "sync_interval_s": status["intervalSeconds"],
        "cloud_ready_s": round(ready_s, 2),
        "convergence_s": None if converged_s is None else round(converged_s, 2),
        "target_s": NFR4_TARGET_S,
        "field_actions": actions,
        "field_vehicles_online": (
            sum(1 for v in vehicles if v.get("online")) if isinstance(vehicles, list) else None
        ),
        "field_status_during_outage": {
            k: during.get(k) for k in ("lastError", "consecutiveFailures", "pendingTotal", "nextAttemptAt")
        },
        "sets_field": field_sets,
        "sets_cloud": cloud_sets,
        "cloud_inbound": inbound,
        "checks": checks,
        "passed": passed,
    }
    args.out.mkdir(parents=True, exist_ok=True)
    out = args.out / f"sync-{datetime.now().strftime('%Y-%m-%d')}-{args.outage:.0f}s.json"
    out.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    for name, ok in checks.items():
        log(f"  {'GEÇTİ' if ok else 'KALDI'}  {name}")
    conv = "—" if converged_s is None else f"{converged_s:.1f} sn"
    log(f"Yakınsama (bulut başlatıldıktan sonra): {conv} (hedef ≤ {NFR4_TARGET_S:.0f} sn) → {out}")
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
