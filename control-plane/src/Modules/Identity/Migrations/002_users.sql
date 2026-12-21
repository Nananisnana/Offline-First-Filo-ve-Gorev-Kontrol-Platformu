-- Identity modülü: kullanıcılar. Hesapta yalnız e-posta, parola özeti ve rol tutulur (kişisel veri yok).
-- Üç sabit kullanıcı açılışta ortam değişkenlerindeki parolalarla tohumlanır (TD-09).
CREATE TABLE identity.users (
  user_id       uuid        PRIMARY KEY,
  email         text        NOT NULL UNIQUE,
  password_hash text        NOT NULL,
  role          text        NOT NULL,
  created_at    timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT ck_users_role CHECK (role IN ('viewer', 'operator', 'admin')),
  CONSTRAINT ck_users_email_lower CHECK (email = lower(email))
);
CREATE INDEX ix_audit_action ON identity.audit_entries (action, at DESC);
