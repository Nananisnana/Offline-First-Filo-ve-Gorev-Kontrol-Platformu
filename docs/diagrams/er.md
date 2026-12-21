# ER diyagramı (Faz 4)

Tek PostgreSQL veritabanı, **modül başına bir şema** (ADR-01/02). Şemalar arasında yabancı anahtar yok: modül sınırını veritabanı da korur, başka modülün verisine yalnız `Contracts` arayüzleri ve olaylarla ulaşılır. Aşağıda düz çizgi gerçek yabancı anahtarı, kesikli çizgi mantıksal bağı (aynı kimlik değeri; veritabanı denetlemez) gösterir.

Kaynak: `control-plane/src/Modules/*/Migrations/*.sql` (DbUp, gömülü betikler; her modül kendi şemasını açılışta kurar). Rapor için görüntü: [`er.svg`](er.svg), [`er.png`](er.png).

```mermaid
erDiagram
    %% ---------- fleet ----------
    fleet_vehicles {
        text vehicle_id PK
        text name
        text adapter "sim | ..."
        text[] capabilities
        text status "online | offline"
        timestamptz last_seen_at
        bigint last_seq
        int pending_outbox
        int config_version_applied "ajanın uyguladığı kural sürümü"
        text agent_version
        timestamptz updated_at
    }
    fleet_commands {
        uuid cmd_id PK
        text vehicle_id FK
        text type
        jsonb args
        text issued_by "JWT e-postası"
        timestamptz issued_at
        timestamptz expires_at "CHECK > issued_at"
        text status "pending..expired (CHECK)"
        text ack_detail
        timestamptz updated_at
    }
    fleet_vehicles ||--o{ fleet_commands : "komut alır"

    %% ---------- telemetry ----------
    telemetry_samples {
        text vehicle_id PK
        bigint seq PK "ajanın kalıcı sayacı"
        timestamptz time "araçtaki an"
        bigint ingest_seq UK "senkron imleci"
        timestamptz received_at
        real battery_pct
        real depth_m
        real heading_deg
        real speed_mps
        real pos_x
        real pos_y
        real temp_c
    }
    telemetry_dropped_ranges {
        uuid event_id PK
        text vehicle_id
        bigint from_seq
        bigint to_seq
        int count
        text reason
        timestamptz occurred_at
        timestamptz received_at
    }
    fleet_vehicles ||..o{ telemetry_samples : "vehicle_id"
    fleet_vehicles ||..o{ telemetry_dropped_ranges : "vehicle_id"

    %% ---------- missions (olay kaydı + okuma modeli, ADR-04) ----------
    missions_events {
        bigint global_seq PK
        uuid event_id UK "yinelemeye dayanıklı ekleme"
        uuid stream_id "UK(stream_id, version)"
        int version
        text event_type
        jsonb payload
        jsonb metadata "source, vehicleId, userId, correlationId"
        timestamptz occurred_at "araçtaki ya da sunucudaki an"
        timestamptz recorded_at
    }
    missions_missions {
        uuid mission_id PK
        text name
        text vehicle_id
        text state "8 durum (State deseni)"
        jsonb waypoints
        int current_waypoint
        text created_by
        timestamptz created_at
        timestamptz started_at
        timestamptz finished_at
        int version
        timestamptz updated_at
    }
    missions_missions ||..|{ missions_events : "stream_id = mission_id"
    fleet_vehicles ||..o{ missions_missions : "vehicle_id"

    %% ---------- alarms (kurallar + olay kaydı + okuma modeli, ADR-09) ----------
    alarms_rules {
        text rule_id PK
        text metric
        text op "CHECK < <= > >= =="
        double threshold
        int for_seconds
        int cooldown_seconds
        text severity "info | warning | critical"
        jsonb actions "raise_alarm, safe_action"
        boolean enabled
        timestamptz updated_at
    }
    alarms_config_state {
        int id PK "CHECK id = 1"
        int config_version "her kural değişikliğinde +1"
    }
    alarms_events {
        bigint global_seq PK
        uuid event_id UK
        uuid stream_id "UK(stream_id, version)"
        int version
        text event_type "AlarmRaised | AlarmAcknowledged | AlarmCleared"
        jsonb payload
        jsonb metadata
        timestamptz occurred_at
        timestamptz recorded_at
    }
    alarms_alarms {
        uuid alarm_id PK
        text vehicle_id
        text rule_id "kural silinse de kalır"
        text severity
        text metric
        text op
        double value
        double threshold
        text[] actions
        text state "raised | acknowledged | cleared"
        timestamptz raised_at "araçtaki an (FR-11)"
        timestamptz received_at "sunucuya ulaşma"
        text acknowledged_by
        timestamptz acknowledged_at
        timestamptz cleared_at
        text clear_reason "condition_cleared | rule_removed"
        int version
    }
    alarms_alarms ||..|{ alarms_events : "stream_id = alarm_id"
    alarms_rules ||..o{ alarms_alarms : "rule_id"
    fleet_vehicles ||..o{ alarms_alarms : "vehicle_id"
    alarms_config_state ||..o{ fleet_vehicles : "config_version_applied <= config_version"

    %% ---------- identity (ADR-11) ----------
    identity_users {
        uuid user_id PK
        text email UK "yalnız e-posta; küçük harf (CHECK)"
        text password_hash "PBKDF2 (PasswordHasher)"
        text role "viewer | operator | admin"
        timestamptz created_at
    }
    identity_audit_entries {
        bigint id PK "yalnız eklenir"
        timestamptz at
        text actor "JWT e-postası ya da denenen e-posta"
        text action "rule.create, alarm.ack, access.denied, ..."
        text target
        jsonb payload
        text correlation_id
    }
    identity_users ||..o{ identity_audit_entries : "email = actor"
```

## Tablolar ve sahipleri

| Şema | Tablo | Tür | Yazan | Not |
|---|---|---|---|---|
| `fleet` | `vehicles` | durum tablosu (CRUD) | `state` mesajı, LWT | `config_version_applied` Faz 4'te dolmaya başladı |
| `fleet` | `commands` | durum tablosu | `CommandDispatcher`, `CommandAckService`, `CommandExpiryService` | durum yalnız ileri gider (ADR-10) |
| `telemetry` | `samples` | ekleme-yalnız | MQTT `telemetry` işleyicisi | `(vehicle_id, seq)` tekilliği: tekrar gönderim zararsız |
| `telemetry` | `dropped_ranges` | ekleme-yalnız | `DataDropped` olayı | `check_integrity` "bildirilmiş düşürme"yi kayıptan ayırır |
| `missions` | `events` | olay kaydı | `MissionService`, `MissionFactService` | kaynak gerçek; `missions` okuma modeli aynı işlemde |
| `alarms` | `rules` | durum tablosu (CRUD) | `RuleService` | değişiklik + `config_state` artışı tek işlemde |
| `alarms` | `config_state` | tek satır | `EfRuleRepository` | araçlara giden `config` mesajının sürümü |
| `alarms` | `events` | olay kaydı | `AlarmFactService` (araç), `AlarmService` (onay) | `alarms` okuma modeli aynı işlemde |
| `identity` | `users` | durum tablosu | `UserSeeder` (açılışta, `.env`'den) | üç sabit kullanıcı (TD-09) |
| `identity` | `audit_entries` | ekleme-yalnız | `PostgresAuditWriter` | değişiklikler + reddedilen erişimler (FR-15) |

## Ajandaki veri deposu (SQLite, ADR-05)

Araç tarafında ortak depo; bütün üreticiler (örnekleyici, kural motoru, komut yürütücü) buraya yazar, yalnız `Uplink` okur.

```mermaid
erDiagram
    outbox {
        integer seq PK "AUTOINCREMENT"
        text kind "telemetry | event | cmd_ack"
        text payload "JSON (camelCase)"
        real created_at
        integer acked "broker PUBACK verince 1"
    }
    kv {
        text key PK "telemetry_seq, event_seq, config, rule_states"
        text value
    }
    processed_commands {
        text cmd_id PK "en çok bir kez yürütme"
        text status
        text ack
        real processed_at
    }
```

Faz 4'te `kv`'ye iki anahtar eklendi: `config` (son uygulanan kural kümesi) ve `rule_states` (kural başına koşulun başladığı an, açık alarm kimliği, son tetikleme). İkisi de olaylarla **aynı işlemde** yazılır; ajan yeniden başlayınca kural motoru kaldığı yerden sürer.
