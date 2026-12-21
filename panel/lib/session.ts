"use client";

import { useSyncExternalStore } from "react";

// Oturum: POST /api/auth/login'in döndürdüğü JWT ve kullanıcı bilgisi. Tarayıcının localStorage'ında durur (TD-07:
// XSS'e açık; gerçek kullanımda httpOnly çerez). Rol yalnız arayüzü sadeleştirmek içindir: yetkiyi sunucu denetler.

export type Role = "viewer" | "operator" | "admin";

export type Session = { email: string; role: Role; token: string; expiresAt: string };

const KEY = "fleet.session";
const CHANGED = "fleet-session-changed"; // aynı sekmedeki dinleyiciler için ("storage" yalnız diğer sekmelere gelir)

function parse(raw: string | null): Session | null {
  if (!raw) return null;
  try {
    const s = JSON.parse(raw) as Partial<Session>;
    if (!s.token || !s.email || !s.role || !s.expiresAt) return null;
    if (Date.parse(s.expiresAt) <= Date.now()) return null; // süresi dolmuş jeton gönderilmez
    return s as Session;
  } catch {
    return null;
  }
}

function raw(): string | null {
  return typeof window === "undefined" ? null : window.localStorage.getItem(KEY);
}

export function getSession(): Session | null {
  return parse(raw());
}

export function saveSession(session: Session): void {
  window.localStorage.setItem(KEY, JSON.stringify(session));
  window.dispatchEvent(new Event(CHANGED));
}

export function clearSession(): void {
  window.localStorage.removeItem(KEY);
  window.dispatchEvent(new Event(CHANGED));
}

function subscribe(cb: () => void) {
  window.addEventListener("storage", cb);
  window.addEventListener(CHANGED, cb);
  return () => {
    window.removeEventListener("storage", cb);
    window.removeEventListener(CHANGED, cb);
  };
}

/** Oturumu izleyen kanca. Anlık görüntü ham metindir (kararlı referans); ayrıştırma her çizimde ucuzdur. */
export function useSession(): Session | null {
  return parse(useSyncExternalStore(subscribe, raw, () => null));
}

/** Görev, kural, komut ve alarm onayı düğmeleri yalnız operatör ve yöneticide görünür (plan 6.7). */
export function canChange(role: Role | undefined): boolean {
  return role === "operator" || role === "admin";
}

export const ROLE_LABELS: Record<Role, string> = { viewer: "İzleyici", operator: "Operatör", admin: "Yönetici" };
