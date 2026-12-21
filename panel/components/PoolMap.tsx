"use client";

import type { MouseEvent } from "react";

// Havuz planı: düz SVG, yerel metre (50 × 25 m). Yön 0° = +y (kuzey), saat yönünde.
export const POOL_W = 50;
export const POOL_H = 25;
const SCALE = 12; // px / m

export type MapVehicle = { id: string; x: number; y: number; heading: number; online: boolean };
export type MapPoint = { x: number; y: number };

type Props = {
  vehicles: MapVehicle[];
  className?: string;
  /** Görev rotası; ilk `reached` tanesi varılmış (yeşil) çizilir. */
  waypoints?: MapPoint[];
  reached?: number;
  /** Aracın izlediği yol (canlı ya da tekrar oynatma). */
  trail?: MapPoint[];
  /** Verilirse plan tıklanabilir: tıklanan nokta metre cinsinden (0,5 m'ye yuvarlanmış) bildirilir. */
  onPick?: (p: MapPoint) => void;
};

const sx = (x: number) => x * SCALE;
const sy = (y: number) => (POOL_H - y) * SCALE; // SVG'de y aşağı doğru
const points = (list: MapPoint[]) => list.map((p) => `${sx(p.x)},${sy(p.y)}`).join(" ");

function pick(e: MouseEvent<SVGSVGElement>, onPick: (p: MapPoint) => void) {
  const r = e.currentTarget.getBoundingClientRect();
  const round = (v: number, max: number) => Math.min(max, Math.max(0, Math.round(v * 2) / 2));
  onPick({
    x: round(((e.clientX - r.left) / r.width) * POOL_W, POOL_W),
    y: round(POOL_H - ((e.clientY - r.top) / r.height) * POOL_H, POOL_H),
  });
}

export default function PoolMap({ vehicles, className, waypoints = [], reached = 0, trail = [], onPick }: Props) {
  return (
    <svg
      viewBox={`0 0 ${POOL_W * SCALE} ${POOL_H * SCALE}`}
      className={`${className ?? ""} ${onPick ? "cursor-crosshair" : ""}`}
      role="img"
      aria-label="Havuz planı"
      onClick={onPick ? (e) => pick(e, onPick) : undefined}
    >
      <rect width={POOL_W * SCALE} height={POOL_H * SCALE} className="fill-sky-950/50 stroke-sky-800" strokeWidth={2} rx={8} />
      {Array.from({ length: POOL_W / 5 - 1 }, (_, i) => (
        <line
          key={i}
          x1={(i + 1) * 5 * SCALE}
          x2={(i + 1) * 5 * SCALE}
          y1={0}
          y2={POOL_H * SCALE}
          className="stroke-sky-900/70"
        />
      ))}
      {waypoints.length > 1 && (
        <polyline
          points={points(waypoints)}
          fill="none"
          className="stroke-indigo-400/70"
          strokeWidth={2}
          strokeDasharray="6 4"
        />
      )}
      {trail.length > 1 && <polyline points={points(trail)} fill="none" className="stroke-sky-400" strokeWidth={2} />}
      {waypoints.map((w, i) => {
        return (
          <g key={i} transform={`translate(${sx(w.x)} ${sy(w.y)})`}>
            <circle
              r={9}
              className={i < reached ? "fill-emerald-500" : "fill-slate-950 stroke-indigo-400"}
              strokeWidth={2}
            />
            <text y={4} textAnchor="middle" className={`text-[10px] ${i < reached ? "fill-white" : "fill-indigo-300"}`}>
              {i + 1}
            </text>
          </g>
        );
      })}
      {vehicles.map((v) => {
        return (
          <g key={v.id} transform={`translate(${sx(v.x)} ${sy(v.y)}) rotate(${v.heading})`}>
            <path d="M0,-10 L7,8 L0,4 L-7,8 Z" className={v.online ? "fill-sky-400 drop-shadow-[0_0_6px_rgb(56_189_248/0.7)]" : "fill-slate-600"} />
            <text y={22} textAnchor="middle" className="fill-slate-300 text-[11px] font-medium" transform={`rotate(${-v.heading})`}>
              {v.id}
            </text>
          </g>
        );
      })}
    </svg>
  );
}
