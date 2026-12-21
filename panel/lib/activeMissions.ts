"use client";

import { useQuery } from "@tanstack/react-query";
import { apiGet } from "./api";
import { isFinished } from "./missions";
import type { Mission } from "./types";

/** Araç başına bitmemiş en yeni görev (filo kartları ve araç sayfası). MissionStateChanged ile tazelenir. */
export function useActiveMissions(): Map<string, Mission> {
  const missions = useQuery({
    queryKey: ["missions", "active"],
    queryFn: () => apiGet<Mission[]>("/api/missions?limit=200"),
    refetchInterval: 15_000,
  });
  const byVehicle = new Map<string, Mission>();
  for (const m of missions.data ?? []) {
    if (!m.vehicleId || isFinished(m.state)) continue;
    const prev = byVehicle.get(m.vehicleId);
    if (!prev || m.createdAt > prev.createdAt) byVehicle.set(m.vehicleId, m);
  }
  return byVehicle;
}
