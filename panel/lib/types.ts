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
