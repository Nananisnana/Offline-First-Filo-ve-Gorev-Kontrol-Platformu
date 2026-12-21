"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import PoolMap from "@/components/PoolMap";
import RequireSession from "@/components/RequireSession";
import { apiGet, apiPost } from "@/lib/api";
import type { MissionDetail, Vehicle, Waypoint } from "@/lib/types";

// Sunucudaki doğrulamanın (Waypoint.Validate, Mission.Create) panel tarafı; yetkili olan sunucudur.
const MAX_WAYPOINTS = 50;
const MAX_DEPTH = 5;
const MAX_SPEED = 2;

function validate(name: string, waypoints: Waypoint[]): string | null {
  if (!name.trim() || name.trim().length > 100) return "Ad 1-100 karakter olmalı";
  if (waypoints.length === 0) return "Plana tıklayarak en az bir waypoint ekleyin";
  if (waypoints.length > MAX_WAYPOINTS) return `En fazla ${MAX_WAYPOINTS} waypoint`;
  const bad = waypoints.findIndex(
    (w) => !(w.depth >= 0 && w.depth <= MAX_DEPTH) || !(w.speed > 0 && w.speed <= MAX_SPEED),
  );
  return bad >= 0 ? `Waypoint #${bad + 1}: derinlik 0-${MAX_DEPTH} m, hız 0-${MAX_SPEED} m/s arası olmalı` : null;
}

function NumberCell({ value, step, onChange }: { value: number; step: number; onChange: (v: number) => void }) {
  return (
    <input
      type="number"
      step={step}
      value={value}
      onChange={(e) => onChange(e.target.valueAsNumber)}
      className="w-20 rounded border border-slate-300 px-1 py-0.5"
    />
  );
}

function NewMissionForm() {
  const router = useRouter();
  const qc = useQueryClient();
  const [name, setName] = useState("");
  const [waypoints, setWaypoints] = useState<Waypoint[]>([]);
  const [depth, setDepth] = useState(1);
  const [speed, setSpeed] = useState(0.6);
  const [vehicleId, setVehicleId] = useState("");

  const vehicles = useQuery({ queryKey: ["vehicles"], queryFn: () => apiGet<Vehicle[]>("/api/vehicles") });
  // Yalnız görev yürütebilen araçlar (yetenek: mission); sunucu da atamada denetler (409).
  const eligible = (vehicles.data ?? []).filter((v) => v.capabilities.includes("mission"));

  const create = useMutation({
    mutationFn: async () => {
      const created = await apiPost<MissionDetail>("/api/missions", { name: name.trim(), waypoints });
      const id = created.mission.missionId;
      if (vehicleId) await apiPost(`/api/missions/${id}/assign`, { vehicleId });
      return id;
    },
    onSuccess: (id) => {
      void qc.invalidateQueries({ queryKey: ["missions"] });
      router.push(`/missions/${id}`);
    },
  });

  const error = validate(name, waypoints);
  const update = (i: number, patch: Partial<Waypoint>) =>
    setWaypoints((list) => list.map((w, j) => (j === i ? { ...w, ...patch } : w)));

  return (
    <div className="grid gap-4 lg:grid-cols-[1fr_22rem]">
      <section className="rounded-lg border border-slate-200 bg-white p-4">
        <h2 className="mb-1 font-semibold">Rota</h2>
        <p className="mb-2 text-xs text-slate-500">
          Plana tıklayın: her tıklama aşağıdaki derinlik ve hızla bir waypoint ekler (0,5 m ızgara).
        </p>
        <PoolMap
          className="w-full"
          vehicles={[]}
          waypoints={waypoints}
          onPick={(p) => setWaypoints((l) => [...l, { ...p, depth, speed }])}
        />
        <div className="mt-3 flex flex-wrap items-center gap-4 text-sm">
          <label>
            Yeni noktaların derinliği (m) <NumberCell value={depth} step={0.5} onChange={setDepth} />
          </label>
          <label>
            Hızı (m/s) <NumberCell value={speed} step={0.1} onChange={setSpeed} />
          </label>
          <button
            type="button"
            className="ml-auto rounded border border-slate-300 px-2 py-1 hover:bg-slate-100 disabled:opacity-40"
            disabled={waypoints.length === 0}
            onClick={() => setWaypoints((l) => l.slice(0, -1))}
          >
            Sonuncuyu geri al
          </button>
        </div>
      </section>

      <section className="space-y-4 rounded-lg border border-slate-200 bg-white p-4 text-sm">
        <label className="block">
          <span className="text-slate-600">Görev adı</span>
          <input
            value={name}
            onChange={(e) => setName(e.target.value)}
            maxLength={100}
            className="mt-1 w-full rounded border border-slate-300 px-2 py-1"
            placeholder="ör. Havuz turu"
          />
        </label>
        <label className="block">
          <span className="text-slate-600">Araç (isteğe bağlı; sonra da atanabilir)</span>
          <select
            value={vehicleId}
            onChange={(e) => setVehicleId(e.target.value)}
            className="mt-1 w-full rounded border border-slate-300 bg-white px-2 py-1"
          >
            <option value="">Atama yok (taslak)</option>
            {eligible.map((v) => (
              <option key={v.vehicleId} value={v.vehicleId}>
                {v.vehicleId} {v.online ? "" : "(çevrimdışı)"}
              </option>
            ))}
          </select>
        </label>
        <table className="w-full [&_td]:pr-2 [&_th]:pr-2">
          <thead className="text-left text-slate-500">
            <tr>
              <th>#</th>
              <th>x, y</th>
              <th>Derinlik</th>
              <th>Hız</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {waypoints.map((w, i) => (
              <tr key={i} className="border-t border-slate-100">
                <td className="py-1">{i + 1}</td>
                <td>
                  {w.x}, {w.y}
                </td>
                <td>
                  <NumberCell value={w.depth} step={0.5} onChange={(v) => update(i, { depth: v })} />
                </td>
                <td>
                  <NumberCell value={w.speed} step={0.1} onChange={(v) => update(i, { speed: v })} />
                </td>
                <td>
                  <button
                    type="button"
                    aria-label={`Waypoint ${i + 1} sil`}
                    className="text-rose-600 hover:underline"
                    onClick={() => setWaypoints((l) => l.filter((_, j) => j !== i))}
                  >
                    sil
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {(error || create.error) && (
          <p className="text-rose-700">{create.error ? String(create.error.message) : error}</p>
        )}
        <button
          type="button"
          disabled={!!error || create.isPending}
          onClick={() => create.mutate()}
          className="w-full rounded bg-sky-700 px-3 py-2 font-medium text-white hover:bg-sky-800 disabled:opacity-40"
        >
          {create.isPending ? "Kaydediliyor…" : vehicleId ? "Oluştur ve ata" : "Taslak oluştur"}
        </button>
      </section>
    </div>
  );
}

export default function NewMissionPage() {
  return (
    <main className="mx-auto max-w-6xl p-6">
      <div className="mb-4 flex items-baseline gap-3">
        <Link href="/missions" className="text-sm text-sky-700 hover:underline">
          ← Görevler
        </Link>
        <h1 className="text-2xl font-semibold">Yeni görev</h1>
      </div>
      <RequireSession roles={["operator", "admin"]}>
        <NewMissionForm />
      </RequireSession>
    </main>
  );
}
