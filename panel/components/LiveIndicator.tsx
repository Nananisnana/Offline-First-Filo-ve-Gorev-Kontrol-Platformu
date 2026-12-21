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
  const color = status === "connected" ? "bg-emerald-500" : status === "disconnected" ? "bg-rose-500" : "bg-amber-400";
  return (
    <span className="inline-flex items-center gap-1 text-xs text-slate-500" title="Panel ↔ sunucu canlı bağlantısı">
      <span className={`h-2 w-2 rounded-full ${color}`} />
      {LABEL[status]}
    </span>
  );
}
