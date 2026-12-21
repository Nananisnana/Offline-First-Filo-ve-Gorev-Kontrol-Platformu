"use client";

import {
  CartesianGrid,
  Line,
  LineChart,
  ReferenceArea,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import type { OfflineBand } from "@/lib/liveStore";
import { type ChartRow, WINDOW_MS } from "@/lib/series";

const time = (t: number) => new Date(t).toLocaleTimeString("tr-TR");

type Props = {
  title: string;
  unit: string;
  dataKey: "batteryPct" | "depthM" | "tempC";
  rows: ChartRow[];
  bands: OfflineBand[];
  now: number;
  color: string;
};

/** Son 10 dakika; x ekseni örneğin araçtaki zaman damgası. Çevrimdışı aralıklar gri bant. */
export default function TelemetryChart({ title, unit, dataKey, rows, bands, now, color }: Props) {
  const from = now - WINDOW_MS;
  return (
    <figure className="rounded-lg border border-slate-200 bg-white p-3">
      <figcaption className="mb-1 flex items-center justify-between text-sm font-medium text-slate-700">
        <span>
          {title} <span className="text-slate-400">({unit})</span>
        </span>
        {bands.length > 0 && (
          <span className="inline-flex items-center gap-1 text-xs font-normal text-slate-500">
            <span className="h-3 w-3 rounded-sm bg-slate-400/40" /> çevrimdışı
          </span>
        )}
      </figcaption>
      <div className="h-48">
        <ResponsiveContainer width="100%" height="100%">
          <LineChart data={rows} margin={{ top: 4, right: 8, bottom: 0, left: -12 }}>
            <CartesianGrid strokeDasharray="3 3" stroke="#e2e8f0" />
            <XAxis
              dataKey="t"
              type="number"
              scale="time"
              domain={[from, now]}
              allowDataOverflow
              tickFormatter={time}
              tick={{ fontSize: 11 }}
              minTickGap={40}
            />
            <YAxis tick={{ fontSize: 11 }} domain={["auto", "auto"]} width={48} />
            {bands.map((b) => (
              <ReferenceArea
                key={b.from}
                x1={Math.max(b.from, from)}
                x2={b.to ?? now}
                ifOverflow="hidden"
                fill="#94a3b8"
                fillOpacity={0.3}
              />
            ))}
            <Tooltip
              labelFormatter={(t) => time(Number(t))}
              formatter={(v) => [typeof v === "number" ? v.toFixed(2) : String(v), title]}
            />
            <Line
              type="linear"
              dataKey={dataKey}
              stroke={color}
              dot={false}
              strokeWidth={1.5}
              isAnimationActive={false}
              connectNulls={false}
            />
          </LineChart>
        </ResponsiveContainer>
      </div>
    </figure>
  );
}
