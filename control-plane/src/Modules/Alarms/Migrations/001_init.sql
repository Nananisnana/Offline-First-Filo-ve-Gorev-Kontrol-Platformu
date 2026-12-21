-- Alarms modülü: kurallar (CRUD), yapılandırma sürümü, alarm olay kaydı (ADR-04) + okuma modeli.

CREATE TABLE alarms.rules (
  rule_id          text             PRIMARY KEY,
  metric           text             NOT NULL,
  op               text             NOT NULL,
  threshold        double precision NOT NULL,
  for_seconds      int              NOT NULL DEFAULT 0,
  cooldown_seconds int              NOT NULL DEFAULT 60,
  severity         text             NOT NULL,
  actions          jsonb            NOT NULL DEFAULT '[{"type":"raise_alarm"}]',
  enabled          boolean          NOT NULL DEFAULT true,
  updated_at       timestamptz      NOT NULL DEFAULT now(),
  CONSTRAINT ck_rules_op CHECK (op IN ('<', '<=', '>', '>=', '==')),
  CONSTRAINT ck_rules_severity CHECK (severity IN ('info', 'warning', 'critical')),
  CONSTRAINT ck_rules_durations CHECK (for_seconds >= 0 AND cooldown_seconds >= 0)
);

-- Kural kümesinin sürümü: her kural değişikliği aynı işlemde bir artırır; araç "state" mesajında
-- uyguladığı sürümü bildirir (panelde "sürüm uygulandı").
CREATE TABLE alarms.config_state (
  id             int PRIMARY KEY CHECK (id = 1),
  config_version int NOT NULL
);
INSERT INTO alarms.config_state (id, config_version) VALUES (1, 1);

-- Varsayılan kural (plan 6.4 örneği): batarya 10 sn boyunca %20'nin altındaysa uyar ve yüzeye çık.
INSERT INTO alarms.rules (rule_id, metric, op, threshold, for_seconds, cooldown_seconds, severity, actions)
VALUES ('low-battery', 'battery_pct', '<', 20, 10, 300, 'warning',
        '[{"type":"raise_alarm"},{"type":"safe_action","action":"surface"}]');

-- Olay kaydı: missions.events ile aynı şablon. Akış = bir alarm (stream_id = araçta üretilen alarmId).
CREATE TABLE alarms.events (
  global_seq  bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  event_id    uuid        NOT NULL UNIQUE,      -- araç ya da sunucu üretir → yinelemeye dayanıklı ekleme
  stream_id   uuid        NOT NULL,
  version     int         NOT NULL,
  event_type  text        NOT NULL,
  payload     jsonb       NOT NULL,
  metadata    jsonb       NOT NULL,
  occurred_at timestamptz NOT NULL,
  recorded_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (stream_id, version)
);

CREATE TABLE alarms.alarms (                    -- okuma modeli
  alarm_id        uuid             PRIMARY KEY,
  vehicle_id      text             NOT NULL,
  rule_id         text             NOT NULL,
  severity        text             NOT NULL,
  metric          text             NOT NULL,
  op              text             NOT NULL,
  value           double precision NOT NULL,
  threshold       double precision NOT NULL,
  actions         text[]           NOT NULL DEFAULT '{}',
  state           text             NOT NULL,  -- raised | acknowledged | cleared
  raised_at       timestamptz      NOT NULL,  -- araçtaki oluşma zamanı
  received_at     timestamptz      NOT NULL DEFAULT now(),
  acknowledged_by text,
  acknowledged_at timestamptz,
  cleared_at      timestamptz,
  clear_reason    text,
  version         int              NOT NULL,
  CONSTRAINT ck_alarms_state CHECK (state IN ('raised', 'acknowledged', 'cleared'))
);
CREATE INDEX ix_alarms_raised ON alarms.alarms (raised_at DESC);
CREATE INDEX ix_alarms_vehicle ON alarms.alarms (vehicle_id, raised_at DESC);
CREATE INDEX ix_alarms_open ON alarms.alarms (state) WHERE state <> 'cleared';
