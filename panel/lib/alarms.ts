import type { Alarm, AlarmState, Metric, Rule, RuleAction, Severity } from "./types";

// Alarm ve kural görünümü için saf yardımcılar (bileşenlerden ayrı; test edilebilir).

export const ALARM_STATE_LABELS: Record<AlarmState, string> = {
  raised: "açık",
  acknowledged: "onaylandı",
  cleared: "temizlendi",
};

export const ALARM_STATE_STYLES: Record<AlarmState, string> = {
  raised: "bg-rose-500/15 text-rose-300",
  acknowledged: "bg-amber-500/15 text-amber-300",
  cleared: "bg-slate-800 text-slate-300",
};

export const SEVERITY_LABELS: Record<Severity, string> = { info: "bilgi", warning: "uyarı", critical: "kritik" };

export const SEVERITY_STYLES: Record<Severity, string> = {
  info: "bg-sky-500/15 text-sky-300",
  warning: "bg-amber-500/15 text-amber-300",
  critical: "bg-red-500/20 text-red-200",
};

export const METRIC_LABELS: Record<Metric, string> = {
  battery_pct: "batarya %",
  depth_m: "derinlik m",
  heading_deg: "yön °",
  speed_mps: "hız m/s",
  pos_x: "konum x",
  pos_y: "konum y",
  temp_c: "sıcaklık °C",
};

export const CLEAR_REASON_LABELS: Record<string, string> = {
  condition_cleared: "koşul kalktı",
  rule_removed: "kural kaldırıldı",
};

/**
 * Alarmın araçta oluşmasıyla sunucuya ulaşması arasındaki süre (ms). Bağlıyken birkaç yüz ms; araç çevrimdışıyken
 * oluşan alarmda kesinti süresi kadar (FR-11: panel alarmı oluştuğu anla gösterir, ulaştığı anla değil).
 */
export function deliveryDelayMs(a: Pick<Alarm, "raisedAt" | "receivedAt">): number {
  return Math.max(0, Date.parse(a.receivedAt) - Date.parse(a.raisedAt));
}

/** Bu eşiğin üstündeki gecikme "çevrimdışıyken oluştu" diye işaretlenir (normal yol < 2 sn). */
export const OFFLINE_DELAY_MS = 10_000;

export function formatDuration(ms: number): string {
  if (ms < 1000) return `${ms} ms`;
  const s = Math.round(ms / 1000);
  if (s < 60) return `${s} sn`;
  const m = Math.floor(s / 60);
  if (m < 60) return `${m} dk ${s % 60} sn`;
  return `${Math.floor(m / 60)} sa ${m % 60} dk`;
}

/** "battery_pct < 20" biçiminde koşul metni. */
export function conditionText(r: Pick<Rule, "metric" | "op" | "threshold">): string {
  return `${r.metric} ${r.op} ${r.threshold}`;
}

export function actionText(a: RuleAction): string {
  return a.type === "raise_alarm" ? "alarm" : `güvenli eylem: ${a.action}`;
}

/** Alarm satırındaki eylem adları (`raise_alarm`, `surface`, …) için kısa metin. */
export function alarmActionText(action: string): string {
  return action === "raise_alarm" ? "alarm" : action;
}

/** Aracın uyguladığı kural sürümü sunucununkine eşit mi; değilse araç bağlanınca kalıcı `config` mesajını alır. */
export function configStatus(applied: number, current: number, online: boolean): "applied" | "pending" | "offline" {
  if (applied >= current) return "applied";
  return online ? "pending" : "offline";
}
