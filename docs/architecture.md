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
  SK["FleetControl.SharedKernel<br/>(IModule, IEventBus, IMqttPublisher, ILivePush, IClock, SqlMigrator)"]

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
  RE["RuleEngine (Faz 4)"] -. add_event .-> OB
  CE["CommandExecutor (Faz 3)"] -. add_cmd_ack .-> OB
  OB -->|"next_batch: önce olaylar, sonra ≤200 telemetri"| DR["Drainer<br/>(≤4 onaysız mesaj)"]
  DR --> UP["Uplink<br/>MQTT 5, clean_start=false, LWT"]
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
