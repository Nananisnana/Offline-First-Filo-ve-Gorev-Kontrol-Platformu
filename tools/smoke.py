#!/usr/bin/env python3
"""Uçtan uca duman testi (plan bölüm 10): yığın compose ile ayaktayken REST üzerinden çalışır.

Adımlar (plan): giriş → 3 araç ≤ 15 sn'de çevrimiçi → görev oluştur, ata, başlat → ≤ 90 sn'de
Completed → ``battery < 99`` kuralı → ≤ 20 sn'de alarm → replay kare sayısı > 0.

Kayıt oynatıcı (``--profile replay``, araç ``rep-01``) çevrimiçiyse ek adım (Faz 5, ADR-08): yetenekleri
yalnız ``telemetry``; görev ataması 409 ile reddedilir; acil komut araçta ``rejected/unsupported`` olur.

Giriş tohum operatörüyle yapılır (parola ``SEED_OPERATOR_PASSWORD``: ortam ya da ``.env``). Alarm adımı
geçici bir ``smoke-…`` kuralı oluşturur, alarmı onaylar ve kuralı siler (araç alarmı ``rule_removed``
ile temizler); sistemde kalıcı iz bırakmaz.

``--security``: NFR-3'ün 8 negatif vakası. Hepsi reddedilmeli ve denetim kaydına (broker vakası için
Mosquitto günlüğüne) yazılmalı:
  1. veh-02 kimliğiyle ``fleet/veh-01/telemetry``'ye yayın (ACL) — ileti abonelere ulaşmaz
  2. yanlış parola (REST girişi 401 + ``auth.login_failed``; MQTT bağlantısı reddedilir)
  3-7. viewer'ın 5 değişiklik ucu → 403 + ``access.denied``
  8. anahtarsız senkron → 401 + ``sync.rejected``

Görev, aracın o anki konumunun çevresinde 4 waypoint'lik küçük bir kare çizer; böylece süre aracın
havuzdaki yerinden bağımsız kalır.

Kullanım:
    python tools/smoke.py                       # varsayılan: 3 araç, ilk boştaki araç
    python tools/smoke.py --vehicle veh-02 --json /tmp/smoke.json
    python tools/smoke.py --security --json e2e-measurements/security.json
"""

from __future__ import annotations

import argparse
import itertools
import json
import math
import os
import subprocess
import sys
import time
import uuid
from collections.abc import Callable
from datetime import datetime
from pathlib import Path
from typing import Any

from fleet_api import Api, env_value

POOL_W, POOL_H = 50.0, 25.0
SIDE_M = 4.0
ONLINE_LIMIT_S = 15.0
ACCEPT_LIMIT_S = 15.0
COMPLETE_LIMIT_S = 90.0
ALARM_LIMIT_S = 20.0
CLEAR_LIMIT_S = 20.0
FINISHED = {"completed", "aborted", "failed"}
MOSQUITTO = "mosquitto"  # compose container_name


def log(msg: str) -> None:
    print(f"[{datetime.now().strftime('%H:%M:%S')}] {msg}", flush=True)


def wait_for[T](
    what: str, probe: Callable[[], T | None], limit_s: float, interval_s: float = 0.5
) -> tuple[T, float]:
    """``probe`` None olmayan bir değer dönene kadar yoklar; (değer, geçen süre) döner."""
    start = time.monotonic()
    last_error: Exception | None = None
    while time.monotonic() - start <= limit_s:
        try:
            value = probe()
            if value is not None:
                return value, time.monotonic() - start
        except Exception as exc:  # geçici HTTP hataları yoklamayı durdurmaz
            last_error = exc
        time.sleep(interval_s)
    raise TimeoutError(f"{what}: {limit_s:.0f} sn içinde gerçekleşmedi ({last_error})")


def square_around(x: float, y: float, depth: float, speed: float) -> list[dict[str, float]]:
    """Konumun çevresinde, havuzun içinde kalan 4 köşeli kare (saat yönünde)."""
    cx = min(max(x, SIDE_M + 1), POOL_W - SIDE_M - 1)
    cy = min(max(y, SIDE_M + 1), POOL_H - SIDE_M - 1)
    h = SIDE_M / 2
    corners = [(cx - h, cy + h), (cx + h, cy + h), (cx + h, cy - h), (cx - h, cy - h)]
    return [{"x": round(px, 1), "y": round(py, 1), "depth": depth, "speed": speed} for px, py in corners]


def path_length(samples: list[dict[str, Any]]) -> float:
    pts = [(s["posX"], s["posY"]) for s in samples if s.get("posX") is not None and s.get("posY") is not None]
    return sum(math.dist(a, b) for a, b in itertools.pairwise(pts))


def alarm_step(api: Api, steps: dict[str, Any]) -> dict[str, bool]:
    """``battery < 99`` kuralı → ≤ 20 sn'de alarm → onay → kural silinince araç alarmı temizler."""
    rule_id = f"smoke-{datetime.now().strftime('%H%M%S')}"
    body = {
        "id": rule_id,
        "metric": "battery_pct",
        "op": "<",
        "threshold": 99,
        "forSeconds": 0,
        "cooldownSeconds": 3600,
        "severity": "info",
        "actions": [{"type": "raise_alarm"}],
    }
    change = api.post("/api/rules", body)
    t0 = time.monotonic()
    version = change["configVersion"]
    log(f"OK kural {rule_id} oluşturuldu (yapılandırma sürümü {version})")

    def applied() -> list[str] | None:
        done = [v["vehicleId"] for v in api.get("/api/vehicles") if v["configVersionApplied"] >= version]
        return done or None

    vehicles, applied_s = wait_for("kural araçta uygulandı", applied, ALARM_LIMIT_S)
    log(f"OK sürüm {version} {len(vehicles)} araçta uygulandı ({applied_s:.1f} sn)")

    def raised() -> dict[str, Any] | None:
        alarms = api.get("/api/alarms?state=open&limit=200")
        return next((a for a in alarms if a["ruleId"] == rule_id), None)

    alarm, _ = wait_for("alarm oluştu", raised, ALARM_LIMIT_S - (time.monotonic() - t0))
    alarm_s = time.monotonic() - t0
    log(
        f"OK alarm {alarm['alarmId']} ({alarm['vehicleId']}, battery {alarm['value']}) "
        f"{alarm_s:.1f} sn ≤ {ALARM_LIMIT_S:.0f}"
    )
    acked = api.post(f"/api/alarms/{alarm['alarmId']}/ack")
    log(f"OK onaylandı: {acked['state']} ({acked['acknowledgedBy']})")

    api.delete(f"/api/rules/{rule_id}")

    def cleared() -> dict[str, Any] | None:
        a: dict[str, Any] = api.get(f"/api/alarms/{alarm['alarmId']}")["alarm"]
        return a if a["state"] == "cleared" else None

    final, clear_s = wait_for("kural silinince alarm temizlendi", cleared, CLEAR_LIMIT_S)
    log(f"OK kural silindi; araç alarmı temizledi ({final['clearReason']}, {clear_s:.1f} sn)")
    steps.update(
        rule_id=rule_id,
        config_applied_s=round(applied_s, 1),
        alarm_s=round(alarm_s, 1),
        alarm_vehicle=alarm["vehicleId"],
        alarm_raised_at=alarm["raisedAt"],
        alarm_received_at=alarm["receivedAt"],
        alarm_clear_reason=final["clearReason"],
    )
    return {
        "alarm_le_20s": alarm_s <= ALARM_LIMIT_S,
        "alarm_acknowledged": acked["state"] == "acknowledged",
        "alarm_cleared_on_rule_delete": final["clearReason"] == "rule_removed",
    }


def replay_step(api: Api, online: list[dict[str, Any]], steps: dict[str, Any]) -> dict[str, bool]:
    """Kayıt oynatıcı yalnız telemetri üretir: görev ataması sunucuda, acil komut araçta reddedilir.

    İkinci araç türü eklenirken çekirdek değişmedi (NFR-2); bu adım değişmeyen çekirdeğin yeni türü doğru
    ele aldığını uçtan uca gösterir. Geçici görev taslak halinde iptal edilir.
    """
    replay = next((v for v in online if v["adapter"] == "replay"), None)
    if replay is None:
        log("ATLANDI kayıt oynatıcı çevrimiçi değil (docker compose --profile replay up -d)")
        return {}
    vid = replay["vehicleId"]
    waypoints = square_around(25, 12.5, depth=1.0, speed=1.0)
    name = f"smoke-replay {datetime.now():%H:%M:%S}"
    draft = api.post("/api/missions", {"name": name, "waypoints": waypoints})
    mission_id = draft["mission"]["missionId"]
    status, body = api.request("POST", f"/api/missions/{mission_id}/assign", {"vehicleId": vid})
    api.post(f"/api/missions/{mission_id}/abort", {"reason": "smoke-replay"})
    title = body.get("title") if isinstance(body, dict) else body
    log(f"OK {vid}: görev ataması {status} ({title})")

    surface = {"type": "vehicle.surface", "args": {}, "ttlSeconds": 30}
    cmd_id = api.post(f"/api/vehicles/{vid}/commands", surface)["cmdId"]

    def acked() -> dict[str, Any] | None:
        rows = api.get(f"/api/vehicles/{vid}/commands?limit=20")
        row: dict[str, Any] | None = next((c for c in rows if c["cmdId"] == cmd_id), None)
        return row if row and row["status"] not in ("pending", "sent") else None

    ack, ack_s = wait_for("kayıt oynatıcı komutu yanıtladı", acked, ACCEPT_LIMIT_S)
    log(f"OK {vid}: vehicle.surface → {ack['status']}/{ack['ackDetail']} ({ack_s:.1f} sn)")
    steps.update(
        replay_vehicle=vid,
        replay_capabilities=replay["capabilities"],
        replay_assign_status=status,
        replay_command=f"{ack['status']}/{ack['ackDetail']}",
    )
    return {
        "replay_only_telemetry": replay["capabilities"] == ["telemetry"],
        "replay_assign_409": status == 409,
        "replay_command_unsupported": (ack["status"], ack["ackDetail"]) == ("rejected", "unsupported"),
    }


def docker(*args: str, check: bool = True, timeout: float = 30) -> subprocess.CompletedProcess[str]:
    return subprocess.run(["docker", *args], capture_output=True, text=True, check=check, timeout=timeout)


def mqtt_secret(user: str) -> str:
    name = f"MQTT_{user.replace('-', '_' if user == 'control-plane' else '').upper()}_PASSWORD"
    value = env_value(name)
    if not value:
        raise SystemExit(f"{name} tanımlı değil (ortam ya da .env)")
    return value


def security_cases(api: Api) -> list[dict[str, Any]]:
    """NFR-3: 8 negatif vaka. Her vaka: reddedildi mi, iz bırakıldı mı (denetim/broker günlüğü)."""
    admin = api.login("admin")
    viewer = api.login("viewer")
    anon = Api(api.base)
    cases: list[dict[str, Any]] = []

    def case(name: str, rejected: bool, audited: bool, detail: str) -> None:
        cases.append({"case": name, "rejected": rejected, "audited": audited, "detail": detail})
        log(f"{'OK' if rejected and audited else 'FAIL'} {name}: {detail}")

    # 1. Araç başka aracın konusuna yazamaz (Mosquitto ACL: pattern write fleet/%u/...)
    marker = f"smoke-acl-{uuid.uuid4().hex[:8]}"
    since = datetime.now().astimezone().isoformat()
    sub = subprocess.Popen(
        ["docker", "exec", MOSQUITTO, "mosquitto_sub", "-h", "localhost", "-u", "control-plane",
         "-P", mqtt_secret("control-plane"), "-t", "fleet/veh-01/telemetry", "-W", "5"],
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True,
    )  # fmt: skip
    time.sleep(1.0)  # abonelik kurulsun
    pub = docker(
        "exec", MOSQUITTO, "mosquitto_pub", "-h", "localhost", "-V", "mqttv5", "-q", "1",
        "-u", "veh-02", "-P", mqtt_secret("veh-02"), "-t", "fleet/veh-01/telemetry", "-m", marker,
        check=False,
    )  # fmt: skip
    received, _ = sub.communicate(timeout=15)
    broker_log = docker("logs", "--since", since, MOSQUITTO, check=False)
    denied_logged = "Denied PUBLISH from veh-02" in (broker_log.stdout + broker_log.stderr)
    pub_out = (pub.stdout + pub.stderr).strip().replace("\n", " ")
    # Mosquitto ACL reddini yalnız debug günlüğüne yazar (TD-17); iz, MQTT v5 PUBACK'teki
    # "Not authorized" (0x87) yanıtıdır. Debug açıksa günlük satırı da kabul edilir.
    genuine = sum(1 for line in received.splitlines() if line.strip())  # veh-01'in kendi telemetrisi
    case(
        "mqtt_wrong_topic",
        marker not in received and genuine > 0,  # abone çalışıyordu ama sahte ileti gelmedi
        denied_logged or "not authorized" in pub_out.lower(),
        f"veh-02 → fleet/veh-01/telemetry: abone sahte iletiyi {'ALDI' if marker in received else 'almadı'} "
        f"(aynı sürede veh-01'in {genuine} gerçek iletisini aldı); "
        f"iz: {'günlükte Denied PUBLISH' if denied_logged else 'PUBACK ' + (pub_out or 'hata kodu yok')}",
    )

    # 2. Yanlış parola: REST girişi (denetim kaydı) ve MQTT bağlantısı (broker günlüğü)
    mark = admin.last_audit_id()
    since = datetime.now().astimezone().isoformat()
    wrong = {"email": "operator@fleet.local", "password": "yanlis-parola"}
    status, _ = anon.request("POST", "/api/auth/login", wrong)
    failed = admin.audit_since(mark, "auth.login_failed", "operator@fleet.local")
    mqtt_bad = docker(
        "exec", MOSQUITTO, "mosquitto_pub", "-h", "localhost", "-u", "veh-01", "-P", "yanlis-parola",
        "-t", "fleet/veh-01/state", "-m", "x", check=False,
    )  # fmt: skip
    broker_log = docker("logs", "--since", since, MOSQUITTO, check=False)
    mqtt_logged = "not authorised" in (broker_log.stdout + broker_log.stderr)
    case(
        "wrong_password",
        status == 401 and mqtt_bad.returncode != 0,
        len(failed) == 1 and mqtt_logged,
        f"REST {status}, denetim auth.login_failed×{len(failed)}; MQTT bağlantısı reddedildi "
        f"(çıkış {mqtt_bad.returncode}), broker günlüğünde {'not authorised' if mqtt_logged else 'iz YOK'}",
    )

    # 3-7. viewer'ın 5 değişiklik ucu
    vehicle = "veh-01"
    waypoint = {"x": 1, "y": 1, "depth": 1, "speed": 1}
    attempts = [
        ("POST", "/api/missions", {"name": "izinsiz", "waypoints": [waypoint]}),
        ("POST", f"/api/missions/{uuid.uuid4()}/start", None),
        ("POST", f"/api/vehicles/{vehicle}/commands", {"type": "vehicle.stop", "ttlSeconds": 30}),
        ("POST", "/api/rules", {"id": "izinsiz", "metric": "battery_pct", "op": "<", "threshold": 50}),
        ("POST", f"/api/alarms/{uuid.uuid4()}/ack", None),
    ]
    for method, path, body in attempts:
        mark = admin.last_audit_id()
        status, _ = viewer.request(method, path, body)
        target = f"{method} {path}"
        audit = admin.audit_since(mark, "access.denied", "viewer@fleet.local")
        denied = [r for r in audit if r["target"] == target]
        case(f"viewer {target}", status == 403, len(denied) == 1, f"{status}, access.denied×{len(denied)}")

    # 8. Anahtarsız senkron
    mark = admin.last_audit_id()
    status, _ = anon.request("POST", "/api/sync/batches", {"stream": "telemetry", "items": []})
    rejected = admin.audit_since(mark, "sync.rejected")
    case("sync_without_key", status == 401, len(rejected) == 1, f"{status}, sync.rejected×{len(rejected)}")
    return cases


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--api", default=os.environ.get("FLEET_API", "http://localhost:8080"))
    ap.add_argument("--vehicles", type=int, default=3, help="çevrimiçi olması beklenen araç sayısı")
    ap.add_argument("--vehicle", default=None, help="görevi yürütecek araç (varsayılan: ilk boştaki)")
    ap.add_argument("--json", type=Path, default=None, help="sonucu bu dosyaya da yaz")
    ap.add_argument("--security", action="store_true", help="NFR-3'ün 8 negatif güvenlik vakası")
    args = ap.parse_args(argv)
    api = Api(args.api)
    steps: dict[str, Any] = {}

    wait_for("kontrol düzlemi hazır", api.ready, 60)

    if args.security:
        cases = security_cases(api)
        result: dict[str, Any] = {"cases": cases, "count": len(cases)}
        result["passed"] = len(cases) == 8 and all(c["rejected"] and c["audited"] for c in cases)
        return finish(result, args.json)

    api = api.login("operator")
    log("OK giriş: operator@fleet.local (JWT)")
    steps["login"] = "operator@fleet.local"

    # 1. Araçlar çevrimiçi

    def enough_online() -> list[dict[str, Any]] | None:
        online = [v for v in api.get("/api/vehicles") if v["online"]]
        return online if len(online) >= args.vehicles else None

    online, online_s = wait_for(f"{args.vehicles} araç çevrimiçi", enough_online, ONLINE_LIMIT_S)
    log(f"OK {len(online)} araç çevrimiçi ({online_s:.1f} sn ≤ {ONLINE_LIMIT_S:.0f})")
    steps["vehicles_online_s"] = round(online_s, 1)

    # 2. Görev: aracın konumunun çevresinde 4 waypoint
    busy = {m["vehicleId"] for m in api.get("/api/missions?limit=200") if m["state"] not in FINISHED}
    candidates = [
        v["vehicleId"] for v in online if "mission" in v["capabilities"] and v["vehicleId"] not in busy
    ]
    vehicle_id = args.vehicle or (candidates[0] if candidates else None)
    if vehicle_id is None:
        raise SystemExit("Görev yürütebilecek boşta araç yok")
    latest = api.get(f"/api/vehicles/{vehicle_id}/telemetry/latest")
    waypoints = square_around(latest["posX"], latest["posY"], depth=1.0, speed=1.0)
    name = f"smoke {datetime.now().strftime('%H:%M:%S')}"
    created = api.post("/api/missions", {"name": name, "waypoints": waypoints})
    mission_id = created["mission"]["missionId"]
    log(f"OK görev oluşturuldu: {mission_id} ({len(waypoints)} waypoint, araç {vehicle_id})")

    def state_is(*wanted: str) -> Callable[[], dict[str, Any] | None]:
        def probe() -> dict[str, Any] | None:
            mission: dict[str, Any] = api.get(f"/api/missions/{mission_id}")["mission"]
            if mission["state"] in FINISHED and mission["state"] not in wanted:
                raise SystemExit(f"Görev beklenmedik biçimde bitti: {mission['state']}")
            return mission if mission["state"] in wanted else None

        return probe

    api.post(f"/api/missions/{mission_id}/assign", {"vehicleId": vehicle_id})
    _, accept_s = wait_for("araç görevi kabul etti", state_is("accepted"), ACCEPT_LIMIT_S)
    log(f"OK atandı ve araç kabul etti ({accept_s:.1f} sn)")
    steps["accept_s"] = round(accept_s, 1)

    api.post(f"/api/missions/{mission_id}/start")
    t_start = time.monotonic()
    wait_for("görev başladı", state_is("running", "completed"), ACCEPT_LIMIT_S)
    log("OK başladı; araç rotayı izliyor…")
    mission, _ = wait_for("görev tamamlandı", state_is("completed"), COMPLETE_LIMIT_S, 1.0)
    complete_s = time.monotonic() - t_start
    log(f"OK Completed ({complete_s:.1f} sn ≤ {COMPLETE_LIMIT_S:.0f})")
    steps["complete_s"] = round(complete_s, 1)

    # 3. Kural → alarm (araçta değerlendirilir, FR-10)
    alarm_checks = alarm_step(api, steps)

    # 4. Kayıt oynatıcı (varsa): ikinci araç türü
    replay_checks = replay_step(api, online, steps)

    # 5. Replay
    replay = api.get(f"/api/missions/{mission_id}/replay")
    reached = sorted(e["data"].get("index", -1) for e in replay["events"] if e["type"] == "WaypointReached")
    frames = len(replay["samples"])
    moved = path_length(replay["samples"])
    log(f"OK replay: {frames} kare, {len(replay['events'])} olay, waypoint {reached}, yol {moved:.1f} m")
    steps.update(
        replay_frames=frames,
        replay_events=len(replay["events"]),
        waypoints_reached=reached,
        path_m=round(moved, 1),
        mission_version=mission["version"],
    )

    checks = {
        "vehicles_online": online_s <= ONLINE_LIMIT_S,
        "completed_le_90s": complete_s <= COMPLETE_LIMIT_S,
        "all_waypoints": reached == list(range(len(waypoints))),
        "replay_frames_gt_0": frames > 0,
        "vehicle_moved": moved >= SIDE_M,  # en az bir kenar boyu yol
        **alarm_checks,
        **replay_checks,
    }
    result = {"mission_id": mission_id, "vehicle": vehicle_id, "steps": steps, "checks": checks}
    result["passed"] = all(checks.values())
    return finish(result, args.json)


def finish(result: dict[str, Any], out: Path | None) -> int:
    print(json.dumps(result, ensure_ascii=False, indent=2))
    if out:
        out.parent.mkdir(parents=True, exist_ok=True)
        out.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return 0 if result["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
