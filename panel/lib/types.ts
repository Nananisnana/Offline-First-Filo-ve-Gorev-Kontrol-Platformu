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
