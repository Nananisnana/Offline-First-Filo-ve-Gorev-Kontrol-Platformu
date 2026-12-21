# Tasarım ilkeleri

*Rubrik: Tasarım ilkelerine uygunluk (%15).*

Her ilke için bir kod kanıtı, mümkünse onu koruyan bir otomatik test ve dürüstçe yazılmış bir sınır verilmiştir.

| İlke | Projede kanıt | Koruyan test | Bilinen sınır / ihlal |
|---|---|---|---|
| **SRP** | Ajanda her sınıfın tek işi var: `Sampler` örnekler, `Outbox` saklar, `Uplink` gönderir, `RuleEngine` değerlendirir, `CommandExecutor` yürütür. Sunucuda her modül tek bir iş yeteneği. Rol reddi ve denetimi tek bir sonuç işleyicisinde | Kod incelemesi | `AgentRuntime` bütün bileşenleri kurar ve başlatır; bileşim kökü olduğu için kabul edildi |
| **OCP** | Yeni araç türü = yeni sınıf + registry'de bir satır. Yeni komut = yeni `Command` sınıfı. Yeni senkron akışı = sahibi modülde yeni `ISyncSource`/`ISyncSink` (`rules` akışı Sync modülüne dokunmadan eklendi). Yeni görev durumu = yeni `MissionState` sınıfı | ReplayAdapter commit'i: çekirdekte 0 dosya | Yeni telemetri metriği tablo, şema ve panel değişikliği ister (sütunlar bilinçli olarak açık) |
| **LSP** | `TelemetrySource` gerçeklemelerinin hepsi aynı sözleşme testlerini geçer. Hiçbir gerçekleme "desteklenmiyor" fırlatmaz | `tests/adapters/test_contract.py` (registry'deki her ada parametrik) | — |
| **ISP** | Araç arayüzü üçe bölündü: `TelemetrySource`, `MissionExecutor`, `SafeActionExecutor`. `ReplayAdapter` yalnız ilkini gerçekler. `Contracts` arayüzleri 1-3 metotlu | Sözleşme testleri arayüz başına ayrı | — |
| **DIP** | Application katmanı `IMqttPublisher`, `ILivePush`, `IClock`, repository arayüzlerine bağımlı; gerçeklemeler Infrastructure ve Host'ta. Sync modülü yalnız `ISyncSource`/`ISyncSink`/`ISyncTransport` soyutlamalarını bilir. Ajanda çekirdek `ports.py`'ye bağımlı | A2, A3; import-linter P1 | — |
| **DRY** | `PostgresEventStore` bir kez yazıldı, iki modül kullanır. Mesaj şemalarının tek kaynağı pydantic modelleri: JSON Schema'ya aktarılır, .NET testi sunucunun mesajlarını bu şemalarla doğrular | `MessageSchemaTests`, `test_schemas_export.py` | Mesaj sınıfları Python ve C#'ta iki kez tanımlı (iki dil); şema testi ayrışmayı yakalar. Kural sözcükleri üç yerde (TD-21) |
| **KISS** | Tek süreç, tek veritabanı sunucusu, 60 satırlık olay yolu, okuma modeli aynı işlemde güncellenir, düz PostgreSQL tabloları. Senkron tek yönlü ve tek protokollü | — | Event sourcing CRUD'dan karmaşık; yalnız iki modülde ve gerekçesi (tekrar oynatma, zaman çizelgesi) ADR-04'te |
| **YAGNI** | Alınmayanlar listesi (aşağıda) | — | Senkron modülü ana senaryo için şart değil; iki mimariyi göstermek için alındı, kapsamı daraltıldı |
| **Low coupling** | Modüller birbirine referans vermez; yalnız `Contracts` arayüzleri ve olaylar. Modül başına veritabanı şeması. Modüller arası ilişki kimlik değeriyle | Derleme + A1, A4, A5 | `SharedKernel` ve `Contracts` herkesin bağımlı olduğu iki nokta; küçük tutuldu |
| **High cohesion** | Bir iş yeteneğinin controller'ı, iş mantığı, alan sınıfları, tabloları, göç betikleri ve senkron akışı aynı modülde | — | — |

## LSP ve ISP: bir tasarım düzeltmesinin hikâyesi

Planın ilk sürümünde ajanda tek bir `VehicleAdapter` arayüzü vardı: telemetri okuma, görev yükleme ve güvenli eylem aynı arayüzdeydi. Görev yürütemeyen bir araç bu metotlarda `NotSupportedError` fırlatacaktı. Bu iki ilkeyi birden bozar:

- **LSP.** `VehicleAdapter` bekleyen kod, her alt türün her metodu yürütebileceğini varsayar. İstisna fırlatan bir alt tür bu sözleşmeyi bozar ve çekirdek her çağrıda istisna beklemek zorunda kalır.
- **ISP.** Kayıt oynatıcı hiç kullanmayacağı metotları gerçeklemek zorunda kalır.

Arayüz uygulamadan önce üçe bölündü (ADR-08). Kazanç Faz 5'te kendiliğinden göründü:

- Yetenek listesi aracın gerçeklediği arayüzlerden türer (`rep-01` için `["telemetry"]`).
- Komut yürütücü `isinstance` denetimiyle desteklenmeyen komutu çalıştırmadan reddeder (`rejected/unsupported`).
- Sunucu, yeteneği olmayan araca görev atamayı 409 ile durdurur.

Bunların hiçbiri Faz 5'te yazılmadı; hepsi Faz 0-3 koduydu.

## Otomatik mimari testleri

İlkelerin bir kısmı belge değil, testtir. Her itmede CI'da koşar.

**.NET — NetArchTest** (`tests/FleetControl.Tests/Architecture/ModuleBoundaryTests.cs`):

| Kural | İfade |
|---|---|
| A1 | Hiçbir `FleetControl.Modules.X` tipi başka bir `FleetControl.Modules.Y` ad alanına bağımlı değildir |
| A2 | `*.Domain` tipleri EF Core, ASP.NET Core, MQTTnet, Npgsql ve `*.Infrastructure`'a bağımlı değildir |
| A3 | `*.Controllers` tipleri `*.Infrastructure`'a bağımlı değildir |
| A4 | `*.Domain` ve `*.Infrastructure` tiplerinin hepsi `internal`'dır |
| A5 | `FleetControl.Contracts` yalnız `SharedKernel`'e bağımlıdır |

**Python — import-linter** (`agent/.importlinter`):

| Kural | İfade |
|---|---|
| P1 | Çekirdek modüller (`runtime`, `sampler`, `uplink`, `outbox`, `rules`, `commands`, `config_sync`) somut adaptörleri import edemez; yalnız `adapters.registry` eder |
| P2 | `adapters.*` modülleri `uplink`, `outbox`, `runtime`'ı import edemez |
| P3 | `ports` ve `models` hiçbir iç modülü import etmez |

**Diyagram denetimi.** `tools/check_diagrams.py` UML sınıf diyagramlarını koda karşı denetler (Bölüm 4).

## İhlal kanıtı (NFR-5)

Modül sınırını iki katman korur. Bunu göstermek için ana dala birleştirilmeyen iki dal vardır:

1. **`demo/boundary-violation`.** Tek satırlık bir değişiklikle Missions, Fleet'in iç `FleetDbContext`'ini kullanmaya çalışır. Sonuç derleme hatası **CS0234**: modüller birbirine proje referansı vermediği için tip görünmez.
2. **`demo/boundary-violation-archtest`.** "Proje referansı ekleyen geliştirici" senaryosudur. Derleyici, referans eklenerek susturulur; Missions, Contracts yerine Fleet'in `IFleetQueries`'ini kullanır. Derleme yeşildir, ama mimari test **A1 kırmızıdır** ve ihlal eden tipi adıyla gösterir (`MissionService`).

![Şekil 5.1 — Birinci katman: derleyici (CS0234)](../measurements/faz5-ihlal-derleme.png){width=88%}

![Şekil 5.2 — İkinci katman: mimari test A1 ihlali adıyla gösteriyor](../measurements/faz5-ihlal-mimari-test.png){width=88%}

## Bilinen ihlaller ve en az beğenilen kısımlar

| Nerede | Ne | Neden kabul edildi |
|---|---|---|
| `AgentRuntime` | Bütün bileşenleri kurar, bağlar, başlatır (SRP sınırı) | Bileşim kökü; başka bir sınıfta olsa da bir yerde olacaktı |
| Mesaj sınıfları | Python ve C#'ta iki kez tanımlı (DRY) | İki dil; şema testi ayrışmayı yakalıyor (TD-08) |
| Kural sözcükleri | Ajan, sunucu ve panelde üç kopya; panel kopyası denetlenmiyor | Panel yalnız seçenek gösterir, doğrulama sunucuda (TD-21) |
| Veri erişimi | Çoğu yerde EF Core; toplu yazım, olay deposu ve senkron akışlarında ham Npgsql | Toplu `unnest` ekleme ve `ON CONFLICT` EF Core'da verimsiz; bilinçli, sınıf düzeyinde sınırlı |
| Denetim kaydı | Komut satırıyla aynı veritabanı işleminde değil | Ortak işlem modül sınırını delerdi (TD-14) |
| Süreç içi olaylar | Kalıcı değil; işleyici hatası olayı kaçırabilir | Kaynak gerçekler kalıcı; panel yeniden sorgulayarak toparlanır (TD-03) |

## YAGNI: bilerek alınmayanlar

| Alınmayan | Neden şimdi gereksiz | Ne olursa eklenir |
|---|---|---|
| Mikroservis, Kafka, Kubernetes | Tek makine, tek kişi | Çok ekip ya da bağımsız ölçekleme ihtiyacı |
| TimescaleDB | 4 araç × 5 Hz düz tabloda sorunsuz | Saklama süresi ve veri hacmi sorgu süresini bozarsa |
| Prometheus + Grafana | Ölçüm tek sorgudan çıkıyor (`check_integrity.py`) | Sürekli işletim |
| Olay kaydında anlık görüntü (snapshot), saga | Görev başına onlarca olay | Akış başına binlerce olay |
| Çift yönlü senkron, çakışma çözümü | Bulut salt okunur | Bulutta düzenleme ihtiyacı |
| Gerçek donanım adaptörleri | Donanım yok | Donanım gelince yeni adaptör sınıfı (çekirdek değişmez) |
| E-posta ve webhook bildirimi | Alarm panelde görünüyor | Nöbetçi operatör senaryosu |
| TLS | Tek makinede demo | İlk gerçek ağ kullanımı |
| Kullanıcı yönetimi ekranı, cihaz kayıt ucu | Üç kullanıcı ve dört araç tohum veriyle gelir | Çok kullanıcılı kullanım |
