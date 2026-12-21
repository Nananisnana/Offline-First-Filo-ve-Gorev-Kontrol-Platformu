import { clearSession, getSession, type Session } from "./session";

export const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:8080";

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
    /** RFC 7807 problem ayrıntısının ek alanları (ör. 409'da `state`, 400'de `errors`). */
    public readonly problem?: Record<string, unknown>,
  ) {
    super(message);
  }

  /** 400 doğrulama hatasının alan → mesajlar sözlüğü (FluentValidation). */
  get fieldErrors(): Record<string, string[]> {
    const errors = this.problem?.errors;
    return errors && typeof errors === "object" ? (errors as Record<string, string[]>) : {};
  }
}

function headers(json: boolean): HeadersInit {
  const token = getSession()?.token;
  return {
    ...(token ? { Authorization: `Bearer ${token}` } : {}),
    ...(json ? { "Content-Type": "application/json" } : {}),
  };
}

async function fail(res: Response): Promise<never> {
  let problem: Record<string, unknown> | undefined;
  try {
    problem = (await res.json()) as Record<string, unknown>;
  } catch {
    problem = undefined;
  }
  // Jeton yok, süresi dolmuş ya da geçersiz: oturumu kapat. RequireSession oturumu izler ve /login'e yönlendirir.
  if (res.status === 401 && getSession()) clearSession();
  const title = typeof problem?.title === "string" ? problem.title : res.statusText;
  const detail = typeof problem?.detail === "string" ? `: ${problem.detail}` : "";
  throw new ApiError(res.status, `${res.status} ${title}${detail}`, problem);
}

async function send<T>(method: string, path: string, body?: unknown): Promise<T> {
  const res = await fetch(`${API_URL}${path}`, {
    method,
    headers: headers(body !== undefined),
    body: body === undefined ? undefined : JSON.stringify(body),
    cache: "no-store",
  });
  if (!res.ok) return fail(res);
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

/** Panel yalnız kontrol düzleminin REST uçlarını çağırır; veritabanını görmez (üç katmanlı mimari). */
export const apiGet = <T>(path: string) => send<T>("GET", path);

/** Değişiklik uçları. 409 (geçersiz durum geçişi) ve 403 (rol yetmez) hata mesajı problem başlığını taşır. */
export const apiPost = <T>(path: string, body?: unknown) => send<T>("POST", path, body);
export const apiPut = <T>(path: string, body: unknown) => send<T>("PUT", path, body);
export const apiDelete = <T>(path: string) => send<T>("DELETE", path);

type LoginResponse = { token: string; email: string; role: Session["role"]; expiresAt: string };

/** E-posta + parola → JWT (FR-01). Yanlış bilgi 401 döner; hangi alanın yanlış olduğu söylenmez. */
export async function login(email: string, password: string): Promise<Session> {
  const res = await fetch(`${API_URL}/api/auth/login`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ email, password }),
    cache: "no-store",
  });
  if (!res.ok) return fail(res);
  const r = (await res.json()) as LoginResponse;
  return { email: r.email, role: r.role, token: r.token, expiresAt: r.expiresAt };
}
