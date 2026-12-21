import { create } from "zustand";
import type { PresenceEvent, TelemetryPoint } from "./types";

export type HubStatus = "connecting" | "connected" | "reconnecting" | "disconnected";

/** Panelin gözlediği çevrimdışı aralık (epoch ms). `to = null`: hâlâ çevrimdışı. */
export type OfflineBand = { from: number; to: number | null };

const RECENT_MAX = 3000; // 10 dk × 5 Hz

type LiveState = {
  status: HubStatus;
  latest: Record<string, TelemetryPoint>;
  recent: Record<string, TelemetryPoint[]>;
  bands: Record<string, OfflineBand[]>;
  setStatus: (status: HubStatus) => void;
  applyTick: (vehicleId: string, point: TelemetryPoint) => void;
  applyPresence: (e: PresenceEvent) => void;
  seedOffline: (vehicleId: string, since: number) => void;
};

/** Çevrimdışı olayı yeni bant açar; çevrimiçi olayı açık bandı kapatır. Saf fonksiyon. */
export function nextBands(bands: OfflineBand[], online: boolean, at: number): OfflineBand[] {
  const last = bands.at(-1);
  const open = last !== undefined && last.to === null;
  if (!online) return open ? bands : [...bands, { from: at, to: null }];
  return open ? [...bands.slice(0, -1), { from: last.from, to: Math.max(at, last.from) }] : bands;
}

/** Canlı akışın tarayıcı tarafı durumu (SignalR → zustand → bileşenler). */
export const useLiveStore = create<LiveState>()((set) => ({
  status: "disconnected",
  latest: {},
  recent: {},
  bands: {},
  setStatus: (status) => set({ status }),
  applyTick: (vehicleId, point) =>
    set((s) => {
      const prev = s.latest[vehicleId];
      const latest = !prev || point.seq > prev.seq ? { ...s.latest, [vehicleId]: point } : s.latest;
      const list = s.recent[vehicleId] ?? [];
      if (list.some((p) => p.seq === point.seq)) return { latest };
      const recent = [...list, point].slice(-RECENT_MAX);
      return { latest, recent: { ...s.recent, [vehicleId]: recent } };
    }),
  applyPresence: (e) =>
    set((s) => ({
      bands: { ...s.bands, [e.vehicleId]: nextBands(s.bands[e.vehicleId] ?? [], e.online, Date.parse(e.at)) },
    })),
  seedOffline: (vehicleId, since) =>
    set((s) => (s.bands[vehicleId] ? s : { bands: { ...s.bands, [vehicleId]: [{ from: since, to: null }] } })),
}));
