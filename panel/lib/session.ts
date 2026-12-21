// Faz 1: sahte oturum (yalnız e-posta ve rol tarayıcıda tutulur). Faz 4'te gerçek JWT girişi gelir.

export type Session = { email: string; role: "viewer" | "operator" | "admin"; token?: string };

const KEY = "fleet.session";

export function getSession(): Session | null {
  if (typeof window === "undefined") return null;
  const raw = window.localStorage.getItem(KEY);
  if (!raw) return null;
  try {
    return JSON.parse(raw) as Session;
  } catch {
    return null;
  }
}

export function saveSession(session: Session): void {
  window.localStorage.setItem(KEY, JSON.stringify(session));
}

export function clearSession(): void {
  window.localStorage.removeItem(KEY);
}
