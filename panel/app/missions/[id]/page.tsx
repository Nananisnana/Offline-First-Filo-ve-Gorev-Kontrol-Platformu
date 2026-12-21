"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import MissionReplayPlayer from "@/components/MissionReplayPlayer";
import MissionStateBadge from "@/components/MissionStateBadge";
import MissionTimeline from "@/components/MissionTimeline";
import PoolMap from "@/components/PoolMap";
import RequireSession from "@/components/RequireSession";
import { apiGet, apiPost } from "@/lib/api";
import { useVehicleSubscription } from "@/lib/fleetHub";
import { useLiveStore } from "@/lib/liveStore";
import { canChange, useSession } from "@/lib/session";
import { canDo, isFinished, mergeSamples, type MissionOperation, progress, reachedCount } from "@/lib/missions";
import type { Mission, MissionDetail, MissionReplay, TelemetryPoint, Vehicle } from "@/lib/types";

const fmtTime = (iso: string | null) => (iso ? new Date(iso).toLocaleTimeString("tr-TR") : "—");

/** State desenindeki işlemler. Düğme yalnız izin verilen durumda etkin; karar yine sunucunun (409). */
function MissionActions({ mission }: { mission: Mission }) {
  const qc = useQueryClient();
  const role = useSession()?.role;
  const [vehicleId, setVehicleId] = useState("");
  const [reason, setReason] = useState("");
  const vehicles = useQuery({
    queryKey: ["vehicles"],
    queryFn: () => apiGet<Vehicle[]>("/api/vehicles"),
    enabled: mission.state === "draft",
  });
  const eligible = (vehicles.data ?? []).filter((v) => v.capabilities.includes("mission"));

  const act = useMutation({
    mutationFn: (op: MissionOperation) => {
      const path = `/api/missions/${mission.missionId}/${op}`;
      if (op === "assign") return apiPost(path, { vehicleId });
      if (op === "abort") return apiPost(path, reason.trim() ? { reason: reason.trim() } : undefined);
      return apiPost(path);
    },
    // Durum araçtan olay gelince değişir (SignalR); burada yalnız sunucu tarafı değişikliği hemen çekilir.
    onSuccess: () => void qc.invalidateQueries({ queryKey: ["mission", mission.missionId] }),
  });

  const button = (op: MissionOperation, label: string, style: string, disabled = false) => (
    <button
      type="button"
      disabled={!canDo(mission.state, op) || act.isPending || disabled}
      onClick={() => act.mutate(op)}
      className={`whitespace-nowrap rounded px-3 py-1.5 text-sm font-medium disabled:cursor-not-allowed disabled:opacity-30 ${style}`}
    >
      {label}
    </button>
  );

  if (isFinished(mission.state) || !canChange(role)) return null; // izleyici değişiklik yapamaz (sunucu da 403)

  return (
    <section className="space-y-3 rounded-lg border border-slate-200 bg-white p-4 text-sm">
      <h2 className="font-semibold">Komutlar</h2>
      {mission.state === "draft" && (
        <div className="flex items-center gap-2">
          <select
            value={vehicleId}
            onChange={(e) => setVehicleId(e.target.value)}
            className="flex-1 rounded border border-slate-300 bg-white px-2 py-1"
          >
            <option value="">Araç seçin (yetenek: mission)</option>
            {eligible.map((v) => (
              <option key={v.vehicleId} value={v.vehicleId}>
                {v.vehicleId} {v.online ? "" : "(çevrimdışı)"}
              </option>
            ))}
          </select>
          {button("assign", "Ata", "bg-indigo-600 text-white hover:bg-indigo-700", !vehicleId)}
        </div>
      )}
      <div className="flex flex-wrap gap-2">
        {button("start", "Başlat", "bg-emerald-600 text-white hover:bg-emerald-700")}
        {button("pause", "Duraklat", "bg-amber-500 text-white hover:bg-amber-600")}
        {button("resume", "Sürdür", "bg-sky-600 text-white hover:bg-sky-700")}
      </div>
      <div className="flex items-center gap-2">
        <input
          value={reason}
          onChange={(e) => setReason(e.target.value)}
          placeholder="İptal nedeni (isteğe bağlı)"
          maxLength={200}
          className="flex-1 rounded border border-slate-300 px-2 py-1"
        />
        {button("abort", "İptal et", "bg-rose-600 text-white hover:bg-rose-700")}
      </div>
      {mission.state === "assigned" && (
        <p className="text-xs text-slate-500">Araç görevi kabul edince Başlat etkinleşir (MissionAccepted olayı).</p>
      )}
      {act.error && <p className="text-rose-700">{act.error.message}</p>}
    </section>
  );
}

/** Yürüyen görevde aracın canlı konumu ve başlangıçtan bu yana izlediği yol. */
function useLiveTrack(mission: Mission | undefined) {
  const vehicleId = mission?.vehicleId ?? null;
  const active = !!mission && !!vehicleId && !!mission.startedAt && !isFinished(mission.state);
  useVehicleSubscription(vehicleId && mission && !isFinished(mission.state) ? [vehicleId] : []);
  const recent = useLiveStore((s) => (vehicleId ? s.recent[vehicleId] : undefined));
  const latest = useLiveStore((s) => (vehicleId ? s.latest[vehicleId] : undefined));
  // Sayfa görev ortasında açılırsa başlangıçtan bu yana iz REST'ten tamamlanır.
  const history = useQuery({
    queryKey: ["mission-track", mission?.missionId, vehicleId],
    queryFn: () =>
      apiGet<TelemetryPoint[]>(
        `/api/vehicles/${encodeURIComponent(vehicleId!)}/telemetry?from=${encodeURIComponent(mission!.startedAt!)}&to=${new Date().toISOString()}`,
      ),
    enabled: active,
    refetchInterval: 15_000,
  });
  const since = mission?.startedAt ? Date.parse(mission.startedAt) : Infinity;
  const track = active ? mergeSamples(history.data, recent).filter((p) => Date.parse(p.time) >= since) : [];
  return {
    latest: active || mission?.state === "assigned" || mission?.state === "accepted" ? latest : undefined,
    track,
  };
}

function MissionView({ id }: { id: string }) {
  const detail = useQuery({
    queryKey: ["mission", id],
    queryFn: () => apiGet<MissionDetail>(`/api/missions/${id}`),
    refetchInterval: 10_000,
  });
  const mission = detail.data?.mission;
  const finished = !!mission && isFinished(mission.state);
  const replay = useQuery({
    queryKey: ["mission-replay", id],
    queryFn: () => apiGet<MissionReplay>(`/api/missions/${id}/replay`),
    enabled: finished,
    staleTime: Infinity, // biten görevin kaydı değişmez: tek istek
  });
  const { latest, track } = useLiveTrack(mission);

  if (detail.isError) return <p className="text-rose-700">Görev alınamadı: {detail.error.message}</p>;
  if (!mission) return <p className="text-slate-500">Yükleniyor…</p>;

  const total = mission.waypoints.length;
  const reached = reachedCount(mission.state, mission.currentWaypoint, total);
  const pct = Math.round(progress(mission.state, mission.currentWaypoint, total) * 100);

  return (
    <div className="space-y-4">
      <section className="rounded-lg border border-slate-200 bg-white p-4">
        <div className="flex flex-wrap items-center gap-3">
          <h2 className="text-lg font-semibold">{mission.name}</h2>
          <MissionStateBadge state={mission.state} />
          <span className="text-sm text-slate-500">
            Araç:{" "}
            {mission.vehicleId ? (
              <Link href={`/vehicles/${mission.vehicleId}`} className="text-sky-700 hover:underline">
                {mission.vehicleId}
              </Link>
            ) : (
              "atanmadı"
            )}
          </span>
          <span className="ml-auto text-xs text-slate-400">sürüm {mission.version}</span>
        </div>
        <div className="mt-3">
          <div className="mb-1 flex justify-between text-xs text-slate-500">
            <span>
              Waypoint {reached}/{total}
            </span>
            <span>
              Başlama {fmtTime(mission.startedAt)} · Bitiş {fmtTime(mission.finishedAt)}
            </span>
          </div>
          <div className="h-2 overflow-hidden rounded bg-slate-100" role="progressbar" aria-valuenow={pct}>
            <div className="h-full bg-emerald-500 transition-all" style={{ width: `${pct}%` }} />
          </div>
        </div>
      </section>

      {finished ? (
        replay.data ? (
          <MissionReplayPlayer replay={replay.data} />
        ) : (
          <p className="text-slate-500">
            {replay.isError ? `Replay alınamadı: ${replay.error.message}` : "Replay yükleniyor…"}
          </p>
        )
      ) : (
        <div className="grid gap-4 lg:grid-cols-[1fr_20rem]">
          <section className="rounded-lg border border-slate-200 bg-white p-4">
            <h2 className="mb-2 font-semibold">Havuz planı</h2>
            <PoolMap
              className="w-full"
              waypoints={mission.waypoints}
              reached={reached}
              trail={track.flatMap((p) => (p.posX != null && p.posY != null ? [{ x: p.posX, y: p.posY }] : []))}
              vehicles={
                latest?.posX != null && latest?.posY != null && mission.vehicleId
                  ? [
                      {
                        id: mission.vehicleId,
                        x: latest.posX,
                        y: latest.posY,
                        heading: latest.headingDeg ?? 0,
                        online: true,
                      },
                    ]
                  : []
              }
            />
          </section>
          <MissionActions mission={mission} />
        </div>
      )}

      {!finished && <MissionTimeline events={detail.data!.events} />}
    </div>
  );
}

export default function MissionPage() {
  const { id } = useParams<{ id: string }>();
  return (
    <main className="mx-auto max-w-6xl p-6">
      <div className="mb-4 flex items-baseline gap-3">
        <Link href="/missions" className="text-sm text-sky-700 hover:underline">
          ← Görevler
        </Link>
        <h1 className="text-2xl font-semibold">Görev</h1>
      </div>
      <RequireSession>
        <MissionView id={id} />
      </RequireSession>
    </main>
  );
}
