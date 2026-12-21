import type { TelemetryPoint } from "./types";

export const WINDOW_MS = 10 * 60 * 1000;
/** Bu süreden uzun örnek aralığı grafikte boşluk olarak çizilir (gerçek veri yokluğunu gizlememek için). */
export const GAP_MS = 5_000;
const MAX_POINTS = 900;

export type ChartRow = { t: number; seq: number | null } & Partial<
  Record<"batteryPct" | "depthM" | "tempC", number | null>
>;

/**
 * REST penceresi ile canlı örnekleri `seq`'e göre birleştirir, pencere dışını atar, sıralar,
 * büyük aralıklara kırılma noktası ekler ve çizim için seyreltir. Saf fonksiyon.
 */
export function buildSeries(
  sources: (TelemetryPoint[] | undefined)[],
  now: number,
  windowMs = WINDOW_MS,
): ChartRow[] {
  const bySeq = new Map<number, TelemetryPoint>();
  for (const list of sources) for (const p of list ?? []) bySeq.set(p.seq, p);
  const from = now - windowMs;
  const points = [...bySeq.values()]
    .map((p) => ({ p, t: Date.parse(p.time) }))
    .filter(({ t }) => t >= from && t <= now + 5_000)
    .sort((a, b) => a.t - b.t);

  const stride = Math.max(1, Math.ceil(points.length / MAX_POINTS));
  const rows: ChartRow[] = [];
  let prevT: number | null = null;
  points.forEach(({ p, t }, i) => {
    if (i % stride !== 0 && i !== points.length - 1) return;
    if (prevT !== null && t - prevT > GAP_MS * stride) {
      rows.push({ t: prevT + 1, seq: null, batteryPct: null, depthM: null, tempC: null });
    }
    rows.push({ t, seq: p.seq, batteryPct: p.batteryPct, depthM: p.depthM, tempC: p.tempC });
    prevT = t;
  });
  return rows;
}
