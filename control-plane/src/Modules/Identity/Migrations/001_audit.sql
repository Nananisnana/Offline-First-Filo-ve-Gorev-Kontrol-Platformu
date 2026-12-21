-- Identity modülü: denetim kaydı (FR-15). Kullanıcılar ve giriş Faz 4'te (002).
CREATE TABLE identity.audit_entries (
  id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  at             timestamptz NOT NULL DEFAULT now(),
  actor          text        NOT NULL,
  action         text        NOT NULL,
  target         text        NOT NULL,
  payload        jsonb,
  correlation_id text
);
CREATE INDEX ix_audit_at ON identity.audit_entries (at DESC);
