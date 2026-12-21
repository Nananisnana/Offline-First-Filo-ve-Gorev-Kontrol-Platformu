"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import RequireSession from "@/components/RequireSession";
import StatusBadge from "@/components/StatusBadge";
import { actionText, conditionText, configStatus, METRIC_LABELS, SEVERITY_LABELS, SEVERITY_STYLES } from "@/lib/alarms";
import { ApiError, apiDelete, apiGet, apiPost, apiPut } from "@/lib/api";
import { canChange, useSession } from "@/lib/session";
import {
  METRICS,
  OPERATORS,
  type Rule,
  type RuleAction,
  type RuleChange,
  type RuleRequest,
  type RulesResponse,
  SAFE_ACTIONS,
  SEVERITIES,
  type Vehicle,
} from "@/lib/types";

/** Form alanları metin olarak tutulur: boş ya da yarım sayı yazarken değer kaybolmasın; doğrulama sunucuda (400). */
type Draft = {
  id: string;
  metric: Rule["metric"];
  op: Rule["op"];
  threshold: string;
  forSeconds: string;
  cooldownSeconds: string;
  severity: Rule["severity"];
  raiseAlarm: boolean;
  safeAction: "" | (typeof SAFE_ACTIONS)[number];
  enabled: boolean;
};

const EMPTY: Draft = {
  id: "",
  metric: "battery_pct",
  op: "<",
  threshold: "20",
  forSeconds: "10",
  cooldownSeconds: "300",
  severity: "warning",
  raiseAlarm: true,
  safeAction: "",
  enabled: true,
};

function toDraft(r: Rule): Draft {
  const safe = r.actions.find((a) => a.type === "safe_action");
  return {
    id: r.id,
    metric: r.metric,
    op: r.op,
    threshold: String(r.threshold),
    forSeconds: String(r.forSeconds),
    cooldownSeconds: String(r.cooldownSeconds),
    severity: r.severity,
    raiseAlarm: r.actions.some((a) => a.type === "raise_alarm"),
    safeAction: safe?.type === "safe_action" ? safe.action : "",
    enabled: r.enabled,
  };
}

function toRequest(d: Draft): RuleRequest {
  const actions: RuleAction[] = [];
  if (d.raiseAlarm) actions.push({ type: "raise_alarm" });
  if (d.safeAction) actions.push({ type: "safe_action", action: d.safeAction });
  return {
    id: d.id.trim(),
    metric: d.metric,
    op: d.op,
    threshold: Number(d.threshold),
    forSeconds: Number(d.forSeconds),
    cooldownSeconds: Number(d.cooldownSeconds),
    severity: d.severity,
    actions,
    enabled: d.enabled,
  };
}

const input = "mt-1 w-full rounded border border-slate-300 bg-white px-2 py-1";

function FieldError({ errors, name }: { errors: Record<string, string[]>; name: string }) {
  const messages = Object.entries(errors)
    .filter(([k]) => k === name || k.startsWith(`${name}[`) || k.startsWith(`${name}.`))
    .flatMap(([, v]) => v);
  return messages.length ? <span className="text-xs text-rose-700">{messages.join(" ")}</span> : null;
}

/** Oluşturma ve düzenleme formu. Kaydedilince sunucu sürümü artırır ve kalıcı `config` mesajını yayınlar (FR-09). */
function RuleForm({ editing, onDone }: { editing: Rule | null; onDone: () => void }) {
  const qc = useQueryClient();
  const [d, setD] = useState<Draft>(editing ? toDraft(editing) : EMPTY);
  const set = <K extends keyof Draft>(k: K, v: Draft[K]) => setD((prev) => ({ ...prev, [k]: v }));
  const save = useMutation({
    mutationFn: () => {
      const body = toRequest(d);
      return editing
        ? apiPut<RuleChange>(`/api/rules/${encodeURIComponent(editing.id)}`, body)
        : apiPost<RuleChange>("/api/rules", body);
    },
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["rules"] });
      onDone();
    },
  });
  const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
  const known = ["id", "metric", "op", "threshold", "forSeconds", "cooldownSeconds", "severity", "actions"];
  const other = Object.entries(errors).filter(([k]) => !known.some((n) => k === n || k.startsWith(n)));

  return (
    <form
      className="grid gap-3 rounded-lg border border-slate-200 bg-white p-4 text-sm md:grid-cols-4"
      onSubmit={(e) => {
        e.preventDefault();
        save.mutate();
      }}
    >
      <h2 className="font-semibold md:col-span-4">{editing ? `Kuralı düzenle: ${editing.id}` : "Yeni kural"}</h2>
      <label>
        Kimlik
        <input
          className={`${input} font-mono disabled:bg-slate-100`}
          value={d.id}
          onChange={(e) => set("id", e.target.value)}
          disabled={!!editing}
          placeholder="ör. low-battery"
          required
        />
        <FieldError errors={errors} name="id" />
      </label>
      <label>
        Ölçüm
        <select className={input} value={d.metric} onChange={(e) => set("metric", e.target.value as Draft["metric"])}>
          {METRICS.map((m) => (
            <option key={m} value={m}>
              {m} ({METRIC_LABELS[m]})
            </option>
          ))}
        </select>
        <FieldError errors={errors} name="metric" />
      </label>
      <div className="flex gap-2">
        <label className="w-20">
          İşleç
          <select className={input} value={d.op} onChange={(e) => set("op", e.target.value as Draft["op"])}>
            {OPERATORS.map((o) => (
              <option key={o} value={o}>
                {o}
              </option>
            ))}
          </select>
        </label>
        <label className="flex-1">
          Eşik
          <input
            className={input}
            type="number"
            step="any"
            value={d.threshold}
            onChange={(e) => set("threshold", e.target.value)}
            required
          />
          <FieldError errors={errors} name="threshold" />
        </label>
      </div>
      <label>
        Önem
        <select
          className={input}
          value={d.severity}
          onChange={(e) => set("severity", e.target.value as Draft["severity"])}
        >
          {SEVERITIES.map((s) => (
            <option key={s} value={s}>
              {SEVERITY_LABELS[s]}
            </option>
          ))}
        </select>
      </label>
      <label>
        Süre (sn) — koşul bu kadar sürmeli
        <input
          className={input}
          type="number"
          min={0}
          value={d.forSeconds}
          onChange={(e) => set("forSeconds", e.target.value)}
          required
        />
        <FieldError errors={errors} name="forSeconds" />
      </label>
      <label>
        Bekleme (sn) — tekrar tetiklenmeden önce
        <input
          className={input}
          type="number"
          min={0}
          value={d.cooldownSeconds}
          onChange={(e) => set("cooldownSeconds", e.target.value)}
          required
        />
        <FieldError errors={errors} name="cooldownSeconds" />
      </label>
      <fieldset className="space-y-1">
        <legend>Eylemler</legend>
        <label className="flex items-center gap-2">
          <input type="checkbox" checked={d.raiseAlarm} onChange={(e) => set("raiseAlarm", e.target.checked)} /> Alarm
          üret
        </label>
        <label className="flex items-center gap-2">
          Güvenli eylem
          <select
            className="rounded border border-slate-300 bg-white px-2 py-0.5"
            value={d.safeAction}
            onChange={(e) => set("safeAction", e.target.value as Draft["safeAction"])}
          >
            <option value="">yok</option>
            {SAFE_ACTIONS.map((a) => (
              <option key={a} value={a}>
                {a}
              </option>
            ))}
          </select>
        </label>
        <FieldError errors={errors} name="actions" />
      </fieldset>
      <label className="flex items-center gap-2 self-end">
        <input type="checkbox" checked={d.enabled} onChange={(e) => set("enabled", e.target.checked)} /> Etkin (araçlara
        gönderilir)
      </label>
      <div className="flex items-end justify-end gap-2 md:col-span-4">
        {save.error && !(save.error instanceof ApiError && save.error.status === 400) && (
          <span className="mr-auto text-rose-700">{save.error.message}</span>
        )}
        {other.length > 0 && <span className="mr-auto text-rose-700">{other.flatMap(([, v]) => v).join(" ")}</span>}
        <button type="button" onClick={onDone} className="rounded border border-slate-300 px-3 py-1.5">
          Vazgeç
        </button>
        <button
          type="submit"
          disabled={save.isPending}
          className="rounded bg-sky-700 px-3 py-1.5 font-medium text-white hover:bg-sky-800 disabled:opacity-40"
        >
          Kaydet
        </button>
      </div>
    </form>
  );
}

/** Araç başına uygulanan kural sürümü: ajan `config` mesajını uygulayınca `state` ile bildirir. */
function AppliedVersions({ configVersion }: { configVersion: number }) {
  const vehicles = useQuery({
    queryKey: ["vehicles"],
    queryFn: () => apiGet<Vehicle[]>("/api/vehicles"),
    refetchInterval: 5000,
  });
  return (
    <section className="rounded-lg border border-slate-200 bg-white p-4 text-sm">
      <h2 className="font-semibold">Araçlarda uygulanan sürüm</h2>
      <ul className="mt-2 flex flex-wrap gap-3">
        {(vehicles.data ?? []).map((v) => {
          const status = configStatus(v.configVersionApplied, configVersion, v.online);
          return (
            <li key={v.vehicleId} className="flex items-center gap-2 rounded border border-slate-200 px-3 py-1.5">
              <span className="font-medium">{v.vehicleId}</span>
              <StatusBadge online={v.online} />
              {status === "applied" ? (
                <span className="rounded-full bg-emerald-100 px-2 py-0.5 text-xs font-medium text-emerald-800">
                  ✓ sürüm {v.configVersionApplied} uygulandı
                </span>
              ) : (
                <span
                  className="rounded-full bg-amber-100 px-2 py-0.5 text-xs font-medium text-amber-800"
                  title={status === "offline" ? "Araç bağlanınca kalıcı config mesajını alır" : "Araç uyguluyor"}
                >
                  sürüm {v.configVersionApplied} → {configVersion}{" "}
                  {status === "offline" ? "(bağlanınca)" : "bekleniyor"}
                </span>
              )}
            </li>
          );
        })}
      </ul>
    </section>
  );
}

function RulesView() {
  const qc = useQueryClient();
  const allowed = canChange(useSession()?.role);
  const [editing, setEditing] = useState<Rule | "new" | null>(null);
  const rules = useQuery({ queryKey: ["rules"], queryFn: () => apiGet<RulesResponse>("/api/rules") });
  const remove = useMutation({
    mutationFn: (id: string) => apiDelete<RuleChange>(`/api/rules/${encodeURIComponent(id)}`),
    onSettled: () => void qc.invalidateQueries({ queryKey: ["rules"] }),
  });

  return (
    <div className="space-y-4">
      <div className="flex items-center gap-3 text-sm">
        <span className="text-slate-600">
          Yayınlanan kural kümesi: <b>sürüm {rules.data?.configVersion ?? "…"}</b>
        </span>
        {allowed && editing === null && (
          <button
            type="button"
            onClick={() => setEditing("new")}
            className="ml-auto rounded bg-sky-700 px-3 py-1.5 text-white hover:bg-sky-800"
          >
            Yeni kural
          </button>
        )}
      </div>
      {editing !== null && (
        <RuleForm
          key={editing === "new" ? "new" : editing.id}
          editing={editing === "new" ? null : editing}
          onDone={() => setEditing(null)}
        />
      )}
      {rules.error && <p className="text-rose-700">{rules.error.message}</p>}
      {remove.error && <p className="text-rose-700">{remove.error.message}</p>}
      <table className="w-full overflow-hidden rounded-lg border border-slate-200 bg-white text-sm">
        <thead className="bg-slate-50 text-left text-slate-500">
          <tr>
            <th className="px-3 py-2">Kimlik</th>
            <th className="px-3 py-2">Koşul</th>
            <th className="px-3 py-2">Süre / bekleme</th>
            <th className="px-3 py-2">Önem</th>
            <th className="px-3 py-2">Eylemler</th>
            <th className="px-3 py-2">Etkin</th>
            <th className="px-3 py-2" />
          </tr>
        </thead>
        <tbody>
          {(rules.data?.rules ?? []).map((r) => (
            <tr key={r.id} className="border-t border-slate-100">
              <td className="px-3 py-2 font-mono text-xs">{r.id}</td>
              <td className="px-3 py-2 font-mono text-xs">{conditionText(r)}</td>
              <td className="px-3 py-2 text-xs">
                {r.forSeconds} sn / {r.cooldownSeconds} sn
              </td>
              <td className="px-3 py-2">
                <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${SEVERITY_STYLES[r.severity]}`}>
                  {SEVERITY_LABELS[r.severity]}
                </span>
              </td>
              <td className="px-3 py-2 text-xs">{r.actions.map(actionText).join(", ")}</td>
              <td className="px-3 py-2 text-xs">{r.enabled ? "evet" : "hayır"}</td>
              <td className="space-x-2 px-3 py-2 text-right whitespace-nowrap">
                {allowed && (
                  <>
                    <button type="button" className="text-sky-700 hover:underline" onClick={() => setEditing(r)}>
                      Düzenle
                    </button>
                    <button
                      type="button"
                      className="text-rose-700 hover:underline disabled:opacity-40"
                      disabled={remove.isPending}
                      onClick={() => {
                        if (window.confirm(`"${r.id}" kuralı silinsin mi? Açık alarmları araçta temizlenir.`))
                          remove.mutate(r.id);
                      }}
                    >
                      Sil
                    </button>
                  </>
                )}
              </td>
            </tr>
          ))}
          {rules.isSuccess && rules.data.rules.length === 0 && (
            <tr>
              <td colSpan={7} className="px-3 py-6 text-center text-slate-500">
                Kural yok.
              </td>
            </tr>
          )}
        </tbody>
      </table>
      {rules.data && <AppliedVersions configVersion={rules.data.configVersion} />}
      <p className="text-xs text-slate-500">
        Kurallar bildirimseldir (ADR-09): araç her örnekte yerel olarak değerlendirir, bağlantı gerekmez. Değişiklik
        sürümü artırır ve araçlara kalıcı (retained) <code>config</code> mesajıyla gider; çevrimdışı araç bağlanınca
        alır.
      </p>
    </div>
  );
}

export default function RulesPage() {
  return (
    <main className="mx-auto max-w-6xl p-6">
      <h1 className="mb-4 text-2xl font-semibold">Kurallar</h1>
      <RequireSession>
        <RulesView />
      </RequireSession>
    </main>
  );
}
