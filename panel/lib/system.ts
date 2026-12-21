"use client";

import { useQuery } from "@tanstack/react-query";
import { apiGet } from "./api";
import { canChange, useSession } from "./session";

/** `GET /api/system/info`: aynı panel kodu sahada da bulutta da çalışır; fark bu uçtaki moddan gelir. */
export type SystemInfo = { mode: "field" | "cloud"; instanceId: string; version?: string; modules: string[] };

export function useSystemInfo(): SystemInfo | undefined {
  return useQuery({
    queryKey: ["system"],
    queryFn: () => apiGet<SystemInfo>("/api/system/info"),
    staleTime: Infinity,
  }).data;
}

export const useIsCloud = (): boolean => useSystemInfo()?.mode === "cloud";

/**
 * Değişiklik düğmeleri görünsün mü: rol operatör/yönetici VE örnek saha. Bulut salt okunurdur (ADR-07); sunucu
 * değişiklik isteklerini zaten 409 ile reddeder, panel düğmeyi baştan göstermez.
 */
export function useCanChange(): boolean {
  const role = useSession()?.role;
  const cloud = useIsCloud();
  return canChange(role) && !cloud;
}
