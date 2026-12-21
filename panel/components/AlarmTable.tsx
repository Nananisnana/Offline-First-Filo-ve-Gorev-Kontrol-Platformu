"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import {
  ALARM_STATE_LABELS,
  ALARM_STATE_STYLES,
  alarmActionText,
  CLEAR_REASON_LABELS,
  deliveryDelayMs,
  formatDuration,
  OFFLINE_DELAY_MS,
  SEVERITY_LABELS,
  SEVERITY_STYLES,
} from "@/lib/alarms";
import { apiPost } from "@/lib/api";
import { canChange, useSession } from "@/lib/session";
import type { Alarm } from "@/lib/types";

const fmt = (iso: string | null) => (iso ? new Date(iso).toLocaleString("tr-TR") : "—");

/**
 * Alarm listesi. İlk sütun araçta oluşma anıdır (`raisedAt`); ulaşma anı ve gecikme yanında gösterilir ki çevrimdışı
 * oluşan alarm ayırt edilsin (FR-11). Onay düğmesi yalnız açık alarmda ve operatör/yöneticide görünür (UC-11).
 */
export default function AlarmTable({ alarms, showVehicle = true }: { alarms: Alarm[]; showVehicle?: boolean }) {
  const qc = useQueryClient();
  const allowed = canChange(useSession()?.role);
  const ack = useMutation({
    mutationFn: (alarmId: string) => apiPost(`/api/alarms/${alarmId}/ack`),
    onSettled: () => void qc.invalidateQueries({ queryKey: ["alarms"] }),
  });

  return (
    <div className="space-y-2">
      {ack.error && <p className="rounded bg-rose-50 px-2 py-1 text-sm text-rose-800">{ack.error.message}</p>}
      <table className="w-full overflow-hidden rounded-lg border border-slate-200 bg-white text-sm">
        <thead className="bg-slate-50 text-left text-slate-500">
          <tr>
            <th className="px-3 py-2">Araçta oluştu</th>
            <th className="px-3 py-2">Sunucuya ulaştı</th>
            {showVehicle && <th className="px-3 py-2">Araç</th>}
            <th className="px-3 py-2">Kural</th>
            <th className="px-3 py-2">Koşul</th>
            <th className="px-3 py-2">Önem</th>
            <th className="px-3 py-2">Durum</th>
            <th className="px-3 py-2" />
          </tr>
        </thead>
        <tbody>
          {alarms.map((a) => {
            const delay = deliveryDelayMs(a);
            return (
              <tr key={a.alarmId} className="border-t border-slate-100 align-top">
                <td className="px-3 py-2 font-mono text-xs whitespace-nowrap">{fmt(a.raisedAt)}</td>
                <td className="px-3 py-2 font-mono text-xs whitespace-nowrap">
                  {fmt(a.receivedAt)}
                  <div className={delay > OFFLINE_DELAY_MS ? "font-sans text-amber-700" : "text-slate-400"}>
                    +{formatDuration(delay)}
                  </div>
                  {delay > OFFLINE_DELAY_MS && <div className="font-sans text-amber-700">çevrimdışıyken oluştu</div>}
                </td>
                {showVehicle && (
                  <td className="px-3 py-2 whitespace-nowrap">
                    <Link
                      href={`/vehicles/${encodeURIComponent(a.vehicleId)}`}
                      className="text-sky-700 hover:underline"
                    >
                      {a.vehicleId}
                    </Link>
                  </td>
                )}
                <td className="px-3 py-2 font-mono text-xs">{a.ruleId}</td>
                <td className="px-3 py-2 font-mono text-xs">
                  {a.metric} {a.op} {a.threshold}
                  <div className="text-slate-500">
                    değer {a.value}
                    {a.actions.length > 0 && ` · ${a.actions.map(alarmActionText).join(", ")}`}
                  </div>
                </td>
                <td className="px-3 py-2">
                  <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${SEVERITY_STYLES[a.severity]}`}>
                    {SEVERITY_LABELS[a.severity]}
                  </span>
                </td>
                <td className="px-3 py-2 text-xs">
                  <span className={`rounded-full px-2 py-0.5 font-medium ${ALARM_STATE_STYLES[a.state]}`}>
                    {ALARM_STATE_LABELS[a.state]}
                  </span>
                  {a.acknowledgedBy && (
                    <div className="mt-1 text-slate-500">
                      {a.acknowledgedBy} · {fmt(a.acknowledgedAt)}
                    </div>
                  )}
                  {a.clearedAt && (
                    <div className="mt-1 text-slate-500">
                      {CLEAR_REASON_LABELS[a.clearReason ?? ""] ?? a.clearReason ?? "temizlendi"} · {fmt(a.clearedAt)}
                    </div>
                  )}
                </td>
                <td className="px-3 py-2 text-right">
                  {allowed && a.state === "raised" && (
                    <button
                      type="button"
                      disabled={ack.isPending}
                      onClick={() => ack.mutate(a.alarmId)}
                      className="rounded bg-sky-700 px-2 py-1 text-xs font-medium text-white hover:bg-sky-800 disabled:opacity-40"
                    >
                      Onayla
                    </button>
                  )}
                </td>
              </tr>
            );
          })}
          {alarms.length === 0 && (
            <tr>
              <td colSpan={showVehicle ? 8 : 7} className="px-3 py-6 text-center text-slate-500">
                Alarm yok.
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </div>
  );
}
