-- Fleet modülü: araç kaydı. Araç ilk state mesajında otomatik kaydolur.
CREATE TABLE fleet.vehicles (
  vehicle_id             text        PRIMARY KEY,
  name                   text        NOT NULL,
  adapter                text        NOT NULL,
  capabilities           text[]      NOT NULL DEFAULT '{}',
  status                 text        NOT NULL DEFAULT 'offline',   -- online | offline
  last_seen_at           timestamptz,
  last_seq               bigint      NOT NULL DEFAULT 0,
  pending_outbox         int         NOT NULL DEFAULT 0,
  config_version_applied int         NOT NULL DEFAULT 0,
  agent_version          text,
  updated_at             timestamptz NOT NULL DEFAULT now()
);
