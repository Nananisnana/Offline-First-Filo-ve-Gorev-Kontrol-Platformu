"use client";

import { useQueries, useQuery } from "@tanstack/react-query";
import PageHeader from "@/components/PageHeader";
import PoolMap from "@/components/PoolMap";
import RequireSession from "@/components/RequireSession";
import VehicleCard from "@/components/VehicleCard";
import { useActiveMissions } from "@/lib/activeMissions";
import { apiGet } from "@/lib/api";
import { useVehicleSubscription } from "@/lib/fleetHub";
import { useLiveStore } from "@/lib/liveStore";
import type { Alarm, TelemetryPoint, Vehicle } from "@/lib/types";

const newest = (a?: TelemetryPoint, b?: TelemetryPoint) => (!a ? b : !b ? a : a.seq >= b.seq ? a : b);

type Tone = "sky" | "emerald" | "rose" | "amber" | "slate";
const TONES: Record<Tone, string> = {
  sky: "from-sky-500/20 text-sky-300",
  emerald: "from-emerald-500/20 text-emerald-300",
  rose: "from-rose-500/20 text-rose-300",
  amber: "from-amber-500/20 text-amber-300",
  slate: "from-slate-500/10 text-slate-300",
};

/** Özet kutucuğu: etiket, büyük değer, kısa açıklama. */
function StatTile({ label, value, hint, tone }: { label: string; value: React.ReactNode; hint: string; tone: Tone }) {
  return (
    <div className={`card relative overflow-hidden bg-linear-to-br to-transparent p-4 ${TONES[tone]}`}>
      <p className="text-[11px] font-medium tracking-wider text-slate-400 uppercase">{label}</p>
      <p className="mt-2 text-3xl font-semibold text-white tabular-nums">{value}</p>
      <p className="mt-1 text-xs">{hint}</p>
    </div>
  );
}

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
  // NavBar'daki rozetle aynı sorgu anahtarı: önbellek paylaşılır, ek istek yok.
  const raised = useQuery({
    queryKey: ["alarms", "badge"],
    queryFn: () => apiGet<Alarm[]>("/api/alarms?state=raised&limit=500"),
    refetchInterval: 30_000,
  });
  const online = list.filter((v) => v.online).length;
  const pending = list.reduce((s, v) => s + v.pendingOutbox, 0);
  const raisedCount = raised.data?.length ?? 0;
  const latestById = new Map(list.map((v, i) => [v.vehicleId, newest(live[v.vehicleId], initial[i]?.data)]));

  if (vehicles.isError) {
    return <p className="text-rose-400">Kontrol düzlemine ulaşılamıyor: {String(vehicles.error)}</p>;
  }

  return (
    <div className="space-y-6">
      <section className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <StatTile
          label="Çevrimiçi araç"
          value={
            <>
              {online}
              <span className="text-lg text-slate-500"> / {list.length}</span>
            </>
          }
          hint={online === list.length ? "Tüm araçlar bağlı" : `${list.length - online} araç çevrimdışı`}
          tone={online === list.length ? "emerald" : "amber"}
        />
        <StatTile
          label="Aktif görev"
          value={missions.size}
          hint={missions.size ? "Rotada ilerleyen araçlar" : "Şu an görev yok"}
          tone="sky"
        />
        <StatTile
          label="Onay bekleyen alarm"
          value={raisedCount}
          hint={raisedCount ? "Alarmlar sayfasından onaylayın" : "Bekleyen alarm yok"}
          tone={raisedCount ? "rose" : "slate"}
        />
        <StatTile
          label="Bekleyen outbox"
          value={pending}
          hint="Araçlarda gönderilmeyi bekleyen kayıt"
          tone={pending > 50 ? "amber" : "slate"}
        />
      </section>

      <div className="flex items-baseline justify-between">
        <h2 className="text-sm font-semibold tracking-wider text-slate-400 uppercase">Araçlar</h2>
        <span className="text-xs text-slate-500">Ayrıntı için bir araca tıklayın</span>
      </div>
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
          <p className="text-slate-400">Henüz araç yok. Araçlar ilk durum mesajında otomatik kaydolur.</p>
        )}
      </section>
      <section className="card p-5">
        <div className="mb-3 flex items-baseline justify-between">
          <h2 className="font-semibold">Havuz planı</h2>
          <span className="text-xs text-slate-500">50 × 25 m · ızgara 5 m</span>
        </div>
        <PoolMap
          className="mx-auto block max-h-[440px] w-full"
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
    <main className="mx-auto max-w-7xl px-6 py-8">
      <PageHeader title="Filo" description="Araçların canlı durumu, konumu ve bekleyen verisi" />
      <RequireSession>
        <FleetView />
      </RequireSession>
    </main>
  );
}
