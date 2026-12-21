"use client";

import { useQuery } from "@tanstack/react-query";
import PageHeader from "@/components/PageHeader";
import Link from "next/link";
import { useState } from "react";
import MissionStateBadge from "@/components/MissionStateBadge";
import RequireSession from "@/components/RequireSession";
import { useCanChange } from "@/lib/system";
import { apiGet } from "@/lib/api";
import { ALL_STATES, progress, reachedCount, STATE_LABELS } from "@/lib/missions";
import type { Mission, MissionState } from "@/lib/types";

const fmtTime = (iso: string | null) => (iso ? new Date(iso).toLocaleString("tr-TR") : "—");

// Liste SignalR MissionStateChanged ile tazelenir (fleetHub → ["missions"] geçersiz kılınır).
function MissionList() {
  const allowed = useCanChange();
  const [state, setState] = useState<MissionState | "">("");
  const missions = useQuery({
    queryKey: ["missions", state],
    queryFn: () => apiGet<Mission[]>(`/api/missions?limit=100${state ? `&state=${state}` : ""}`),
    refetchInterval: 15_000,
  });

  if (missions.isError) return <p className="text-rose-400">Görevler alınamadı: {String(missions.error)}</p>;

  return (
    <div className="space-y-4">
      <div className="flex items-center gap-3">
        <label className="text-sm text-slate-300">
          Durum{" "}
          <select
            className="ml-1 rounded-md border border-slate-700 bg-slate-950/60 px-2 py-1"
            value={state}
            onChange={(e) => setState(e.target.value as MissionState | "")}
          >
            <option value="">Tümü</option>
            {ALL_STATES.map((s) => (
              <option key={s} value={s}>
                {STATE_LABELS[s]}
              </option>
            ))}
          </select>
        </label>
        {allowed && (
          <Link
            href="/missions/new"
            className="ml-auto rounded bg-sky-600 px-3 py-1.5 text-sm text-white hover:bg-sky-500"
          >
            Yeni görev
          </Link>
        )}
      </div>
      <table className="w-full overflow-hidden card text-sm">
        <thead className="bg-slate-800/40 text-left text-slate-400">
          <tr>
            <th className="px-3 py-2">Ad</th>
            <th className="px-3 py-2">Durum</th>
            <th className="px-3 py-2">Araç</th>
            <th className="px-3 py-2">İlerleme</th>
            <th className="px-3 py-2">Oluşturma</th>
            <th className="px-3 py-2">Bitiş</th>
          </tr>
        </thead>
        <tbody>
          {(missions.data ?? []).map((m) => (
            <tr key={m.missionId} className="border-t border-slate-800/70 hover:bg-sky-500/10">
              <td className="px-3 py-2">
                <Link href={`/missions/${m.missionId}`} className="font-medium text-sky-400 hover:underline">
                  {m.name}
                </Link>
              </td>
              <td className="px-3 py-2">
                <MissionStateBadge state={m.state} />
              </td>
              <td className="px-3 py-2">{m.vehicleId ?? "—"}</td>
              <td className="px-3 py-2">
                {Math.round(progress(m.state, m.currentWaypoint, m.waypoints.length) * 100)} % ·{" "}
                {reachedCount(m.state, m.currentWaypoint, m.waypoints.length)}/{m.waypoints.length}
              </td>
              <td className="px-3 py-2 text-slate-300">{fmtTime(m.createdAt)}</td>
              <td className="px-3 py-2 text-slate-300">{fmtTime(m.finishedAt)}</td>
            </tr>
          ))}
          {missions.isSuccess && missions.data.length === 0 && (
            <tr>
              <td colSpan={6} className="px-3 py-6 text-center text-slate-400">
                Görev yok.
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </div>
  );
}

export default function MissionsPage() {
  return (
    <main className="mx-auto max-w-7xl px-6 py-8">
      <PageHeader title="Görevler" description="Görev planlama, atama ve olay kaydından tekrar oynatma" />
      <RequireSession>
        <MissionList />
      </RequireSession>
    </main>
  );
}
