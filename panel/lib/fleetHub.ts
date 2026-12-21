"use client";

import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import { useQueryClient } from "@tanstack/react-query";
import { useEffect } from "react";
import { API_URL } from "./api";
import { type HubStatus, useLiveStore } from "./liveStore";
import { getSession } from "./session";
import type {
  AlarmLiveMessage,
  CommandAcknowledgedMessage,
  MissionStateChangedMessage,
  PresenceEvent,
  SyncBatchAppliedMessage,
  VehicleTickMessage,
} from "./types";

// Tarayıcı başına tek SignalR bağlantısı (/hubs/fleet). Bileşenler bağlantıyı değil store'u görür.

let connection: HubConnection | null = null;
const subscriptions = new Map<string, number>(); // araç → kaç bileşen izliyor

/** Sorgu önbelleğini tazelemeyi gerektiren hub olayları (Observer: bileşenler dinleyici ekler). */
export type HubEvent =
  | { kind: "presence"; event: PresenceEvent }
  | { kind: "mission"; event: MissionStateChangedMessage }
  | { kind: "command"; event: CommandAcknowledgedMessage }
  | { kind: "alarm"; event: AlarmLiveMessage }
  | { kind: "sync"; event: SyncBatchAppliedMessage } // yalnız bulutta: sahadan yeni veri geldi
  | { kind: "reconnected" }; // kopukken kaçan olaylar için her şey yeniden çekilir

const listeners = new Set<(e: HubEvent) => void>();

const setStatus = (s: HubStatus) => useLiveStore.getState().setStatus(s);

function notify(e: HubEvent) {
  listeners.forEach((l) => l(e));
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
    notify({ kind: "presence", event: e });
  });
  c.on("MissionStateChanged", (e: MissionStateChangedMessage) => notify({ kind: "mission", event: e }));
  c.on("CommandAcknowledged", (e: CommandAcknowledgedMessage) => notify({ kind: "command", event: e }));
  for (const name of ["AlarmRaised", "AlarmCleared", "AlarmAcknowledged"]) {
    c.on(name, (e: AlarmLiveMessage) => notify({ kind: "alarm", event: e }));
  }
  c.on("SyncBatchApplied", (e: SyncBatchAppliedMessage) => notify({ kind: "sync", event: e }));
  c.onreconnecting(() => setStatus("reconnecting"));
  c.onreconnected(async () => {
    setStatus("connected");
    await resubscribeAll(); // yeni bağlantı kimliği: gruplar sıfırlandı
    notify({ kind: "reconnected" });
  });
  c.onclose(() => {
    setStatus("disconnected");
    if (!stopped) setTimeout(() => void start(), 5000);
  });
  connection = c;
  return c;
}

let stopped = false;

async function start() {
  if (stopped || !getSession()) return; // oturum yoksa sunucu 401 verir; girişten sonra yeniden denenir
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

/** Çıkışta bağlantıyı kapatır; eski jetonla yeniden bağlanmasın diye bağlantı nesnesi de atılır. */
export async function stopFleetHub() {
  stopped = true;
  const c = connection;
  connection = null;
  if (c) await c.stop();
  setStatus("disconnected");
}

/** Olayın geçersiz kıldığı TanStack Query anahtarları (saf fonksiyon; test edilebilir). */
export function staleKeys(e: HubEvent): string[][] {
  switch (e.kind) {
    case "presence":
      return [["vehicles"], ["vehicle", e.event.vehicleId]];
    case "mission":
      return [["missions"], ["mission", e.event.missionId]];
    case "command":
      return [["commands", e.event.vehicleId]];
    case "alarm":
      return [["alarms"]];
    case "sync":
      return [["sync"], ...syncStaleKeys(e.event.stream)];
    case "reconnected":
      return [["vehicles"], ["vehicle"], ["missions"], ["mission"], ["commands"], ["alarms"]];
  }
}

/** Bulutta MQTT yok: canlı sinyal yalnız senkron toplusudur. Akışa göre hangi sorguların yenileneceği. */
function syncStaleKeys(stream: string): string[][] {
  switch (stream) {
    case "vehicles":
      return [["vehicles"], ["vehicle"]];
    case "telemetry":
      return [["window"], ["latest"], ["mission-track"]];
    case "mission-events":
      return [["missions"], ["mission"], ["mission-replay"]];
    case "alarm-events":
      return [["alarms"]];
    case "rules":
      return [["rules"]];
    default:
      return [];
  }
}

/** Bağlantıyı başlatır; hub olayları gelince ilgili sorguları yeniler. Bağlantı durumunu döner. */
export function useFleetHub(): HubStatus {
  const qc = useQueryClient();
  useEffect(() => {
    stopped = false;
    void start();
    const listener = (e: HubEvent) => {
      for (const queryKey of staleKeys(e)) void qc.invalidateQueries({ queryKey });
    };
    listeners.add(listener);
    return () => {
      listeners.delete(listener);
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
