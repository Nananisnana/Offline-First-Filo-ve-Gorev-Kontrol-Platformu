-- Telemetry modülü: ham örnekler. (vehicle_id, seq) birincil anahtarı yinelemeye dayanıklılığı sağlar:
-- aynı örnek ikinci kez gelirse ON CONFLICT DO NOTHING ile atlanır.
CREATE TABLE telemetry.samples (
  vehicle_id  text        NOT NULL,
  seq         bigint      NOT NULL,
  time        timestamptz NOT NULL,                       -- örneğin araçtaki zaman damgası
  ingest_seq  bigint      GENERATED ALWAYS AS IDENTITY,   -- senkron imleci (saha → bulut)
  received_at timestamptz NOT NULL DEFAULT now(),
  battery_pct real, depth_m real, heading_deg real, speed_mps real, pos_x real, pos_y real, temp_c real,
  PRIMARY KEY (vehicle_id, seq)
);
CREATE INDEX ix_samples_vehicle_time ON telemetry.samples (vehicle_id, time DESC);
CREATE UNIQUE INDEX ux_samples_ingest ON telemetry.samples (ingest_seq);
