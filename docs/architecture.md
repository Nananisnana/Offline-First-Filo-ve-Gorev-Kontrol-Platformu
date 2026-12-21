# Mimari (rapor kaynağı)

Bu dosya raporun mimari bölümlerinin kaynağıdır ve her fazda büyür. Kararların gerekçeleri `adr/` altındadır.

## Bileşen diyagramı: kontrol düzlemi

Oklar **izin verilen** bağımlılıklardır; aynı zamanda otomatik mimari testlerin kurallarıdır (plan 5.2).

```mermaid
flowchart TB
  Host["FleetControl.Host<br/>(bileşim kökü: DI, MVC, SignalR, MQTT, sağlık)"]
  subgraph Modules["Modüller (birbirine referans veremez — A1)"]
    direction LR
    Fleet["Fleet<br/>şema fleet"]
    Telemetry["Telemetry<br/>şema telemetry"]
    Missions["Missions<br/>şema missions"]
    Alarms["Alarms<br/>şema alarms"]
    Identity["Identity<br/>şema identity"]
    Sync["Sync<br/>şema sync"]
  end
  Contracts["FleetControl.Contracts<br/>(Facade arayüzleri, DTO'lar, entegrasyon olayları)"]
  SK["FleetControl.SharedKernel<br/>(IModule, IEventBus, IMqttPublisher, ILivePush, IClock, SqlMigrator,<br/>AggregateRoot, IEventStore + PostgresEventStore)"]

  Host --> Modules
  Host --> Contracts
  Host --> SK
  Modules --> Contracts
  Modules --> SK
  Contracts -->|"yalnız bu (A5)"| SK
```

**Modül içi katmanlar** (her modülde aynı; ADR-02):

```mermaid
flowchart LR
  C["Controllers<br/>(MVC Controller)"] --> A["Application<br/>(kullanım senaryoları, repository arayüzleri)"]
  A --> D["Domain<br/>(alan sınıfları, durumlar)"]
  I["Infrastructure<br/>(DbContext, repository gerçeklemeleri, MQTT işleyicileri)"] --> A
  I --> D
  C -.->|"yasak (A3)"| I
  D -.->|"yasak (A2): EF Core, ASP.NET Core, MQTTnet, Npgsql, Infrastructure"| X["çerçeve"]
```

## Ajan içi yapı: veri merkezli (ADR-05)

Bileşenler birbirini çağırmaz; ortak kalıcı depo (SQLite outbox) etrafında toplanır. Yalnız `Uplink` okur.

```mermaid
flowchart LR
  SRC["TelemetrySource<br/>(SimAdapter, ileride ReplayAdapter)"] --> SM[Sampler]
  SM -->|add_sample| OB[("Outbox<br/>SQLite, WAL<br/>outbox · kv · processed_commands")]
  SM -->|on_sample| RR["RuleRunner → RuleEngine (Faz 4)"]
  RR -->|"add_events + kv(rule_states)"| OB
  CS["ConfigSync (Faz 4)"] -->|"kv(config, rule_states)"| OB
  CE["CommandExecutor (Faz 3)"] -. add_cmd_ack .-> OB
  OB -->|"next_batch: önce olaylar, sonra ≤200 telemetri"| DR["Drainer<br/>(≤4 onaysız mesaj)"]
  DR --> UP["Uplink<br/>MQTT 5, clean_start=false, LWT"]
  UP -->|"fleet/{id}/config"| CS
  UP -->|PUBACK → mark_acked| OB
  UP <--> BR[(Mosquitto)]
```

## Canlı yol: sunucudan panele

```mermaid
flowchart LR
  TW["Telemetry<br/>TelemetryWriterService"] -->|"VehicleTick (araç başına son örnek)"| LP
  BUS["IEventBus"] -->|VehiclePresenceChanged| LEF["Host/Live<br/>LiveEventForwarder (Observer)"]
  LEF --> LP["ILivePush<br/>(SharedKernel)"]
  LP -.gerçekleme.-> SRP["SignalRLivePush<br/>(Adapter: IHubContext → ILivePush)"]
  SRP --> HUB["FleetHub /hubs/fleet<br/>gruplar: fleet, vehicle:{id}"]
  HUB --> PN["Panel: useFleetHub → zustand"]
```

Modüller SignalR'ı bilmez: Telemetry yalnız `ILivePush` arayüzünü görür, Fleet yalnız olay yayınlar. Panel bağlantısı koparsa kendiliğinden yeniden bağlanır, abonelikleri yeniler ve araç listesini REST'ten tazeler.

## Görevler: olay kaydı ve State deseni (Faz 3, ADR-04)

Görevin gerçek kaynağı `missions.events` akışıdır; `missions.missions` ondan türetilen okuma modelidir ve ekleme ile **aynı veritabanı işleminde** güncellenir.

```mermaid
flowchart LR
  OP["Operatör<br/>POST /api/missions/…"] --> MS["MissionService<br/>(Application)"]
  MS -->|"Mission.Request… → State.EnsureCan…<br/>izin yoksa 409"| AGG["Mission (aggregate)<br/>+ MissionState (State deseni)"]
  MS -->|"AppendAsync(expectedVersion)"| ES[("missions.events")]
  MS -->|"mission.* komutu"| CD["ICommandDispatcher<br/>(Fleet, Contracts arayüzü)"]
  VH["Araç: fleet/{id}/events"] --> MH["MissionEventsMqttHandler"] --> FS["MissionFactService"]
  FS -->|"AppendFactAsync(event_id)<br/>tekrar → atlanır"| ES
  ES -->|"aynı işlem"| PR["MissionProjector<br/>(akışı baştan kurar)"] --> RM[("missions.missions")]
  MS & FS -->|"MissionStateChanged"| BUS["IEventBus"] --> LV["LiveEventForwarder → SignalR fleet grubu"]
  RM --> Q["MissionQueries<br/>GET list / detail / replay"]
```

- **State deseni** (CD-3: [`diagrams/cd3-mission-state.svg`](diagrams/cd3-mission-state.svg), durum diyagramı [`diagrams/cd3-mission-state-machine.svg`](diagrams/cd3-mission-state-machine.svg)): `MissionState` soyut sınıfı ve 8 somut durum. Her durum iki soruya cevap verir: operatör isteği yapılabilir mi (`EnsureCan…`), gelen olay hangi duruma götürür (`Next`). Varsayılan "izin yok"; durum yalnız kendi izin verdiğini geçersiz kılar.
- **Sunucu kararı ile araç olgusu ayrımı:** `assign`, Draft/Assigned'da `abort` sunucuda olay olarak kaydedilir (beklenen sürümle). `start/pause/resume` ve yürüyen görevde `abort` yalnız **komut** gönderir; durum, araç `MissionStarted`/`MissionPaused`/... olgusunu bildirince değişir. Böylece sunucu "başladı" sanırken araç başlamamış olamaz.
- **Modüller arası:** Missions, Fleet'e yalnız `Contracts`'taki `ICommandDispatcher` ve `IVehicleDirectory` üzerinden ulaşır (A1).

## Komut yolu (Faz 3, ADR-10)

Ayrıntı: [`diagrams/seq-komut.md`](diagrams/seq-komut.md). Özet: sunucuda `pending → sent`, ajanda `duplicate → expired → rejected → unsupported → accepted → executed | failed` denetim zinciri; `accepted` yürütmeden önce ve tekrar kaydıyla aynı işlemde yazılır (en çok bir kez yürütme). Sunucu 5 sn'de bir süresi dolanları `expired` yapar.

**Ajanda Command deseni** (CD-2'nin parçası, Faz 5'te çizilecek): `Command` soyut sınıfı ← 8 somut komut; `CommandFactory` `type` metninden sınıfı seçer; `CommandExecutor` denetler ve yürütür. Araç tarafındaki görev olayları adaptörün `events` kuyruğundan `EventPump` ile outbox'a akar (veri merkezli yapı, ADR-05).

## Kurallar ve alarmlar (Faz 4, ADR-09)

Kuralın sahibi sunucu (tanım, doğrulama, sürüm, denetim), uygulayıcısı araç. Alarm araçta oluşur; outbox üzerinden, bağlantı kesik olsa bile kaybolmadan ve **oluştuğu anın zaman damgasıyla** sunucuya gelir.

```mermaid
flowchart LR
  OP["Operatör<br/>POST/PUT/DELETE /api/rules"] --> RS["RuleService<br/>(FluentValidation → 400)"]
  RS -->|"kaydet + config_version++<br/>tek işlem"| RT[("alarms.rules<br/>alarms.config_state")]
  RS -->|"rule.*"| AU[("identity.audit_entries")]
  RS -->|"RequestAll()"| CP["ConfigPublisherService<br/>(kanal; hata → 5 sn sonra)"]
  CP -->|"kalıcı, QoS 1<br/>fleet/{id}/config"| BR["Mosquitto"]
  BR --> CS["Ajan: ConfigSync<br/>sürüm aynıysa atla"]
  CS -->|"load(rules)"| EN["RuleEngine<br/>(saf evaluate)"]
  CS -->|"config, rule_states<br/>+ rule_removed olayları"| OB[("Outbox (SQLite)<br/>outbox + kv")]
  SM["Sampler"] -->|"on_sample"| RR["RuleRunner"] --> EN
  RR -->|"AlarmRaised/Cleared + rule_states<br/>tek işlem"| OB
  RR -->|"safe_action"| VH["SafeActionExecutor<br/>(adaptör)"]
  OB -->|"bağlantı varken boşaltılır"| BR
  BR -->|"fleet/{id}/events"| AH["AlarmEventsMqttHandler"] --> FS["AlarmFactService<br/>(başka aracın alarmı → atla)"]
  FS -->|"AppendFactAsync(event_id)"| AE[("alarms.events")]
  AE -->|"aynı işlem"| PJ["AlarmProjector"] --> AR[("alarms.alarms<br/>raised_at = araçtaki an<br/>received_at = recorded_at")]
  OP2["Operatör<br/>POST /api/alarms/{id}/ack"] --> AS["AlarmService<br/>(beklenen sürüm; Raised değilse 409)"] --> AE
  FS & AS -->|"AlarmRaised/Cleared/Acknowledged"| BUS["IEventBus"] --> LV["LiveEventForwarder → SignalR → panel /alarms"]
```

- **Ajan tarafı veri merkezli kalır (ADR-05):** kural motoru ağı tanımaz; olaylarını outbox'a yazar. `config` ve kural durumu (`rule_states`) da aynı SQLite deposunda (`kv`); ajan yeniden başlayınca açık alarm ve bekleme süresi kaldığı yerden sürer.
- **Sürüm geri bildirimi:** ajan `config`'i uygulayınca `state.configVersionApplied`'ı yayınlar; `fleet.vehicles.config_version_applied` panelde araç başına "sürüm N uygulandı" olarak görünür.
- **Alarm yaşam döngüsü:** `raised → acknowledged` (sunucu kararı, operatör) ve `raised|acknowledged → cleared` (araç olgusu: `condition_cleared` ya da `rule_removed`). Araç olgusu reddedilmez; uymayan olgu kayda girer, durumu değiştirmez (Faz 3'teki görev kuralıyla aynı).

## Kimlik ve yetki (Faz 4, ADR-11)

| Katman | Kimlik | Yetki | İz |
|---|---|---|---|
| Araç ↔ broker | Araç başına Mosquitto kullanıcısı (`vehicleId`) | ACL: yalnız `fleet/%u/...`; kontrol düzlemi kimliği konudan alır | broker yanıtı ve günlüğü (TD-17) |
| Panel/istemci ↔ REST, SignalR | `POST /api/auth/login` → HS256 JWT (`sub`, `email`, `role`; 8 sa) | politikalar `viewer` ⊂ `operator` ⊂ `admin`; varsayılan en az `viewer` | `auth.login`, `auth.login_failed`, `access.denied` (tek sonuç işleyicisi) |
| Saha → bulut senkron | `X-Api-Key` (Faz 6) | anahtar listesi, sabit zamanlı karşılaştırma | `sync.rejected` |

- Değişiklik uçları (`operator`): görev oluştur/ata/başlat/duraklat/sürdür/iptal, araç komutu, kural oluştur/güncelle/sil, alarm onayı. Yalnız yönetici: `GET /api/audit`. Anonim: sağlık, sistem bilgisi, giriş.
- Denetim kaydındaki aktör her zaman jetondaki e-posta (`ICurrentUser`); istemcinin gönderdiği bir alan değildir.
- Panel jetonu `localStorage`'da tutar (TD-07); 401'de oturumu siler. Rol yalnız arayüzü sadeleştirir.

Veri modeli: [`diagrams/er.md`](diagrams/er.md).

## İkinci araç türü (Faz 5, ADR-08)

`ReplayAdapter` yalnız `TelemetrySource`'u gerçekler. Yetenek listesi gerçeklenen arayüzlerden türediği için `rep-01` kendini `["telemetry"]` olarak bildirir; bundan sonrası mevcut koddur:

```mermaid
flowchart LR
  REG["AdapterRegistry<br/>ADAPTER=replay"] --> RA[ReplayAdapter]
  RA -. "isinstance" .-> CAP["capabilities = [telemetry]"]
  CAP --> ST["state mesajı"] --> FL["Fleet: vehicles.capabilities"]
  FL --> AS{"Görev ataması"}
  AS -- "mission yok" --> C409["409 Araç görev yürütemez"]
  OP["Operatör: vehicle.surface"] --> CMD["fleet/rep-01/cmd"] --> EX["CommandExecutor<br/>isinstance(vehicle, requires)"]
  EX -- "SafeActionExecutor değil" --> ACK["cmd-ack: rejected / unsupported"]
```

Değişen dosyalar yalnız `adapters/`, `sim/recordings/`, compose ve testler (NFR-2). Sınıf yapısı: [CD-2](diagrams/cd2-agent.svg).

Modül sınırının iki savunma hattı (NFR-5): (1) modüller birbirine proje referansı vermez, iç tipe erişen kod derlenmez; (2) referans eklenirse NetArchTest A1 bağımlılığı IL'de bulur ve test kırmızıya döner. İki hat için birer demo dalı var (`demo/boundary-violation`, `demo/boundary-violation-archtest`).

## Saha → bulut senkronu (Faz 6, ADR-07)

Aynı kontrol düzlemi kodu iki modda çalışır. Saha (`MODE=field`) her şeyi yapar ve buluta bağımlı değildir; bulut (`MODE=cloud`) MQTT'siz, salt okunur bir kopyadır ve yalnız sahadan gelen toplu kayıtları kabul eder. Dağıtım: [`diagrams/dep-saha-bulut.svg`](diagrams/dep-saha-bulut.svg); bir turun ayrıntısı: [`diagrams/seq-senkron.md`](diagrams/seq-senkron.md).

```mermaid
flowchart LR
  subgraph SAHA["Saha (MODE=field)"]
    direction TB
    FLT["Fleet<br/>VehiclesSyncStream"]
    TEL["Telemetry<br/>TelemetrySyncStream"]
    MIS["Missions<br/>MissionEventsSyncStream"]
    ALM["Alarms<br/>AlarmEventsSyncStream<br/>RulesSyncStream"]
    SW["Sync: SyncWorker<br/>(imleç: sync.cursors)"]
    FLT & TEL & MIS & ALM -- "ISyncSource" --> SW
  end
  subgraph BULUT["Bulut (MODE=cloud, salt okunur)"]
    direction TB
    SC["Sync: SyncController<br/>POST /api/sync/batches"]
    SNK["aynı sınıflar<br/>ISyncSink"]
    RM["okuma modelleri<br/>(projeksiyon aynı işlemde)"]
    SC --> SNK --> RM
    SC -- "SyncBatchApplied" --> HUB["SignalR → bulut paneli"]
  end
  SW -- "HTTP + X-Api-Key<br/>en az bir kez" --> SC
```

- **Sync modülü akışları bilmez:** her modül kendi tablosunun kaynağını ve alıcısını (`ISyncSource` + `ISyncSink`, `Contracts/Sync`) kaydeder. `rules` akışı Faz 6'da Sync modülüne dokunmadan eklendi (OCP).
- **İki tür akış:** imleçli (`telemetry`: `ingest_seq`, olay kayıtları: `global_seq`) ve anlık görüntü (`vehicles`: içerik parmak izi, `rules`: `config_version`).
- **Yinelemeye dayanıklı alıcı:** `(vehicle_id, seq)` ve `event_id` tekilliği; imleç yalnız 2xx yanıtta ilerler. Yeniden gönderim her zaman güvenli.
- **Kararlılık penceresi:** son 3 sn'de başlamış işlemlerin satırları bu tura alınmaz; işlemler farklı sırada onaylandığında imleç henüz görünmeyen satırın önüne geçmez.
- **Salt okunur bulut:** Host'taki `CloudReadOnlyFilter` GET dışındaki istekleri 409 ile reddeder; istisnalar `[AllowOnCloud]` ile işaretli (giriş, senkron toplusu). Panel modu `/api/system/info`'dan okur ve değişiklik düğmelerini gizler.

## Mesaj sözleşmesi

Şemaların tek kaynağı ajandaki pydantic modelleri (`fleet_agent/models.py`). `python -m fleet_agent.schemas.export` → [`schemas/`](schemas/) (konu başına bir JSON Schema dosyası, `$ref`'siz, kendi içinde yeterli). İki test ayrışmayı yakalar:

- Ajan: `tests/test_schemas_export.py`, dosyalar modellerle güncel değilse kırılır.
- .NET: `Contract/MessageSchemaTests.cs`, sunucunun ürettiği `cmd` ve `config` mesajlarını ve okuduğu dört mesajın (.NET kayıt tiplerinin) serileştirilmiş halini şemalarla doğrular. Bir alan adı iki dilde farklılaşırsa zorunlu alan eksik çıkar (TD-08'in güvencesi).

## Otomatik mimari kurallar

| Kural | İfade | Nerede |
|---|---|---|
| A1 | Bir modül başka bir modüle bağımlı değildir | `control-plane/tests/FleetControl.Tests/Architecture/ModuleBoundaryTests.cs` |
| A2 | `*.Domain` → EF Core, ASP.NET Core, MQTTnet, Npgsql, `*.Infrastructure` yasak | aynı |
| A3 | `*.Controllers` → `*.Infrastructure` yasak | aynı |
| A4 | `*.Domain` ve `*.Infrastructure` tipleri `internal` | aynı |
| A5 | `Contracts` yalnız `SharedKernel`'e bağımlı | aynı |
| P1 | Ajan çekirdeği `adapters` altında yalnız `adapters.registry`'yi import edebilir | `agent/.importlinter` |
| P2 | `adapters.*` → `uplink`, `outbox`, `runtime` yasak | aynı |
| P3 | `models` hiçbir iç modülü, `ports` yalnız `models`'i import eder | aynı |

Kuralların boşa çalışmadığı iki yolla gösterilir: (1) testlerdeki pozitif kontroller (Host'un modüllere bağımlı olduğu doğrulanır); (2) Faz 0'da bilinçli ihlallerle denendi: `Fleet.Domain` içine public ve Npgsql'e bağımlı bir sınıf eklenince A2 ve A4 kırıldı; `sampler`'a `adapters.sim` importu eklenince P1, `adapters.sim.model`'e `outbox` importu eklenince P2 kırıldı.

**P1 notu:** Plandaki ifade "çekirdek `adapters.sim` ve `adapters.replay`'i import edemez" idi. import-linter var olmayan bir modülü (`adapters.replay` Faz 5'te gelecek) kurala yazmaya izin vermediği için kural genelleştirildi: `adapters` altındaki **her** modül yasak, tek istisna `adapters.registry`. Bu hem bugün çalışır hem de yeni bir adaptör eklendiğinde `.importlinter`'ı değiştirmeyi gerektirmez (NFR-2).

**P3 notu:** `ports.py`'deki arayüzler `models.py`'deki veri tiplerini (`TelemetrySample`, `MissionSpec` ...) kullanmak zorundadır. Bu yüzden ikisi birlikte "çekirdek" sayılır: `models` hiçbir iç modülü, `ports` yalnız `models`'i import eder.
