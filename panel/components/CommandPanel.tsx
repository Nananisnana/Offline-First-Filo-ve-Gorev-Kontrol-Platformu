"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { apiGet, apiPost } from "@/lib/api";
import { useCanChange, useIsCloud } from "@/lib/system";
import type { CommandStatus, VehicleCommand } from "@/lib/types";

// Bu uçtan yalnız güvenli eylemler ve ping gönderilir; görev komutlarını Missions modülü üretir.
// `requires`: komutun gerektirdiği araç yeteneği (ajanın gerçeklediği arayüzden türer, ADR-08).
const ACTIONS = [
  { type: "vehicle.stop", label: "Dur", requires: "safe_action", style: "bg-rose-600 hover:bg-rose-700" },
  { type: "vehicle.surface", label: "Yüzeye çık", requires: "safe_action", style: "bg-amber-500 hover:bg-amber-600" },
  { type: "agent.ping", label: "Ping", requires: "telemetry", style: "bg-slate-600 hover:bg-slate-700" },
] as const;

const STATUS_STYLES: Record<CommandStatus, string> = {
  pending: "bg-slate-100 text-slate-700",
  sent: "bg-indigo-100 text-indigo-800",
  accepted: "bg-sky-100 text-sky-800",
  executed: "bg-emerald-100 text-emerald-800",
  failed: "bg-red-200 text-red-900",
  rejected: "bg-rose-100 text-rose-800",
  expired: "bg-amber-100 text-amber-800",
};

const STATUS_LABELS: Record<CommandStatus, string> = {
  pending: "bekliyor",
  sent: "gönderildi",
  accepted: "kabul edildi",
  executed: "yürütüldü",
  failed: "başarısız",
  rejected: "reddedildi",
  expired: "süresi doldu",
};

/**
 * Araca komut gönderme ve komut geçmişi. Düğmeler aracın yeteneğine göre gösterilir: kayıt oynatıcı gibi
 * yalnız telemetri üreten bir araçta acil eylem düğmeleri yoktur. Bu yalnız kullanım kolaylığıdır; asıl
 * karar araçtadır (eksik yetenekte komut `rejected/unsupported`). Onaylar SignalR `CommandAcknowledged` ile gelir (fleetHub
 * ["commands", id]'yi tazeler); sunucunun süre aşımı kararı itilmediği için liste ayrıca 5 sn'de bir çekilir.
 */
export default function CommandPanel({ vehicleId, capabilities }: { vehicleId: string; capabilities: string[] }) {
  const qc = useQueryClient();
  const [ttl, setTtl] = useState(60);
  const path = `/api/vehicles/${encodeURIComponent(vehicleId)}/commands`;
  const history = useQuery({
    queryKey: ["commands", vehicleId],
    queryFn: () => apiGet<VehicleCommand[]>(`${path}?limit=20`),
    refetchInterval: 5000,
  });
  const send = useMutation({
    mutationFn: (type: string) => apiPost<{ cmdId: string }>(path, { type, ttlSeconds: ttl }),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ["commands", vehicleId] }),
  });
  const ttlValid = Number.isInteger(ttl) && ttl >= 1 && ttl <= 3600;
  const allowed = useCanChange(); // izleyici yalnız geçmişi görür; sunucu da 403 verir
  const cloud = useIsCloud();
  const actions = ACTIONS.filter((a) => capabilities.includes(a.requires));
  const hidden = ACTIONS.length - actions.length;

  return (
    <section className="rounded-lg border border-slate-200 bg-white p-4 text-sm">
      <div className="flex flex-wrap items-center gap-2">
        <h2 className="mr-2 font-semibold">Komutlar</h2>
        {allowed && (
          <>
            {actions.map((a) => (
              <button
                key={a.type}
                type="button"
                disabled={send.isPending || !ttlValid}
                onClick={() => send.mutate(a.type)}
                className={`rounded px-3 py-1.5 font-medium text-white disabled:opacity-40 ${a.style}`}
              >
                {a.label}
              </button>
            ))}
            <label className="ml-auto text-slate-600">
              Geçerlilik (sn){" "}
              <input
                type="number"
                min={1}
                max={3600}
                value={ttl}
                onChange={(e) => setTtl(e.target.valueAsNumber)}
                className="w-20 rounded border border-slate-300 px-1 py-0.5"
              />
            </label>
          </>
        )}
      </div>
      {send.error && <p className="mt-2 text-rose-700">{send.error.message}</p>}
      <p className="mt-1 text-xs text-slate-500">
        {cloud && "Bulut örneğinden komut gönderilmez ve komut geçmişi buluta aktarılmaz (ADR-07). "}
        {!allowed && !cloud && "Komut göndermek için operatör rolü gerekir. "}
        {allowed && hidden > 0 && "Bu araç acil eylem (dur, yüzeye çık) desteklemiyor; o düğmeler gizlendi. "}
        Araç çevrimdışıyken gönderilen komut sunucuda bekler; süresi dolmadan bağlanırsa iletilir, dolduysa araç onu
        yürütmez (expired).
      </p>
      <table className="mt-3 w-full">
        <thead className="text-left text-slate-500">
          <tr>
            <th className="py-1">Zaman</th>
            <th>Komut</th>
            <th>Durum</th>
            <th>Ayrıntı</th>
            <th>Son geçerlilik</th>
          </tr>
        </thead>
        <tbody>
          {(history.data ?? []).map((c) => (
            <tr key={c.cmdId} className="border-t border-slate-100">
              <td className="py-1 font-mono text-xs">{new Date(c.issuedAt).toLocaleTimeString("tr-TR")}</td>
              <td className="font-mono text-xs">{c.type}</td>
              <td>
                <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${STATUS_STYLES[c.status]}`}>
                  {STATUS_LABELS[c.status]}
                </span>
              </td>
              <td className="text-xs text-slate-600">{c.ackDetail ?? "—"}</td>
              <td className="font-mono text-xs text-slate-500">{new Date(c.expiresAt).toLocaleTimeString("tr-TR")}</td>
            </tr>
          ))}
          {history.isSuccess && history.data.length === 0 && (
            <tr>
              <td colSpan={5} className="py-3 text-center text-slate-500">
                Henüz komut yok.
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </section>
  );
}
