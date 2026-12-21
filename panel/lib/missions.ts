import type { MissionEvent, MissionState, TelemetryPoint } from "./types";

// Görev durumlarının panel tarafı. Yetkili kaynak sunucudaki State desenidir (MissionState.cs);
// buradaki tablo yalnız düğmeleri etkin/edilgin göstermek içindir, geçersiz istek yine 409 alır.

export type MissionOperation = "assign" | "start" | "pause" | "resume" | "abort";

export const STATE_LABELS: Record<MissionState, string> = {
  draft: "Taslak",
  assigned: "Atandı",
  accepted: "Araç kabul etti",
  running: "Yürütülüyor",
  paused: "Duraklatıldı",
  completed: "Tamamlandı",
  aborted: "İptal edildi",
  failed: "Başarısız",
};

export const STATE_STYLES: Record<MissionState, string> = {
  draft: "bg-slate-800 text-slate-200",
  assigned: "bg-indigo-500/15 text-indigo-300",
  accepted: "bg-sky-500/15 text-sky-300",
  running: "bg-emerald-500/15 text-emerald-300",
  paused: "bg-amber-500/15 text-amber-300",
  completed: "bg-teal-500/15 text-teal-300",
  aborted: "bg-rose-500/15 text-rose-300",
  failed: "bg-red-500/20 text-red-200",
};

const ALLOWED: Record<MissionState, MissionOperation[]> = {
  draft: ["assign", "abort"],
  assigned: ["abort"],
  accepted: ["start", "abort"],
  running: ["pause", "abort"],
  paused: ["resume", "abort"],
  completed: [],
  aborted: [],
  failed: [],
};

export const ALL_STATES = Object.keys(STATE_LABELS) as MissionState[];

export function canDo(state: MissionState, op: MissionOperation): boolean {
  return ALLOWED[state].includes(op);
}

export function isFinished(state: MissionState): boolean {
  return state === "completed" || state === "aborted" || state === "failed";
}

/** Varılan waypoint sayısı. `currentWaypoint` son varılanın sırası (hiç yoksa −1). */
export function reachedCount(state: MissionState, currentWaypoint: number, total: number): number {
  if (state === "completed") return total;
  return Math.min(total, Math.max(0, currentWaypoint + 1));
}

/** İlerleme oranı 0..1 (ilerleme çubuğu). */
export function progress(state: MissionState, currentWaypoint: number, total: number): number {
  return total === 0 ? 0 : reachedCount(state, currentWaypoint, total) / total;
}

export const EVENT_LABELS: Record<string, string> = {
  MissionCreated: "Oluşturuldu",
  MissionAssigned: "Araca atandı",
  MissionAccepted: "Araç kabul etti",
  MissionStarted: "Başladı",
  WaypointReached: "Waypoint'e varıldı",
  MissionPaused: "Duraklatıldı",
  MissionResumed: "Sürdürüldü",
  MissionCompleted: "Tamamlandı",
  MissionAborted: "İptal edildi",
  MissionFailed: "Başarısız",
};

/** Olayın kısa açıklaması (zaman çizelgesi satırı). */
export function describeEvent(e: MissionEvent): string {
  const label = EVENT_LABELS[e.type] ?? e.type;
  const d = e.data;
  if (e.type === "WaypointReached" && typeof d.index === "number") return `${label} (#${d.index + 1})`;
  if (e.type === "MissionAssigned" && typeof d.vehicleId === "string") return `${label}: ${d.vehicleId}`;
  if ((e.type === "MissionAborted" || e.type === "MissionFailed") && typeof d.reason === "string")
    return `${label}: ${d.reason}`;
  return label;
}

// ---- Tekrar oynatma (replay): tek /replay isteğinin örnekleri ve olayları zaman ekseninde gezilir ----

export type ReplayFrame = {
  /** O ana kadarki son örnek (yoksa undefined). */
  sample: TelemetryPoint | undefined;
  /** O ana kadar izlenen yol. */
  trail: { x: number; y: number }[];
  /** O ana kadar araçta oluşmuş olay sayısı. */
  eventsSoFar: number;
};

/** `samples` zamana göre sıralı olmalı. `t` epoch ms. İkili arama: kare başına O(log n) + iz kopyası. */
export function frameAt(samples: TelemetryPoint[], events: MissionEvent[], t: number): ReplayFrame {
  let lo = 0;
  let hi = samples.length; // samples[0..lo) zamanı ≤ t
  while (lo < hi) {
    const mid = (lo + hi) >>> 1;
    if (Date.parse(samples[mid].time) <= t) lo = mid + 1;
    else hi = mid;
  }
  const trail: { x: number; y: number }[] = [];
  for (let i = 0; i < lo; i++) {
    const s = samples[i];
    if (s.posX != null && s.posY != null) trail.push({ x: s.posX, y: s.posY });
  }
  return {
    sample: lo > 0 ? samples[lo - 1] : undefined,
    trail,
    eventsSoFar: events.filter((e) => Date.parse(e.occurredAt) <= t).length,
  };
}

/**
 * Oynatma ekseninin sınırları. Örnek varsa örneklerin aralığı (sunucu onu başlama − 5 sn ile bitiş + 5 sn
 * arasından seçer); yoksa olayların aralığı. Oluşturma ile başlama arasındaki boş süre eksene girmez.
 */
export function replayBounds(samples: TelemetryPoint[], events: MissionEvent[]): { from: number; to: number } | null {
  const times =
    samples.length > 0 ? samples.map((s) => Date.parse(s.time)) : events.map((e) => Date.parse(e.occurredAt));
  if (times.length === 0) return null;
  return { from: times.reduce((a, b) => Math.min(a, b)), to: times.reduce((a, b) => Math.max(a, b)) };
}

/** `t` anına kadar varılan waypoint sayısı (yalnız durum makinesine uyan olaylar sayılır). */
export function reachedAt(events: MissionEvent[], total: number, t: number): number {
  let reached = 0;
  for (const e of events) {
    if (!e.applied || Date.parse(e.occurredAt) > t) continue;
    if (e.type === "MissionCompleted") return total;
    if (e.type === "WaypointReached" && typeof e.data.index === "number") reached = Math.max(reached, e.data.index + 1);
  }
  return Math.min(reached, total);
}

/** Örnekleri `seq`'e göre tekilleştirip zamana göre sıralar (REST penceresi + canlı akış birleşimi). */
export function mergeSamples(...lists: (TelemetryPoint[] | undefined)[]): TelemetryPoint[] {
  const bySeq = new Map<number, TelemetryPoint>();
  for (const list of lists) for (const p of list ?? []) bySeq.set(p.seq, p);
  return [...bySeq.values()].sort((a, b) => a.seq - b.seq);
}
