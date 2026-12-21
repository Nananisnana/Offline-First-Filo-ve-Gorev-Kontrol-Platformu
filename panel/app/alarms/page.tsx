"use client";

import { useQuery } from "@tanstack/react-query";
import PageHeader from "@/components/PageHeader";
import { useState } from "react";
import AlarmTable from "@/components/AlarmTable";
import RequireSession from "@/components/RequireSession";
import { apiGet } from "@/lib/api";
import type { Alarm, Vehicle } from "@/lib/types";

const STATE_FILTERS = [
  { value: "open", label: "Temizlenmemiş" },
  { value: "raised", label: "Onay bekleyen" },
  { value: "acknowledged", label: "Onaylanmış" },
  { value: "cleared", label: "Temizlenmiş" },
  { value: "", label: "Tümü" },
] as const;

// Liste SignalR AlarmRaised/Cleared/Acknowledged ile tazelenir (fleetHub → ["alarms"]); 15 sn'lik çekme yedektir.
function AlarmList() {
  const [state, setState] = useState<string>("open");
  const [vehicleId, setVehicleId] = useState("");
  const vehicles = useQuery({ queryKey: ["vehicles"], queryFn: () => apiGet<Vehicle[]>("/api/vehicles") });
  const alarms = useQuery({
    queryKey: ["alarms", state, vehicleId],
    queryFn: () => {
      const q = new URLSearchParams({ limit: "200" });
      if (state) q.set("state", state);
      if (vehicleId) q.set("vehicleId", vehicleId);
      return apiGet<Alarm[]>(`/api/alarms?${q}`);
    },
    refetchInterval: 15_000,
  });

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-4 text-sm text-slate-300">
        <label>
          Durum{" "}
          <select
            className="ml-1 rounded-md border border-slate-700 bg-slate-950/60 px-2 py-1"
            value={state}
            onChange={(e) => setState(e.target.value)}
          >
            {STATE_FILTERS.map((f) => (
              <option key={f.value} value={f.value}>
                {f.label}
              </option>
            ))}
          </select>
        </label>
        <label>
          Araç{" "}
          <select
            className="ml-1 rounded-md border border-slate-700 bg-slate-950/60 px-2 py-1"
            value={vehicleId}
            onChange={(e) => setVehicleId(e.target.value)}
          >
            <option value="">Tümü</option>
            {(vehicles.data ?? []).map((v) => (
              <option key={v.vehicleId} value={v.vehicleId}>
                {v.vehicleId}
              </option>
            ))}
          </select>
        </label>
        <span className="ml-auto text-xs text-slate-400">
          Kurallar araçta değerlendirilir; bağlantı yokken oluşan alarm araç bağlanınca, oluştuğu anla gelir.
        </span>
      </div>
      {alarms.error && <p className="text-rose-400">{alarms.error.message}</p>}
      {alarms.data && <AlarmTable alarms={alarms.data} />}
    </div>
  );
}

export default function AlarmsPage() {
  return (
    <main className="mx-auto max-w-7xl px-6 py-8">
      <PageHeader title="Alarmlar" description="Araçta değerlendirilen kurallardan doğan alarmlar ve onay durumu" />
      <RequireSession>
        <AlarmList />
      </RequireSession>
    </main>
  );
}
