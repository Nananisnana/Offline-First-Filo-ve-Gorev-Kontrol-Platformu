import Link from "next/link";
import { STATE_LABELS } from "@/lib/missions";
import type { Mission, TelemetryPoint, Vehicle } from "@/lib/types";
import StatusBadge from "./StatusBadge";

function fmt(v: number | null | undefined, digits = 1, unit = "") {
  return v === null || v === undefined ? "—" : `${v.toFixed(digits)}${unit}`;
}

function batteryTone(pct: number) {
  return pct < 20 ? "bg-rose-500" : pct < 50 ? "bg-amber-400" : "bg-emerald-400";
}

type Props = { vehicle: Vehicle; latest?: TelemetryPoint; mission?: Mission };

export default function VehicleCard({ vehicle, latest, mission }: Props) {
  const battery = latest?.batteryPct;
  return (
    <Link
      href={`/vehicles/${vehicle.vehicleId}`}
      className="card group block p-4 transition-all hover:-translate-y-0.5 hover:border-sky-500/40 hover:shadow-sky-500/5"
    >
      <div className="flex items-start justify-between gap-2">
        <div className="min-w-0">
          <h2 className="truncate font-semibold text-white group-hover:text-sky-300">{vehicle.name}</h2>
          <p className="mt-0.5 truncate text-[11px] text-slate-500">
            {vehicle.adapter} · {vehicle.capabilities.join(", ") || "yetenek yok"}
          </p>
        </div>
        <StatusBadge online={vehicle.online} />
      </div>

      <div className="mt-4">
        <div className="flex items-baseline justify-between text-xs">
          <span className="text-slate-400">Batarya</span>
          <span className="font-mono font-medium text-slate-100">{fmt(battery, 1, " %")}</span>
        </div>
        <div className="mt-1.5 h-1.5 overflow-hidden rounded-full bg-slate-800">
          <div
            className={`h-full rounded-full transition-[width] duration-700 ${battery != null ? batteryTone(battery) : ""}`}
            style={{ width: `${Math.max(0, Math.min(100, battery ?? 0))}%` }}
          />
        </div>
      </div>

      <dl className="mt-4 grid grid-cols-3 gap-2 text-xs">
        <div className="rounded-md bg-slate-950/50 px-2 py-1.5">
          <dt className="text-slate-500">Derinlik</dt>
          <dd className="mt-0.5 font-mono font-medium text-slate-100">{fmt(latest?.depthM, 2, " m")}</dd>
        </div>
        <div className="rounded-md bg-slate-950/50 px-2 py-1.5">
          <dt className="text-slate-500">Outbox</dt>
          <dd className={`mt-0.5 font-mono font-medium ${vehicle.pendingOutbox > 0 ? "text-amber-300" : "text-slate-100"}`}>
            {vehicle.pendingOutbox}
          </dd>
        </div>
        <div className="rounded-md bg-slate-950/50 px-2 py-1.5">
          <dt className="text-slate-500">Son seq</dt>
          <dd className="mt-0.5 font-mono font-medium text-slate-100">{latest?.seq ?? vehicle.lastSeq}</dd>
        </div>
      </dl>

      <div className="mt-4 flex items-center justify-between gap-2 border-t border-slate-800 pt-3 text-[11px]">
        <span className="truncate text-slate-400">
          {mission ? (
            <>
              <span className="text-sky-300">{mission.name}</span> · {STATE_LABELS[mission.state]}
            </>
          ) : (
            "Görev yok"
          )}
        </span>
        <span className="shrink-0 font-mono text-slate-500">
          {vehicle.lastSeenAt ? new Date(vehicle.lastSeenAt).toLocaleTimeString("tr-TR") : "—"}
        </span>
      </div>
    </Link>
  );
}
