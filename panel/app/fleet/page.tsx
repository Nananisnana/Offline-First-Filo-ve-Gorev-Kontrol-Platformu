"use client";

import { useQueries, useQuery } from "@tanstack/react-query";
import PoolMap from "@/components/PoolMap";
import RequireSession from "@/components/RequireSession";
import VehicleCard from "@/components/VehicleCard";
import { useActiveMissions } from "@/lib/activeMissions";
import { apiGet } from "@/lib/api";
import { useVehicleSubscription } from "@/lib/fleetHub";
import { useLiveStore } from "@/lib/liveStore";
import type { TelemetryPoint, Vehicle } from "@/lib/types";

const newest = (a?: TelemetryPoint, b?: TelemetryPoint) => (!a ? b : !b ? a : a.seq >= b.seq ? a : b);

// Canlı veri SignalR'dan gelir (VehicleTick, VehiclePresenceChanged). REST yalnız ilk yükleme ve
// seyrek tazeleme içindir (bekleyen outbox ve son görülme alanları state mesajıyla 10 sn'de bir değişir).
function FleetView() {
  const vehicles = useQuery({
    queryKey: ["vehicles"],
    queryFn: () => apiGet<Vehicle[]>("/api/vehicles"),
    refetchInterval: 5000,
  });
  const list = vehicles.data ?? [];
  useVehicleSubscription(list.map((v) => v.vehicleId));

  const initial = useQueries({
    queries: list.map((v) => ({
      queryKey: ["latest", v.vehicleId],
      queryFn: () => apiGet<TelemetryPoint>(`/api/vehicles/${v.vehicleId}/telemetry/latest`),
      staleTime: Infinity,
    })),
  });
  const live = useLiveStore((s) => s.latest);
  const missions = useActiveMissions();
  const latestById = new Map(list.map((v, i) => [v.vehicleId, newest(live[v.vehicleId], initial[i]?.data)]));

  if (vehicles.isError) {
    return <p className="text-rose-700">Kontrol düzlemine ulaşılamıyor: {String(vehicles.error)}</p>;
  }

  return (
    <div className="space-y-6">
      <section className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {list.map((v) => (
          <VehicleCard
            key={v.vehicleId}
            vehicle={v}
            latest={latestById.get(v.vehicleId)}
            mission={missions.get(v.vehicleId)}
          />
        ))}
        {vehicles.isSuccess && list.length === 0 && (
          <p className="text-slate-500">Henüz araç yok. Araçlar ilk durum mesajında otomatik kaydolur.</p>
        )}
      </section>
      <section className="rounded-lg border border-slate-200 bg-white p-4">
        <h2 className="mb-2 font-semibold">Havuz planı (50 × 25 m)</h2>
        <PoolMap
          className="w-full"
          vehicles={list.flatMap((v) => {
            const p = latestById.get(v.vehicleId);
            return p?.posX != null && p?.posY != null
              ? [{ id: v.vehicleId, x: p.posX, y: p.posY, heading: p.headingDeg ?? 0, online: v.online }]
              : [];
          })}
        />
      </section>
    </div>
  );
}

export default function FleetPage() {
  return (
    <main className="mx-auto max-w-6xl p-6">
      <h1 className="mb-4 text-2xl font-semibold">Filo</h1>
      <RequireSession>
        <FleetView />
      </RequireSession>
    </main>
  );
}
