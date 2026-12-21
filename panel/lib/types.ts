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

// Faz 4: kurallar, alarmlar, denetim. Kaynak: Alarms/Application/RuleContracts.cs, AlarmContracts.cs,
// Identity/Application/AuthContracts.cs. Kural sözcükleri ajandaki models.Rule ile aynı (ADR-09).

export const METRICS = ["battery_pct", "depth_m", "heading_deg", "speed_mps", "pos_x", "pos_y", "temp_c"] as const;
export const OPERATORS = ["<", "<=", ">", ">=", "=="] as const;
export const SEVERITIES = ["info", "warning", "critical"] as const;
export const SAFE_ACTIONS = ["stop", "surface"] as const;

export type Metric = (typeof METRICS)[number];
export type Operator = (typeof OPERATORS)[number];
export type Severity = (typeof SEVERITIES)[number];

export type RuleAction = { type: "raise_alarm" } | { type: "safe_action"; action: (typeof SAFE_ACTIONS)[number] };

export type Rule = {
  id: string;
  metric: Metric;
  op: Operator;
  threshold: number;
  forSeconds: number;
  cooldownSeconds: number;
  severity: Severity;
  actions: RuleAction[];
  enabled: boolean;
  updatedAt: string;
};

/** POST/PUT gövdesi; `id` yalnız oluşturmada. */
export type RuleRequest = Omit<Rule, "updatedAt">;

export type RulesResponse = { configVersion: number; rules: Rule[] };

export type RuleChange = { rule: Rule | null; configVersion: number };

export type AlarmState = "raised" | "acknowledged" | "cleared";

/** `raisedAt` araçta koşulun gerçekleştiği an, `receivedAt` sunucuya ulaştığı an (FR-11). */
export type Alarm = {
  alarmId: string;
  vehicleId: string;
  ruleId: string;
  severity: Severity;
  metric: Metric;
  op: Operator;
  value: number;
  threshold: number;
  actions: string[];
  state: AlarmState;
  raisedAt: string;
  receivedAt: string;
  acknowledgedBy: string | null;
  acknowledgedAt: string | null;
  clearedAt: string | null;
  clearReason: string | null;
};

/** SignalR `AlarmRaised` / `AlarmCleared` / `AlarmAcknowledged` (fleet grubu); yalnız sorguları tazelemek için. */
export type AlarmLiveMessage = { alarmId: string; vehicleId: string };

export type AuditEntry = {
  id: number;
  at: string;
  actor: string;
  action: string;
  target: string;
  payload: unknown;
  correlationId: string | null;
};

/** Hub `SyncBatchApplied`: bulut sahadan bir toplu aldı (yalnız MODE=cloud). */
export type SyncBatchAppliedMessage = {
  stream: string;
  instanceId: string;
  toSeq: number;
  accepted: number;
  duplicates: number;
};

export type SyncStreamStatus = {
  stream: string;
  cursor: number;
  pending: number;
  lastSuccessAt: string | null;
  lastError: string | null;
  lastErrorAt: string | null;
};

export type SyncInbound = {
  stream: string;
  instanceId: string;
  lastToSeq: number;
  lastReceivedAt: string;
  batches: number;
  totalAccepted: number;
  totalDuplicates: number;
};

/** `GET /api/sync/status`: sahada imleçler ve bekleyenler, bulutta gelenlerin özeti. */
export type SyncStatus =
  | {
      mode: "field";
      instanceId: string;
      enabled: boolean;
      cloudUrl: string | null;
      intervalSeconds: number;
      lastRunAt: string | null;
      lastSuccessAt: string | null;
      lastError: string | null;
      consecutiveFailures: number;
      nextAttemptAt: string | null;
      pendingTotal: number;
      streams: SyncStreamStatus[];
    }
  | { mode: "cloud"; instanceId: string; lastReceivedAt: string | null; inbound: SyncInbound[] };
