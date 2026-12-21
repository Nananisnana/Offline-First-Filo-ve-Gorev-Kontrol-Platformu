"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useMemo, useState } from "react";
import AlarmTable from "@/components/AlarmTable";
import CommandPanel from "@/components/CommandPanel";
import MissionStateBadge from "@/components/MissionStateBadge";
import RequireSession from "@/components/RequireSession";
import StatusBadge from "@/components/StatusBadge";
import TelemetryChart from "@/components/TelemetryChart";
import { useActiveMissions } from "@/lib/activeMissions";
import { apiGet } from "@/lib/api";
import { useVehicleSubscription } from "@/lib/fleetHub";
import { useLiveStore } from "@/lib/liveStore";
import { buildSeries, WINDOW_MS } from "@/lib/series";
import type { Alarm, TelemetryPoint, Vehicle } from "@/lib/types";

/** Saniyede bir ilerleyen "şimdi": grafik penceresi kayar. */
function useNow(intervalMs = 1000) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const id = setInterval(() => setNow(Date.now()), intervalMs);
    return () => clearInterval(id);
  }, [intervalMs]);
  return now;
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div>
      <dt className="text-slate-500">{label}</dt>
      <dd className="font-medium">{children}</dd>
    </div>
  );
}

/** Aracın temizlenmemiş alarmları (FR-11). Hub olayları ["alarms"] önekiyle bu sorguyu da tazeler. */
function VehicleAlarms({ id }: { id: string }) {
  const alarms = useQuery({
    queryKey: ["alarms", "open", id],
    queryFn: () => apiGet<Alarm[]>(`/api/alarms?state=open&vehicleId=${encodeURIComponent(id)}&limit=50`),
    refetchInterval: 15_000,
  });
  if (!alarms.data?.length) return null;
  return (
    <section className="space-y-2">
      <h2 className="font-semibold">
        Açık alarmlar{" "}
        <Link href="/alarms" className="text-sm font-normal text-sky-700 hover:underline">
          tümü →
        </Link>
      </h2>
      <AlarmTable alarms={alarms.data} showVehicle={false} />
    </section>
  );
}

function VehicleView({ id }: { id: string }) {
  const now = useNow();
  useVehicleSubscription([id]);

  const vehicle = useQuery({
    queryKey: ["vehicle", id],
    queryFn: () => apiGet<Vehicle>(`/api/vehicles/${encodeURIComponent(id)}`),
    refetchInterval: 5000,
  });
  // Pencere 10 sn'de bir yeniden çekilir: kesinti sonrası boşalan veri grafikte yerine oturur.
  const windowQuery = useQuery({
    queryKey: ["window", id],
    queryFn: () => {
      const to = new Date();
      const from = new Date(to.getTime() - WINDOW_MS);
      return apiGet<TelemetryPoint[]>(
        `/api/vehicles/${encodeURIComponent(id)}/telemetry?from=${from.toISOString()}&to=${to.toISOString()}`,
      );
    },
    refetchInterval: 10_000,
  });

  const mission = useActiveMissions().get(id);
  const recent = useLiveStore((s) => s.recent[id]);
  const bandsRaw = useLiveStore((s) => s.bands[id]);
  const seedOffline = useLiveStore((s) => s.seedOffline);

  // Sayfa açıldığında araç zaten çevrimdışıysa bant son görülme anından başlar.
  const v = vehicle.data;
  useEffect(() => {
    if (v && !v.online) seedOffline(id, v.lastSeenAt ? Date.parse(v.lastSeenAt) : Date.now());
  }, [v, id, seedOffline]);

  const rows = useMemo(() => buildSeries([windowQuery.data, recent], now), [windowQuery.data, recent, now]);
  const bands = bandsRaw ?? [];
  const last = recent?.at(-1) ?? windowQuery.data?.at(-1);

  if (vehicle.isError) {
    return <p className="text-rose-700">Araç bulunamadı ya da sunucuya ulaşılamıyor: {String(vehicle.error)}</p>;
  }

  return (
    <div className="space-y-4">
      <section className="rounded-lg border border-slate-200 bg-white p-4">
        <div className="flex items-center gap-3">
          <h2 className="text-lg font-semibold">{v?.name ?? id}</h2>
          {v && <StatusBadge online={v.online} />}
        </div>
        <dl className="mt-3 grid grid-cols-2 gap-3 text-sm sm:grid-cols-4">
          <Field label="Bekleyen outbox (son bildirilen)">{v?.pendingOutbox ?? "—"}</Field>
          <Field label="Son seq (araç / gelen)">
            {v?.lastSeq ?? "—"} / {last?.seq ?? "—"}
          </Field>
          <Field label="Son görülme">{v?.lastSeenAt ? new Date(v.lastSeenAt).toLocaleTimeString("tr-TR") : "—"}</Field>
          <Field label="Adaptör">
            {v?.adapter ?? "—"} {v?.agentVersion ? `· ajan ${v.agentVersion}` : ""}
          </Field>
          <Field label="Yetenekler">{v?.capabilities.join(", ") || "—"}</Field>
          <Field label="Kural sürümü (uygulanan)">
            <Link href="/rules" className="text-sky-700 hover:underline">
              {v ? v.configVersionApplied : "—"}
            </Link>
          </Field>
          <Field label="Batarya">{last?.batteryPct != null ? `${last.batteryPct.toFixed(1)} %` : "—"}</Field>
          <Field label="Derinlik">{last?.depthM != null ? `${last.depthM.toFixed(2)} m` : "—"}</Field>
          <Field label="Sıcaklık">{last?.tempC != null ? `${last.tempC.toFixed(1)} °C` : "—"}</Field>
          <Field label="Aktif görev">
            {mission ? (
              <Link
                href={`/missions/${mission.missionId}`}
                className="inline-flex items-center gap-2 text-sky-700 hover:underline"
              >
                {mission.name} <MissionStateBadge state={mission.state} />
              </Link>
            ) : (
              "—"
            )}
          </Field>
        </dl>
      </section>

      <VehicleAlarms id={id} />

      <CommandPanel vehicleId={id} capabilities={v?.capabilities ?? []} />

      <section className="grid gap-4 lg:grid-cols-3">
        <TelemetryChart
          title="Batarya"
          unit="%"
          dataKey="batteryPct"
          rows={rows}
          bands={bands}
          now={now}
          color="#0369a1"
        />
        <TelemetryChart
          title="Derinlik"
          unit="m"
          dataKey="depthM"
          rows={rows}
          bands={bands}
          now={now}
          color="#0f766e"
        />
        <TelemetryChart
          title="Sıcaklık"
          unit="°C"
          dataKey="tempC"
          rows={rows}
          bands={bands}
          now={now}
          color="#b45309"
        />
      </section>
      <p className="text-xs text-slate-500">
        Gri bant: panelin aracı çevrimdışı gördüğü aralık. Araç bu sürede örneklemeye devam eder ve bağlanınca biriken
        veriyi gönderir; bandın içi dolduğunda kayıp yoktur.
      </p>
    </div>
  );
}

export default function VehiclePage() {
  const { id } = useParams<{ id: string }>();
  const vehicleId = decodeURIComponent(id);
  return (
    <main className="mx-auto max-w-6xl p-6">
      <div className="mb-4 flex items-baseline gap-3">
        <Link href="/fleet" className="text-sm text-sky-700 hover:underline">
          ← Filo
        </Link>
        <h1 className="text-2xl font-semibold">{vehicleId}</h1>
      </div>
      <RequireSession>
        <VehicleView id={vehicleId} />
      </RequireSession>
    </main>
  );
}
