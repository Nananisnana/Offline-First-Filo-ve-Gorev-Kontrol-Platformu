#!/usr/bin/env python3
"""Bağlantı kesikken araçta alarm (Faz 4 "bitti" ölçütü; FR-10, FR-11, UC-16).

Adımlar:
 1. ``agent-sim-01`` ``low_battery.yaml`` senaryosuyla yeniden oluşturulur: batarya %25'ten başlar,
    10 sn sonra hızlı boşalır (~60 sn'de %20'nin altı).
 2. Araç çevrimiçi olup güncel kural sürümünü uyguladıktan sonra ``docker network disconnect``.
 3. Araç kuralı (tohum ``low-battery`` ile aynı: ``battery_pct < 20``, 10 sn; koşuya özel kimlikle)
    yerel olarak değerlendirir; günlükte ``alarm_raised`` görülür. Bu sırada sunucuda o alarm yoktur.
 4. Bir süre daha kopuk tutulur, sonra ``docker network connect``; outbox boşalır.
 5. Alarm panelde (REST) görünür: ``raisedAt`` araçtaki an (günlükteki ``occurred_at``) ve yeniden
    bağlanmadan önce; ``receivedAt`` yeniden bağlandıktan sonra.
 6. Sonuç ``docs/measurements/offline-alarm-<tarih>.json``; araç varsayılan senaryoya döner, geçici
    kural silinir.

Kullanım (yığın ayaktayken, depo kökünden):
    python tools/offline_alarm_test.py
    python tools/offline_alarm_test.py --hold 20 --out e2e-measurements
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import time
from collections.abc import Callable
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

from fleet_api import REPO_ROOT, Api

VEHICLE = "veh-01"
CONTAINER = "agent-sim-01"
SCENARIO = "low_battery.yaml"
# Tohum kuralı ``low-battery`` ile aynı koşul, ama her koşuda yeni kimlik: kural durumu araçta kalıcıdır
# (``kv``), önceki koşunun bekleme süresi (cooldown) yeni koşuyu bastırmasın. Koşu sonunda silinir.
RULE_ID = f"offline-low-battery-{datetime.now().strftime('%H%M%S')}"
RULE = {
    "id": RULE_ID,
    "metric": "battery_pct",
    "op": "<",
    "threshold": 20,
    "forSeconds": 10,
    "cooldownSeconds": 300,
    "severity": "warning",
    "actions": [{"type": "raise_alarm"}],
}
ALARM_LIMIT_S = 150.0  # %25 → %20 ~60 sn + 10 sn süre koşulu, bol pay
# Yeniden bağlanma ajanın üstel beklemesine bağlı (1→60 sn, TD-12); üstüne boşaltma.
DELIVERY_LIMIT_S = 90.0
CLOCK_TOLERANCE_S = 1.0


def log(msg: str) -> None:
    print(f"[{datetime.now().strftime('%H:%M:%S')}] {msg}", flush=True)


def run(*args: str, env: dict[str, str] | None = None) -> str:
    out = subprocess.run(args, check=True, capture_output=True, text=True, env=env, cwd=REPO_ROOT)
    return out.stdout


def recreate_agent(scenario: str | None) -> None:
    """Compose ile yalnız ``agent-sim-01``'i yeniden oluşturur (outbox volume'ü korunur)."""
    env = dict(os.environ)
    if scenario:
        env["VEH01_SCENARIO"] = scenario
    else:
        env.pop("VEH01_SCENARIO", None)
    run("docker", "compose", "up", "-d", "--no-build", "--force-recreate", "agent-sim-01", env=env)


def agent_logs() -> list[dict[str, Any]]:
    """Konteynerin JSON günlük satırları. Konteyner yeniden oluşturulduğu için yalnız bu koşunun satırları."""
    out = subprocess.run(
        ["docker", "logs", CONTAINER],
        capture_output=True,
        text=True,
        check=False,
    )
    items: list[dict[str, Any]] = []
    for line in (out.stdout + out.stderr).splitlines():
        try:
            item = json.loads(line)
        except ValueError:
            continue
        if isinstance(item, dict):
            items.append(item)
    return items


def wait_until[T](
    what: str, probe: Callable[[], T | None], limit_s: float, interval_s: float = 0.5
) -> tuple[T, float]:
    start = time.monotonic()
    last: Exception | None = None
    while time.monotonic() - start <= limit_s:
        try:
            value = probe()
            if value:
                return value, time.monotonic() - start
        except Exception as exc:  # geçici HTTP hataları yoklamayı durdurmaz
            last = exc
        time.sleep(interval_s)
    raise TimeoutError(f"{what}: {limit_s:.0f} sn içinde gerçekleşmedi ({last})")


def parse_ts(value: str) -> datetime:
    return datetime.fromisoformat(value.replace("Z", "+00:00"))


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--api", default=os.environ.get("FLEET_API", "http://localhost:8080"))
    ap.add_argument("--network", default="fleet-net")
    ap.add_argument("--hold", type=float, default=15.0, help="alarmdan sonra kopuk kalma süresi (sn)")
    ap.add_argument("--out", type=Path, default=REPO_ROOT / "docs" / "measurements")
    args = ap.parse_args(argv)

    api = Api(args.api)
    wait_until("kontrol düzlemi hazır", api.ready, 120)
    api = api.login("operator")
    config_version = int(api.post("/api/rules", RULE)["configVersion"])
    log(f"geçici kural {RULE_ID}: battery_pct < 20, 10 sn (yapılandırma sürümü {config_version})")

    log(f"{CONTAINER} {SCENARIO} senaryosuyla yeniden oluşturuluyor")
    recreate_agent(SCENARIO)
    disconnected = False
    try:
        # Eski konteynerin son durumu REST'te bir süre "çevrimiçi" görünebilir; bu yüzden ölçüt yeni
        # konteynerin kendi günlüğündeki bağlantı satırı + sunucudaki uygulanan sürüm.
        def ready() -> dict[str, Any] | None:
            if not any(e.get("event") == "mqtt_connected" for e in agent_logs()):
                return None
            v: dict[str, Any] = api.get(f"/api/vehicles/{VEHICLE}")
            return v if v["online"] and v["configVersionApplied"] >= config_version else None

        v, ready_s = wait_until("araç bağlandı ve kurallar uygulandı", ready, 60)
        log(f"OK yeni ajan bağlandı, kural sürümü {v['configVersionApplied']} uygulandı ({ready_s:.1f} sn)")

        t_disconnect = datetime.now(UTC)
        run("docker", "network", "disconnect", args.network, CONTAINER)
        disconnected = True
        log("BAĞLANTI KESİLDİ — araç örneklemeye ve kuralları değerlendirmeye devam ediyor")

        def raised_in_log() -> dict[str, Any] | None:
            return next(
                (
                    e
                    for e in agent_logs()
                    if e.get("event") == "alarm_raised" and e.get("ruleId", e.get("rule_id")) == RULE_ID
                ),
                None,
            )

        entry, alarm_wait_s = wait_until("araçta alarm_raised", raised_in_log, ALARM_LIMIT_S, 1.0)
        occurred_at = datetime.fromtimestamp(int(entry["occurred_at"]) / 1000, UTC)
        alarm_id = str(entry.get("alarmId", entry.get("alarm_id")))
        log(f"OK araçta alarm: {alarm_id} @ {occurred_at.isoformat()} (değer {entry.get('value')})")

        before = api.get(f"/api/alarms?vehicleId={VEHICLE}&limit=200")
        visible_while_offline = any(a["alarmId"] == alarm_id for a in before)
        log(f"{'FAIL' if visible_while_offline else 'OK'} kopukken sunucuda alarm yok")

        time.sleep(args.hold)
        t_reconnect = datetime.now(UTC)
        run("docker", "network", "connect", args.network, CONTAINER)
        disconnected = False
        log("BAĞLANTI GERİ GELDİ")

        def delivered() -> dict[str, Any] | None:
            status, body = api.request("GET", f"/api/alarms/{alarm_id}")
            return body["alarm"] if status == 200 else None

        alarm, delivery_s = wait_until("alarm sunucuya ulaştı", delivered, DELIVERY_LIMIT_S)
        raised_at, received_at = parse_ts(alarm["raisedAt"]), parse_ts(alarm["receivedAt"])
        log(
            f"OK panelde: raisedAt {raised_at.isoformat()} · receivedAt {received_at.isoformat()} · fark "
            f"{(received_at - raised_at).total_seconds():.1f} sn, bağlandıktan {delivery_s:.1f} sn sonra"
        )
    finally:
        if disconnected:
            subprocess.run(["docker", "network", "connect", args.network, CONTAINER], check=False)
        log(f"{CONTAINER} varsayılan senaryoya dönüyor; geçici kural siliniyor")
        recreate_agent(None)
        api.request("DELETE", f"/api/rules/{RULE_ID}")

    checks = {
        "alarm_raised_on_vehicle_while_offline": occurred_at > t_disconnect and occurred_at < t_reconnect,
        "not_visible_while_offline": not visible_while_offline,
        "raised_at_is_vehicle_time": abs((raised_at - occurred_at).total_seconds()) <= CLOCK_TOLERANCE_S,
        "raised_before_reconnect": raised_at < t_reconnect,
        "received_after_reconnect": received_at >= t_reconnect,
        "delivered_le_90s": delivery_s <= DELIVERY_LIMIT_S,
    }
    result = {
        "vehicle": VEHICLE,
        "scenario": SCENARIO,
        "rule": RULE_ID,
        "alarm_id": alarm_id,
        "times": {
            "disconnected_at": t_disconnect.isoformat(),
            "vehicle_occurred_at": occurred_at.isoformat(),
            "reconnected_at": t_reconnect.isoformat(),
            "server_raised_at": raised_at.isoformat(),
            "server_received_at": received_at.isoformat(),
        },
        "durations_s": {
            "alarm_after_disconnect": round((occurred_at - t_disconnect).total_seconds(), 1),
            "offline_after_alarm": round((t_reconnect - occurred_at).total_seconds(), 1),
            "raised_to_received": round((received_at - raised_at).total_seconds(), 1),
            "delivery_after_reconnect": round(delivery_s, 1),
            "wait_for_alarm": round(alarm_wait_s, 1),
        },
        "alarm": alarm,
        "checks": checks,
        "passed": all(checks.values()),
    }
    print(json.dumps(result, ensure_ascii=False, indent=2))
    args.out.mkdir(parents=True, exist_ok=True)
    path = args.out / f"offline-alarm-{t_disconnect.strftime('%Y-%m-%d')}.json"
    path.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    log(f"{'GEÇTİ' if result['passed'] else 'KALDI'} → {path}")
    return 0 if result["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
