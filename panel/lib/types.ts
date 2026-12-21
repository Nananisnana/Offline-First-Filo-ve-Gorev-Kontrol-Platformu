// Kontrol düzleminin JSON yanıtları (camelCase). Kaynak: control-plane Controllers.

export type Vehicle = {
  vehicleId: string;
  name: string;
  adapter: string;
  capabilities: string[];
  status: "online" | "offline";
  online: boolean;
  lastSeenAt: string | null;
  lastSeq: number;
  pendingOutbox: number;
  configVersionApplied: number;
  agentVersion: string | null;
};

export type TelemetryPoint = {
  time: string;
  seq: number;
  batteryPct: number | null;
  depthM: number | null;
  headingDeg: number | null;
  speedMps: number | null;
  posX: number | null;
  posY: number | null;
  tempC: number | null;
};

// SignalR (/hubs/fleet) ile gelen canlı mesajlar. Kaynak: control-plane Host/Live.

/** Araç çevrimiçi/çevrimdışı oldu (LWT ya da yeni bağlantı). `at` sunucunun fark ettiği an. */
export type PresenceEvent = {
  vehicleId: string;
  online: boolean;
  at: string;
  reason: string | null;
};

/** Bir telemetri turunun araç başına son örneği. Yalnız `vehicle:{id}` grubuna abone olana gelir. */
export type VehicleTickMessage = {
  vehicleId: string;
  point: TelemetryPoint;
};

// Faz 3: görevler ve komutlar. Kaynak: Missions/Application/MissionContracts.cs, Fleet/Application/CommandQueries.cs.

export type MissionState =
  | "draft"
  | "assigned"
  | "accepted"
  | "running"
  | "paused"
  | "completed"
  | "aborted"
  | "failed";

export type Waypoint = { x: number; y: number; depth: number; speed: number };

export type Mission = {
  missionId: string;
  name: string;
  vehicleId: string | null;
  state: MissionState;
  waypoints: Waypoint[];
  currentWaypoint: number;
  createdBy: string;
  createdAt: string;
  startedAt: string | null;
  finishedAt: string | null;
  version: number;
  updatedAt: string;
};

/** Görev akışındaki bir olay. `applied = false`: kayıtta ama durum makinesine uymadığı için durumu değiştirmedi. */
export type MissionEvent = {
  globalSeq: number;
  version: number;
  type: string;
  source: "agent" | "server";
  vehicleId: string | null;
  userId: string | null;
  occurredAt: string;
  recordedAt: string;
  data: Record<string, unknown>;
  applied: boolean;
};

export type MissionDetail = { mission: Mission; events: MissionEvent[] };

export type MissionReplay = { mission: Mission; events: MissionEvent[]; samples: TelemetryPoint[] };

export type CommandStatus = "pending" | "sent" | "accepted" | "executed" | "failed" | "rejected" | "expired";

export type VehicleCommand = {
  cmdId: string;
  vehicleId: string;
  type: string;
  args: Record<string, unknown>;
  issuedBy: string;
  issuedAt: string;
  expiresAt: string;
  status: CommandStatus;
  ackDetail: string | null;
  updatedAt: string;
};

/** SignalR `MissionStateChanged` (fleet grubu). */
export type MissionStateChangedMessage = {
  missionId: string;
  vehicleId: string | null;
  state: MissionState;
  currentWaypoint: number;
  version: number;
};

/** SignalR `CommandAcknowledged` (`vehicle:{id}` grubu). */
export type CommandAcknowledgedMessage = {
  cmdId: string;
  vehicleId: string;
  type: string;
  status: CommandStatus;
  detail: string | null;
  at: string;
};
