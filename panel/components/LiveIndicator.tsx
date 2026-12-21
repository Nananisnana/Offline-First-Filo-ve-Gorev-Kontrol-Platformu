"use client";

import { useFleetHub } from "@/lib/fleetHub";
import type { HubStatus } from "@/lib/liveStore";

const LABEL: Record<HubStatus, string> = {
  connected: "canlı",
  connecting: "bağlanıyor",
  reconnecting: "yeniden bağlanıyor",
  disconnected: "bağlantı yok",
};

/** Panel ile kontrol düzlemi arasındaki SignalR bağlantısının durumu (araç bağlantısından ayrı). */
export default function LiveIndicator() {
  const status = useFleetHub();
  const color = status === "connected" ? "bg-emerald-400" : status === "disconnected" ? "bg-rose-500" : "bg-amber-400";
  return (
    <span
      className="inline-flex items-center gap-1.5 rounded-full border border-slate-800 bg-slate-900 px-2.5 py-1 text-[11px] font-medium text-slate-300"
      title="Panel ↔ sunucu canlı bağlantısı"
    >
      <span className="relative flex h-2 w-2">
        {status === "connected" && (
          <span className="absolute inline-flex h-full w-full animate-ping rounded-full bg-emerald-400 opacity-60" />
        )}
        <span className={`relative inline-flex h-2 w-2 rounded-full ${color}`} />
      </span>
      {LABEL[status]}
    </span>
  );
}
