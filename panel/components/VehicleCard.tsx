import Link from "next/link";
import { STATE_LABELS } from "@/lib/missions";
import type { Mission, TelemetryPoint, Vehicle } from "@/lib/types";
import StatusBadge from "./StatusBadge";

function fmt(v: number | null | undefined, digits = 1, unit = "") {
  return v === null || v === undefined ? "—" : `${v.toFixed(digits)}${unit}`;
}

type Props = { vehicle: Vehicle; latest?: TelemetryPoint; mission?: Mission };

export default function VehicleCard({ vehicle, latest, mission }: Props) {
  return (
    <Link
      href={`/vehicles/${vehicle.vehicleId}`}
      className="block rounded-lg border border-slate-200 bg-white p-4 shadow-sm hover:border-sky-300"
    >
      <div className="flex items-center justify-between">
        <h2 className="font-semibold">{vehicle.name}</h2>
        <StatusBadge online={vehicle.online} />
      </div>
      <p className="mt-1 text-xs text-slate-500">
        {vehicle.adapter} · {vehicle.capabilities.join(", ") || "yetenek yok"}
      </p>
      <dl className="mt-3 grid grid-cols-2 gap-2 text-sm">
        <div>
          <dt className="text-slate-500">Batarya</dt>
          <dd className="font-medium">{fmt(latest?.batteryPct, 1, " %")}</dd>
        </div>
        <div>
          <dt className="text-slate-500">Derinlik</dt>
          <dd className="font-medium">{fmt(latest?.depthM, 2, " m")}</dd>
        </div>
        <div>
          <dt className="text-slate-500">Bekleyen outbox</dt>
          <dd className="font-medium">{vehicle.pendingOutbox}</dd>
        </div>
        <div>
          <dt className="text-slate-500">Son seq</dt>
          <dd className="font-medium">{latest?.seq ?? vehicle.lastSeq}</dd>
        </div>
      </dl>
      <p className="mt-3 truncate text-xs text-slate-600">
        Görev: {mission ? `${mission.name} · ${STATE_LABELS[mission.state]}` : "—"}
      </p>
      <p className="mt-1 text-xs text-slate-400">
        Son görülme: {vehicle.lastSeenAt ? new Date(vehicle.lastSeenAt).toLocaleTimeString("tr-TR") : "—"}
      </p>
    </Link>
  );
}
