"use client";

import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import { useQueryClient } from "@tanstack/react-query";
import { useEffect } from "react";
import { API_URL } from "./api";
import { type HubStatus, useLiveStore } from "./liveStore";
import { getSession } from "./session";
import type { PresenceEvent, VehicleTickMessage } from "./types";

// Tarayıcı başına tek SignalR bağlantısı (/hubs/fleet). Bileşenler bağlantıyı değil store'u görür.

let connection: HubConnection | null = null;
const subscriptions = new Map<string, number>(); // araç → kaç bileşen izliyor
const presenceListeners = new Set<(e: PresenceEvent | null) => void>(); // null: yeniden bağlandı

const setStatus = (s: HubStatus) => useLiveStore.getState().setStatus(s);

function notify(e: PresenceEvent | null) {
  presenceListeners.forEach((l) => l(e));
}

async function invoke(method: "SubscribeVehicle" | "UnsubscribeVehicle", vehicleId: string) {
  if (connection?.state !== HubConnectionState.Connected) return; // bağlanınca hepsi yeniden abone olur
  try {
    await connection.invoke(method, vehicleId);
  } catch (err) {
    console.warn(`${method}(${vehicleId}) başarısız`, err);
  }
}

async function resubscribeAll() {
  await Promise.all([...subscriptions.keys()].map((id) => invoke("SubscribeVehicle", id)));
}

function getConnection(): HubConnection {
  if (connection) return connection;
  const c = new HubConnectionBuilder()
    .withUrl(`${API_URL}/hubs/fleet`, { accessTokenFactory: () => getSession()?.token ?? "" })
    // Varsayılan politika 4 denemede vazgeçer; saha ağında sunucu uzun süre yok olabilir → hiç vazgeçme.
    .withAutomaticReconnect({
      nextRetryDelayInMilliseconds: (ctx) => Math.min(30_000, 1000 * 2 ** ctx.previousRetryCount),
    })
    .configureLogging(LogLevel.Warning)
    .build();

  c.on("VehicleTick", (m: VehicleTickMessage) => useLiveStore.getState().applyTick(m.vehicleId, m.point));
  c.on("VehiclePresenceChanged", (e: PresenceEvent) => {
    useLiveStore.getState().applyPresence(e);
    notify(e);
  });
  c.onreconnecting(() => setStatus("reconnecting"));
  c.onreconnected(async () => {
    setStatus("connected");
    await resubscribeAll(); // yeni bağlantı kimliği: gruplar sıfırlandı
    notify(null); // kopukken kaçan olaylar için listeler yeniden çekilsin
  });
  c.onclose(() => {
    setStatus("disconnected");
    setTimeout(() => void start(), 5000);
  });
  connection = c;
  return c;
}

async function start() {
  const c = getConnection();
  if (c.state !== HubConnectionState.Disconnected) return;
  setStatus("connecting");
  try {
    await c.start();
    setStatus("connected");
    await resubscribeAll();
  } catch {
    setStatus("disconnected");
    setTimeout(() => void start(), 5000);
  }
}

/** Bağlantıyı başlatır; varlık değişince araç listelerini yeniler. Bağlantı durumunu döner. */
export function useFleetHub(): HubStatus {
  const qc = useQueryClient();
  useEffect(() => {
    void start();
    const listener = (e: PresenceEvent | null) => {
      void qc.invalidateQueries({ queryKey: ["vehicles"] });
      void qc.invalidateQueries({ queryKey: e ? ["vehicle", e.vehicleId] : ["vehicle"] });
    };
    presenceListeners.add(listener);
    return () => {
      presenceListeners.delete(listener);
    };
  }, [qc]);
  return useLiveStore((s) => s.status);
}

/** Bileşen yaşadıkça verilen araçların `vehicle:{id}` grubuna abone olur (canlı örnekler). */
export function useVehicleSubscription(vehicleIds: string[]) {
  const key = [...vehicleIds].sort().join("|");
  useEffect(() => {
    const ids = key ? key.split("|") : [];
    for (const id of ids) {
      const n = subscriptions.get(id) ?? 0;
      subscriptions.set(id, n + 1);
      if (n === 0) void invoke("SubscribeVehicle", id);
    }
    return () => {
      for (const id of ids) {
        const n = (subscriptions.get(id) ?? 1) - 1;
        if (n > 0) {
          subscriptions.set(id, n);
        } else {
          subscriptions.delete(id);
          void invoke("UnsubscribeVehicle", id);
        }
      }
    };
  }, [key]);
}
