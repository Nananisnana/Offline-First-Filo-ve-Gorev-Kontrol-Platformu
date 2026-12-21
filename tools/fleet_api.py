"""``tools/`` betiklerinin ortak REST istemcisi (yalnız standart kütüphane).

Uçlar Faz 4'ten beri JWT ister (FR-01). Parolalar kod içinde değil: önce ortam değişkeni
(``SEED_OPERATOR_PASSWORD`` …), yoksa depo kökündeki ``.env`` okunur — compose da tohum kullanıcıları
aynı değerlerle oluşturur.
"""

from __future__ import annotations

import json
import os
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path
from typing import Any

REPO_ROOT = Path(__file__).resolve().parent.parent
ROLES = ("admin", "operator", "viewer")


def env_value(name: str) -> str | None:
    """Ortam değişkeni, yoksa depo kökündeki ``.env`` satırı (``AD=değer``)."""
    if value := os.environ.get(name):
        return value
    env_file = REPO_ROOT / ".env"
    if not env_file.exists():
        return None
    for line in env_file.read_text(encoding="utf-8").splitlines():
        key, sep, value = line.partition("=")
        if sep and key.strip() == name:
            return value.strip() or None
    return None


def credentials(role: str) -> tuple[str, str]:
    if role not in ROLES:
        raise ValueError(f"bilinmeyen rol: {role}")
    password = env_value(f"SEED_{role.upper()}_PASSWORD")
    if not password:
        raise SystemExit(f"SEED_{role.upper()}_PASSWORD tanımlı değil (ortam ya da .env)")
    return f"{role}@fleet.local", password


class HttpError(RuntimeError):
    def __init__(self, method: str, path: str, status: int, body: str) -> None:
        super().__init__(f"{method} {path} → {status}: {body}")
        self.status = status
        self.body = body


class Api:
    """İnce REST istemcisi. ``login`` sonrası her isteğe ``Authorization: Bearer`` eklenir."""

    def __init__(self, base: str, token: str | None = None, timeout_s: float = 10) -> None:
        self.base = base.rstrip("/")
        self.token = token
        self.timeout_s = timeout_s

    def request(
        self, method: str, path: str, body: Any = None, headers: dict[str, str] | None = None
    ) -> tuple[int, Any]:
        """İsteği gönderir; durum kodunu ve (varsa) JSON gövdesini döner. HTTP hatası istisna değildir."""
        data = None if body is None else json.dumps(body).encode()
        h = {"Content-Type": "application/json"} if data is not None else {}
        if self.token:
            h["Authorization"] = f"Bearer {self.token}"
        h.update(headers or {})
        req = urllib.request.Request(f"{self.base}{path}", data=data, headers=h, method=method)
        try:
            with urllib.request.urlopen(req, timeout=self.timeout_s) as res:
                status, raw = res.status, res.read()
        except urllib.error.HTTPError as exc:
            status, raw = exc.code, exc.read()
        text = raw.decode(errors="replace")
        try:
            return status, json.loads(text) if text else None
        except ValueError:
            return status, text

    def _call(self, method: str, path: str, body: Any = None) -> Any:
        status, result = self.request(method, path, body)
        if status >= 400:
            raise HttpError(method, path, status, json.dumps(result, ensure_ascii=False))
        return result

    def get(self, path: str) -> Any:
        return self._call("GET", path)

    def post(self, path: str, body: Any = None) -> Any:
        return self._call("POST", path, body)

    def put(self, path: str, body: Any) -> Any:
        return self._call("PUT", path, body)

    def delete(self, path: str) -> Any:
        return self._call("DELETE", path)

    def ready(self) -> bool | None:
        """Sağlık ucu düz metin döner; yalnız durum kodu önemlidir (anonim)."""
        with urllib.request.urlopen(f"{self.base}/health/ready", timeout=5) as res:
            return True if res.status == 200 else None

    def login(self, role: str) -> Api:
        """Rolün tohum kullanıcısıyla giriş yapar; jetonu taşıyan yeni istemci döner."""
        email, password = credentials(role)
        body = {"email": email, "password": password}
        status, body = Api(self.base).request("POST", "/api/auth/login", body)
        if status != 200:
            raise SystemExit(f"{email} girişi başarısız: {status} {body}")
        return Api(self.base, body["token"], self.timeout_s)

    def last_audit_id(self) -> int:
        """Denetim kaydının son kimliği (yönetici jetonu gerekir); sonraki kayıtları ayırmak için."""
        rows = self.get("/api/audit?limit=1")
        return int(rows[0]["id"]) if rows else 0

    def audit_since(self, after_id: int, action: str, actor: str | None = None) -> list[dict[str, Any]]:
        path = f"/api/audit?limit=500&action={action}"
        if actor:
            path += f"&actor={urllib.parse.quote(actor)}"
        return [r for r in self.get(path) if int(r["id"]) > after_id]
