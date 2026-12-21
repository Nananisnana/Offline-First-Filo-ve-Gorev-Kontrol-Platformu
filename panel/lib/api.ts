import { getSession } from "./session";

export const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:8080";

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
    /** RFC 7807 problem ayrıntısının ek alanları (ör. 409'da `state`, `operation`). */
    public readonly problem?: Record<string, unknown>,
  ) {
    super(message);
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
  const title = typeof problem?.title === "string" ? problem.title : res.statusText;
  const detail = typeof problem?.detail === "string" ? `: ${problem.detail}` : "";
  throw new ApiError(res.status, `${res.status} ${title}${detail}`, problem);
}

/** Panel yalnız kontrol düzleminin REST uçlarını çağırır; veritabanını görmez (üç katmanlı mimari). */
export async function apiGet<T>(path: string): Promise<T> {
  const res = await fetch(`${API_URL}${path}`, { headers: headers(false), cache: "no-store" });
  if (!res.ok) return fail(res);
  return (await res.json()) as T;
}

/** Değişiklik uçları. Sunucu 409 dönerse (geçersiz durum geçişi) hata mesajı problem başlığını taşır. */
export async function apiPost<T>(path: string, body?: unknown): Promise<T> {
  const res = await fetch(`${API_URL}${path}`, {
    method: "POST",
    headers: headers(body !== undefined),
    body: body === undefined ? undefined : JSON.stringify(body),
    cache: "no-store",
  });
  if (!res.ok) return fail(res);
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}
