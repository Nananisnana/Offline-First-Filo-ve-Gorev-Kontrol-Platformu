-- Fleet modülü: araca gönderilen komutlar ve onay durumları (ADR-10).
CREATE TABLE fleet.commands (
  cmd_id     uuid        PRIMARY KEY,
  vehicle_id text        NOT NULL REFERENCES fleet.vehicles,
  type       text        NOT NULL,
  args       jsonb       NOT NULL,
  issued_by  text        NOT NULL,
  issued_at  timestamptz NOT NULL,
  expires_at timestamptz NOT NULL,
  status     text        NOT NULL,   -- pending | sent | accepted | executed | failed | rejected | expired
  ack_detail text,
  updated_at timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT ck_commands_status CHECK (status IN ('pending','sent','accepted','executed','failed','rejected','expired')),
  CONSTRAINT ck_commands_ttl CHECK (expires_at > issued_at)
);
CREATE INDEX ix_commands_vehicle ON fleet.commands (vehicle_id, issued_at DESC);
-- Süre dolumu servisi yalnız açık komutlara bakar
CREATE INDEX ix_commands_open ON fleet.commands (expires_at) WHERE status IN ('pending', 'sent');
