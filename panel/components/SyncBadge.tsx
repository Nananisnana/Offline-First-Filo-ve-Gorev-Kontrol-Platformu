"use client";

import { useQuery } from "@tanstack/react-query";
import { useEffect, useState } from "react";
import { apiGet } from "@/lib/api";
import type { SyncStatus } from "@/lib/types";

/** "12 sn önce" biçiminde kısa göreli zaman. */
function ago(iso: string | null, now: number): string {
  if (!iso) return "hiç";
  const s = Math.max(0, Math.round((now - Date.parse(iso)) / 1000));
  if (s < 60) return `${s} sn önce`;
  if (s < 3600) return `${Math.round(s / 60)} dk önce`;
  return `${Math.round(s / 3600)} sa önce`;
}

function useNow(intervalMs: number): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const t = setInterval(() => setNow(Date.now()), intervalMs);
    return () => clearInterval(t);
  }, [intervalMs]);
  return now;
}

const tone = {
  ok: "border-emerald-500/30 bg-emerald-500/10 text-emerald-300",
  warn: "border-amber-500/30 bg-amber-500/10 text-amber-300",
  error: "border-rose-500/30 bg-rose-500/10 text-rose-300",
  off: "border-slate-800 bg-slate-800/40 text-slate-300",
  cloud: "border-sky-500/30 bg-sky-500/10 text-sky-300",
};

/**
 * Üst çubuktaki senkron rozeti (ADR-07). Sahada: güncel / gecikiyor / hata (bulut ulaşılamıyor) / kapalı.
 * Bulutta: sahadan en son ne zaman veri geldiği. `GET /api/sync/status` 10 sn'de bir; bulutta hub'ın
 * `SyncBatchApplied` olayı `["sync"]` anahtarını hemen tazeler.
 */
export default function SyncBadge() {
  const now = useNow(5_000);
  const { data, isError } = useQuery({
    queryKey: ["sync", "status"],
    queryFn: () => apiGet<SyncStatus>("/api/sync/status"),
    refetchInterval: 10_000,
  });

  if (isError) return <Badge className={tone.off} text="Senkron ?" title="Senkron durumu okunamadı" />;
  if (!data) return null;

  if (data.mode === "cloud") {
    const sources = [...new Set(data.inbound.map((i) => i.instanceId))].join(", ");
    return (
      <Badge
        className={tone.cloud}
        text={data.lastReceivedAt ? `Son senkron ${ago(data.lastReceivedAt, now)}` : "Sahadan veri gelmedi"}
        title={sources ? `Kaynak saha örnekleri: ${sources}` : "Henüz hiçbir saha örneği toplu göndermedi"}
      />
    );
  }

  if (!data.enabled) return <Badge className={tone.off} text="Senkron kapalı" title="SYNC_CLOUD_URL boş" />;
  if (data.lastError) {
    return (
      <Badge
        className={tone.error}
        text={`Senkron hatası · ${data.pendingTotal} bekliyor`}
        title={`${data.lastError} (art arda ${data.consecutiveFailures}; veriler sahada güvende, bulut açılınca gönderilir)`}
      />
    );
  }
  // Canlı sistemde turlar arasında her zaman birkaç kayıt birikir: "güncel" son başarılı turun tazeliğine bakar.
  const lastOkMs = data.lastSuccessAt ? now - Date.parse(data.lastSuccessAt) : Infinity;
  if (lastOkMs > data.intervalSeconds * 3 * 1000) {
    return (
      <Badge
        className={tone.warn}
        text={data.lastSuccessAt ? `Senkron gecikiyor · ${data.pendingTotal} bekliyor` : "Senkron başlıyor"}
        title={`Hedef: ${data.cloudUrl ?? "-"}`}
      />
    );
  }
  return (
    <Badge
      className={tone.ok}
      text={`Senkron güncel · ${ago(data.lastSuccessAt, now)}`}
      title={`Hedef: ${data.cloudUrl ?? "-"} · sonraki turda ${data.pendingTotal} kayıt`}
    />
  );
}

function Badge({ className, text, title }: { className: string; text: string; title: string }) {
  return (
    <span
      className={`inline-flex items-center rounded-full border px-2.5 py-1 text-[11px] font-medium whitespace-nowrap ${className}`}
      title={title}
      data-testid="sync-badge"
    >
      {text}
    </span>
  );
}
