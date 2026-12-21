"use client";

import { CartesianGrid, Line, LineChart, ReferenceArea, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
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
    <figure className="card p-4">
      <figcaption className="mb-3 flex items-center justify-between text-sm font-medium text-slate-200">
        <span className="flex items-center gap-2">
          <span className="h-2.5 w-2.5 rounded-full" style={{ background: color }} />
          {title} <span className="text-slate-500">({unit})</span>
        </span>
        {bands.length > 0 && (
          <span className="inline-flex items-center gap-1 text-xs font-normal text-slate-400">
            <span className="h-3 w-3 rounded-sm bg-slate-500/30" /> çevrimdışı
          </span>
        )}
      </figcaption>
      <div className="h-48">
        <ResponsiveContainer width="100%" height="100%">
          <LineChart data={rows} margin={{ top: 4, right: 8, bottom: 0, left: -12 }}>
            <CartesianGrid strokeDasharray="3 3" stroke="#1e293b" vertical={false} />
            <XAxis
              dataKey="t"
              type="number"
              scale="time"
              domain={[from, now]}
              allowDataOverflow
              tickFormatter={time}
              tick={{ fontSize: 11, fill: "#64748b" }}
              stroke="#334155"
              tickLine={false}
              minTickGap={40}
            />
            <YAxis tick={{ fontSize: 11, fill: "#64748b" }} stroke="#334155" tickLine={false} axisLine={false} domain={["auto", "auto"]} width={48} />
            {bands.map((b) => (
              <ReferenceArea
                key={b.from}
                x1={Math.max(b.from, from)}
                x2={b.to ?? now}
                ifOverflow="hidden"
                fill="#64748b"
                fillOpacity={0.25}
              />
            ))}
            <Tooltip
              contentStyle={{
                background: "#0f172a",
                border: "1px solid #334155",
                borderRadius: 8,
                fontSize: 12,
                boxShadow: "0 10px 25px rgb(0 0 0 / 0.4)",
              }}
              labelStyle={{ color: "#94a3b8" }}
              itemStyle={{ color: "#e2e8f0" }}
              cursor={{ stroke: "#475569", strokeDasharray: "3 3" }}
              labelFormatter={(t) => time(Number(t))}
              formatter={(v) => [typeof v === "number" ? v.toFixed(2) : String(v), title]}
            />
            <Line
              type="linear"
              dataKey={dataKey}
              stroke={color}
              dot={false}
              strokeWidth={2}
              isAnimationActive={false}
              connectNulls={false}
            />
          </LineChart>
        </ResponsiveContainer>
      </div>
    </figure>
  );
}
