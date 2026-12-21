-- Missions modülü: olay kaydı (ADR-04) + aynı işlemde güncellenen okuma modeli.
CREATE TABLE missions.events (
  global_seq  bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  event_id    uuid        NOT NULL UNIQUE,      -- araç ya da sunucu üretir → yinelemeye dayanıklı ekleme
  stream_id   uuid        NOT NULL,
  version     int         NOT NULL,
  event_type  text        NOT NULL,
  payload     jsonb       NOT NULL,
  metadata    jsonb       NOT NULL,             -- {vehicleId, source:'agent'|'server', userId, correlationId}
  occurred_at timestamptz NOT NULL,
  recorded_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (stream_id, version)
);

CREATE TABLE missions.missions (                -- okuma modeli
  mission_id       uuid        PRIMARY KEY,
  name             text        NOT NULL,
  vehicle_id       text,
  state            text        NOT NULL,
  waypoints        jsonb       NOT NULL,
  current_waypoint int         NOT NULL DEFAULT -1,
  created_by       text        NOT NULL,
  created_at       timestamptz NOT NULL,
  started_at       timestamptz,
  finished_at      timestamptz,
  version          int         NOT NULL,
  updated_at       timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_missions_created ON missions.missions (created_at DESC);
CREATE INDEX ix_missions_vehicle ON missions.missions (vehicle_id, state);
