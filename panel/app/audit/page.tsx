"use client";

import { useInfiniteQuery } from "@tanstack/react-query";
import PageHeader from "@/components/PageHeader";
import { useState } from "react";
import RequireSession from "@/components/RequireSession";
import { apiGet } from "@/lib/api";
import type { AuditEntry } from "@/lib/types";

const PAGE = 100;

const ACTIONS = [
  "",
  "auth.login",
  "auth.login_failed",
  "access.denied",
  "sync.rejected",
  "rule.create",
  "rule.update",
  "rule.delete",
  "alarm.ack",
  "mission.create",
  "mission.assign",
  "mission.start",
  "mission.pause",
  "mission.resume",
  "mission.abort",
  "command.send",
];

/** Denetim kaydı (FR-15): yalnız yönetici. Kayıtlar yalnız eklenir; sayfa "daha eski" ile geriye gider. */
function AuditLog() {
  const [action, setAction] = useState("");
  const [actor, setActor] = useState("");
  const log = useInfiniteQuery({
    queryKey: ["audit", action, actor],
    initialPageParam: null as number | null,
    queryFn: ({ pageParam }) => {
      const q = new URLSearchParams({ limit: String(PAGE) });
      if (action) q.set("action", action);
      if (actor.trim()) q.set("actor", actor.trim());
      if (pageParam !== null) q.set("before", String(pageParam));
      return apiGet<AuditEntry[]>(`/api/audit?${q}`);
    },
    getNextPageParam: (last) => (last.length === PAGE ? last[last.length - 1].id : undefined),
  });
  const rows = log.data?.pages.flat() ?? [];

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-4 text-sm text-slate-300">
        <label>
          Eylem{" "}
          <select
            className="ml-1 rounded-md border border-slate-700 bg-slate-950/60 px-2 py-1"
            value={action}
            onChange={(e) => setAction(e.target.value)}
          >
            {ACTIONS.map((a) => (
              <option key={a} value={a}>
                {a || "Tümü"}
              </option>
            ))}
          </select>
        </label>
        <label>
          Kim{" "}
          <input
            className="ml-1 rounded border border-slate-700 px-2 py-1"
            value={actor}
            onChange={(e) => setActor(e.target.value)}
            placeholder="ör. viewer@fleet.local"
          />
        </label>
      </div>
      {log.error && <p className="text-rose-400">{log.error.message}</p>}
      <table className="w-full overflow-hidden card text-sm">
        <thead className="bg-slate-800/40 text-left text-slate-400">
          <tr>
            <th className="px-3 py-2">#</th>
            <th className="px-3 py-2">Zaman</th>
            <th className="px-3 py-2">Kim</th>
            <th className="px-3 py-2">Eylem</th>
            <th className="px-3 py-2">Hedef</th>
            <th className="px-3 py-2">Ayrıntı</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((e) => (
            <tr key={e.id} className="border-t border-slate-800/70 align-top">
              <td className="px-3 py-2 font-mono text-xs text-slate-500">{e.id}</td>
              <td className="px-3 py-2 font-mono text-xs">{new Date(e.at).toLocaleString("tr-TR")}</td>
              <td className="px-3 py-2 text-xs">{e.actor}</td>
              <td
                className={`px-3 py-2 font-mono text-xs ${
                  e.action === "access.denied" || e.action.endsWith("failed") || e.action.endsWith("rejected")
                    ? "text-rose-400"
                    : ""
                }`}
              >
                {e.action}
              </td>
              <td className="px-3 py-2 font-mono text-xs">{e.target}</td>
              <td
                className="max-w-md truncate px-3 py-2 font-mono text-xs text-slate-400"
                title={JSON.stringify(e.payload)}
              >
                {e.payload == null ? "—" : JSON.stringify(e.payload)}
              </td>
            </tr>
          ))}
          {log.isSuccess && rows.length === 0 && (
            <tr>
              <td colSpan={6} className="px-3 py-6 text-center text-slate-400">
                Kayıt yok.
              </td>
            </tr>
          )}
        </tbody>
      </table>
      {log.hasNextPage && (
        <button
          type="button"
          disabled={log.isFetchingNextPage}
          onClick={() => void log.fetchNextPage()}
          className="rounded border border-slate-700 px-3 py-1.5 text-sm hover:bg-slate-800 disabled:opacity-40"
        >
          Daha eski
        </button>
      )}
    </div>
  );
}

export default function AuditPage() {
  return (
    <main className="mx-auto max-w-7xl px-6 py-8">
      <PageHeader title="Denetim kaydı" description="Kim, ne zaman, neyi değiştirdi; reddedilen erişim denemeleri" />
      <RequireSession roles={["admin"]}>
        <AuditLog />
      </RequireSession>
    </main>
  );
}
