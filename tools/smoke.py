#!/usr/bin/env python3
"""Uçtan uca duman testi (plan bölüm 10): yığın compose ile ayaktayken REST üzerinden çalışır.

Adımlar (plan): giriş → 3 araç ≤ 15 sn'de çevrimiçi → görev oluştur, ata, başlat → ≤ 90 sn'de
Completed → ``battery < 99`` kuralı → ≤ 20 sn'de alarm → replay kare sayısı > 0.

Faz 3 durumu: giriş (JWT) ve alarm kuralı Faz 4'te gelir; o adımlar ``SKIP`` olarak raporlanır.
``--security`` (8 negatif vaka) da Faz 4'tedir.

Görev, aracın o anki konumunun çevresinde 4 waypoint'lik küçük bir kare çizer; böylece süre aracın
havuzdaki yerinden bağımsız kalır.

Kullanım:
    python tools/smoke.py                       # varsayılan: 3 araç, ilk boştaki araç
    python tools/smoke.py --vehicle veh-02 --json /tmp/smoke.json
"""

from __future__ import annotations

import argparse
import itertools
import json
import math
import os
import sys
import time
import urllib.error
import urllib.request
from collections.abc import Callable
from datetime import datetime
from pathlib import Path
from typing import Any

POOL_W, POOL_H = 50.0, 25.0
SIDE_M = 4.0
ONLINE_LIMIT_S = 15.0
ACCEPT_LIMIT_S = 15.0
COMPLETE_LIMIT_S = 90.0
FINISHED = {"completed", "aborted", "failed"}


def log(msg: str) -> None:
    print(f"[{datetime.now().strftime('%H:%M:%S')}] {msg}", flush=True)


class Api:
    def __init__(self, base: str) -> None:
        self.base = base.rstrip("/")

    def _call(self, method: str, path: str, body: Any = None) -> Any:
        data = None if body is None else json.dumps(body).encode()
        headers = {"Content-Type": "application/json"} if data is not None else {}
        req = urllib.request.Request(f"{self.base}{path}", data=data, headers=headers, method=method)
        try:
            with urllib.request.urlopen(req, timeout=10) as res:
                raw = res.read()
        except urllib.error.HTTPError as exc:
            detail = exc.read().decode(errors="replace")
            raise RuntimeError(f"{method} {path} → {exc.code}: {detail}") from exc
        return json.loads(raw) if raw else None

    def get(self, path: str) -> Any:
        return self._call("GET", path)

    def ready(self) -> bool | None:
        """Sağlık ucu düz metin döner; yalnız durum kodu önemlidir."""
        with urllib.request.urlopen(f"{self.base}/health/ready", timeout=5) as res:
            return True if res.status == 200 else None

    def post(self, path: str, body: Any = None) -> Any:
        return self._call("POST", path, body)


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


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--api", default=os.environ.get("FLEET_API", "http://localhost:8080"))
    ap.add_argument("--vehicles", type=int, default=3, help="çevrimiçi olması beklenen araç sayısı")
    ap.add_argument("--vehicle", default=None, help="görevi yürütecek araç (varsayılan: ilk boştaki)")
    ap.add_argument("--json", type=Path, default=None, help="sonucu bu dosyaya da yaz")
    ap.add_argument("--security", action="store_true", help="negatif güvenlik vakaları (Faz 4)")
    args = ap.parse_args(argv)
    api = Api(args.api)
    steps: dict[str, Any] = {}

    if args.security:
        log("SKIP --security: kimlik doğrulama ve ACL vakaları Faz 4'te eklenecek")
        return 0

    log("SKIP giriş: JWT girişi Faz 4'te; uçlar şimdilik anonim")
    steps["login"] = "skipped (Faz 4)"

    # 1. Araçlar çevrimiçi
    wait_for("kontrol düzlemi hazır", api.ready, 60)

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

    log("SKIP battery < 99 alarmı: kural motoru ve Alarms modülü Faz 4'te")
    steps["alarm"] = "skipped (Faz 4)"

    # 3. Replay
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
    }
    result = {"mission_id": mission_id, "vehicle": vehicle_id, "steps": steps, "checks": checks}
    result["passed"] = all(checks.values())
    print(json.dumps(result, ensure_ascii=False, indent=2))
    if args.json:
        args.json.parent.mkdir(parents=True, exist_ok=True)
        args.json.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return 0 if result["passed"] else 1


if __name__ == "__main__":
    sys.exit(main())
