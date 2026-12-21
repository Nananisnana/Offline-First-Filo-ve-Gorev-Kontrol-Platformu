"use client";

import { useEffect, useState } from "react";
import { frameAt, reachedAt, replayBounds } from "@/lib/missions";
import type { MissionReplay } from "@/lib/types";
import MissionTimeline from "./MissionTimeline";
import PoolMap from "./PoolMap";

const TICK_MS = 100;
const SPEEDS = [1, 5, 10, 30];

const clock = (ms: number) => {
  const s = Math.max(0, Math.round(ms / 1000));
  return `${String(Math.floor(s / 60)).padStart(2, "0")}:${String(s % 60).padStart(2, "0")}`;
};

/**
 * Biten görevin tekrar oynatılması: tek `/replay` yanıtı (olaylar + telemetri örnekleri) tarayıcıda
 * zaman ekseninde gezilir; sunucuya kare başına istek gitmez.
 */
export default function MissionReplayPlayer({ replay }: { replay: MissionReplay }) {
  const { mission, events, samples } = replay;
  const bounds = replayBounds(samples, events);
  const [t, setT] = useState(() => bounds?.from ?? 0);
  const [playing, setPlaying] = useState(false);
  const [speed, setSpeed] = useState(10);
  const end = bounds?.to ?? 0;
  const running = playing && t < end; // sona gelince zamanlayıcı kendiliğinden durur

  useEffect(() => {
    if (!running) return;
    const id = setInterval(() => setT((prev) => Math.min(end, prev + TICK_MS * speed)), TICK_MS);
    return () => clearInterval(id);
  }, [running, speed, end]);

  if (!bounds) return <p className="text-slate-500">Bu görev için tekrar oynatılacak kayıt yok.</p>;

  const frame = frameAt(samples, events, t);
  const s = frame.sample;
  const reached = reachedAt(events, mission.waypoints.length, t);

  return (
    <div className="space-y-4">
      <section className="rounded-lg border border-slate-200 bg-white p-4">
        <div className="mb-2 flex flex-wrap items-center gap-3">
          <h2 className="font-semibold">Tekrar oynatma</h2>
          <span className="text-xs text-slate-500">
            {samples.length} örnek · {events.length} olay
          </span>
        </div>
        <PoolMap
          className="w-full"
          waypoints={mission.waypoints}
          reached={reached}
          trail={frame.trail}
          vehicles={
            s?.posX != null && s?.posY != null && mission.vehicleId
              ? [{ id: mission.vehicleId, x: s.posX, y: s.posY, heading: s.headingDeg ?? 0, online: true }]
              : []
          }
        />
        <div className="mt-3 flex flex-wrap items-center gap-3 text-sm">
          <button
            type="button"
            className="w-20 rounded bg-sky-700 px-3 py-1 text-white hover:bg-sky-800"
            onClick={() => {
              if (running) return setPlaying(false);
              if (t >= end) setT(bounds.from);
              setPlaying(true);
            }}
          >
            {running ? "Durdur" : "Oynat"}
          </button>
          <input
            type="range"
            aria-label="Oynatma konumu"
            min={bounds.from}
            max={bounds.to}
            step={TICK_MS}
            value={t}
            onChange={(e) => setT(e.target.valueAsNumber)}
            className="min-w-48 flex-1"
          />
          <span className="font-mono text-xs">
            {clock(t - bounds.from)} / {clock(bounds.to - bounds.from)}
          </span>
          <select
            aria-label="Oynatma hızı"
            value={speed}
            onChange={(e) => setSpeed(Number(e.target.value))}
            className="rounded border border-slate-300 bg-white px-1 py-0.5"
          >
            {SPEEDS.map((x) => (
              <option key={x} value={x}>
                ×{x}
              </option>
            ))}
          </select>
        </div>
        <dl className="mt-3 grid grid-cols-2 gap-2 text-sm sm:grid-cols-5">
          <div>
            <dt className="text-slate-500">Waypoint</dt>
            <dd className="font-medium">
              {reached}/{mission.waypoints.length}
            </dd>
          </div>
          <div>
            <dt className="text-slate-500">Konum</dt>
            <dd className="font-medium">
              {s?.posX != null && s?.posY != null ? `${s.posX.toFixed(1)}, ${s.posY.toFixed(1)}` : "—"}
            </dd>
          </div>
          <div>
            <dt className="text-slate-500">Derinlik</dt>
            <dd className="font-medium">{s?.depthM != null ? `${s.depthM.toFixed(2)} m` : "—"}</dd>
          </div>
          <div>
            <dt className="text-slate-500">Hız</dt>
            <dd className="font-medium">{s?.speedMps != null ? `${s.speedMps.toFixed(2)} m/s` : "—"}</dd>
          </div>
          <div>
            <dt className="text-slate-500">Batarya</dt>
            <dd className="font-medium">{s?.batteryPct != null ? `${s.batteryPct.toFixed(1)} %` : "—"}</dd>
          </div>
        </dl>
      </section>
      <MissionTimeline events={events} upTo={t} />
    </div>
  );
}
