# Savunma notları ve soru bankası

Her fazın sonunda güncellenir. Nisa her fazın sonunda o fazın kodunu okur ve soruları kendi cümleleriyle cevaplar; savunmada sorulacak olan kod hakimiyetidir.

## Soru bankası

1. Neden mikroservis değil? Hangi koşulda mikroservise geçerdin?
2. Bu bir monolitse "modül" ne demek; sınırı ne koruyor?
3. MVC'de View nerede? Bu gerçekten MVC mi?
4. Olay tabanlı mimarinin bedeli ne? (Sıra, tekrar, hata ayıklama)
5. Event sourcing neden yalnız iki modülde? CRUD ile ne kaybederdin?
6. State desenini enum + switch yerine neden kullandın?
7. Strategy ile Adapter arasındaki fark ne; `SimAdapter` hangisi?
8. `VehicleAdapter`'ı neden üçe böldün? (LSP ve ISP)
9. YAGNI'ye rağmen senkron modülü neden var?
10. "Sıfır kayıp" ne zaman geçerli değil?
11. Aynı mesaj iki kez gelirse ne olur?
12. Gerçek bir araç gelse neyi değiştirirdin, neyi değiştirmezdin?
13. Kodun hangi kısmını en az beğeniyorsun? (Bilinen ihlaller)

## Faz 0 — Hazırlık (21 Aralık 2026)

**Ne yaptık**

- Monorepo düzeni (plan 6.1), `.gitattributes` ile LF satır sonları (Windows + Docker Desktop riski).
- .NET 10 çözümü: Host, SharedKernel, Contracts, 6 boş modül, Tests (10 proje). Referans kuralları derleyici düzeyinde: modüllerin ortak ayarları `src/Modules/Directory.Build.props` içinde; bir modül yalnız SharedKernel ve Contracts'ı görür.
- SharedKernel: `IModule`, `IEventBus` + `InProcessEventBus`, `IMqttPublisher`, `IMqttInboundHandler`, `ILivePush`, `IClock`, `SqlMigrator` (DbUp), `InstanceOptions` (MODE=field|cloud).
- Contracts: plan 6.2'deki Facade arayüzleri ve entegrasyon olayları.
- Host: modül kataloğu, modülleri açılışta yeniden denemeli başlatma, `/health/live`, `/health/ready`, `/api/system/info`, Serilog JSON + `correlationId`, Swagger.
- Testler: A1-A5 (NetArchTest) + pozitif kontroller, olay yolu birim testleri, Testcontainers ile açılış entegrasyon testi.
- Ajan: paket iskeleti, `ports.py` (üç küçük arayüz + `capabilities_of`), `models.py` (MQTT mesaj şemaları v1), `.importlinter` (P1-P3), ruff + mypy strict.
- Panel: Next.js 16 iskeleti (`output: 'standalone'`), Dockerfile.
- Compose: Mosquitto (parola dosyası açılışta `MQTT_USERS`'tan üretilir, ACL) + PostgreSQL 17, sağlık denetimleri.
- CI: agent, control-plane, panel işleri.

**Neden böyle**

- *Olay yolu neden 60 satır?* MediatR ticari lisansa geçti; ihtiyacımız yalnız "yayınla, işleyicileri sırayla çağır, hatayı yut". Her yayın kendi DI kapsamında, çünkü arka plan servisleri (singleton) de olay yayınlayacak ve işleyiciler scoped `DbContext` kullanacak.
- *İşleyici hatası neden yutuluyor?* Bir dinleyicinin arızası (ör. panele itme) yayınlayanı (ör. telemetri yazımı) durdurmamalı. Bedeli: olay kaçabilir (TD-03); kaynak gerçekler veritabanında kalıcıdır.
- *Neden `IClock`?* Komut süresi ve çevrimdışı tespiti zamana bağlı; testte saat elle ilerletilir.
- *Neden şema adı = modül adı?* Her modül yalnız kendi şemasına erişir, şemalar arası yabancı anahtar yok; modülü ayırmak gerekirse tabloları da ayrılır.
- *ACL denemesi:* `veh-02` kimliğiyle `fleet/veh-01/telemetry`'ye yazmak broker tarafından "135 Not authorized" ile reddedildi; yanlış parola bağlantıyı reddetti (NFR-3'ün ilk iki vakası elle görüldü).

**Sorulabilecekler**

- *Modüller birbirine referans veremiyorsa Missions araca nasıl komut gönderecek?* Contracts'taki `ICommandDispatcher` (Facade) üzerinden; gerçeklemesi Fleet'te, kaydı DI'da. Missions yalnız arayüzü görür.
- *Mimari testler boş modüllerde neyi test ediyor?* Bugün kuralların "kurulu" olduğunu; kod geldikçe her yeni tip otomatik denetlenir. Kuralların çalıştığı bilinçli ihlalle gösterildi (architecture.md).

## Faz 1 — Yürüyen iskelet (21 Aralık 2026)

**Ne yaptık**

- Ajan: `SimAdapter` (fizik modeli: dönüş hızı, seyir hızı, derinlik, batarya `k_idle + k_thrust·hız²`, yükle ısınma, tohumlanabilir gürültü), senaryo dosyaları (`pool_basic`, `low_battery` + `battery_fast_drain` hatası), `AdapterRegistry` (Factory), `Sampler`, `Uplink` (MQTT 5, kalıcı oturum, LWT, üstel bekleme 1→60 sn), geçici `DirectPublisher`.
- Kontrol düzlemi: `MqttIngestService` (kendi yeniden bağlanma döngüsü 1→30 sn), `MqttPublisher` (Adapter), MQTT sağlık denetimi.
- Telemetry modülü: sınırlı kanal (50.000) → 250 ms / 1.000 satırlık toplu `INSERT ... unnest ... ON CONFLICT DO NOTHING` → `TelemetryStored` olayı; pencere sorgusu (ham ya da `date_bin` ile kovalı) ve son örnek.
- Fleet modülü: `Vehicle` alan sınıfı, ilk `state` mesajında otomatik kayıt, LWT ile çevrimdışı, `VehicleRegistered` / `VehiclePresenceChanged` olayları; `TelemetryStored`'u dinleyerek son görülme zamanı (Observer).
- Controller'lar: `VehiclesController`, `TelemetryController`.
- Panel: sahte `/login`, `/fleet` (araç kartları + havuz planı SVG), 1-2 sn'lik yoklama.
- Compose: kontrol düzlemi, panel, 3 simüle araç.
- Testler: ajan 31, .NET 66 (birim + mimari + entegrasyon). Entegrasyon testi: 100 örnek → 100 satır; aynı mesajlar tekrar → hâlâ 100.

**Bitti ölçütü:** `docker compose up` → 3 araç panelde batarya ve derinlikle görünüyor; `SELECT count(*)` artıyor.

**Gözlemler (rapora girecek)**

- *Faz 1'in bilinçli zaafı:* ajan MQTT'ye bağlanmadan önceki ilk örnek (seq 1) kayboldu: veritabanında `max(seq) - count(*) = 1`. `DirectPublisher` bağlantı yoksa örneği atar. Faz 2'deki SQLite outbox tam olarak bu boşluğu kapatır.
- *Kontrol düzlemi yeniden başlatıldı* (yaklaşık 12 sn kapalı): telemetride yeni boşluk oluşmadı. Kontrol düzlemi broker'a `clean_start=false` + oturum süresiyle bağlandığı için kapalıyken gelen QoS 1 mesajlar broker'da bekledi.

**Neden böyle**

- *Araç kimliği neden konudan alınıyor?* Broker ACL'i bir aracın yalnız kendi konusuna yazabileceğini garanti eder; yükteki `vehicleId` bu garantiyi taşımaz. Uyuşmazlık reddedilir.
- *Telemetri neden olay yoluna girmiyor?* Olay yolu sıralı çalışır; saniyede yüzlerce örnek işleyicileri kilitlerdi. Olay yoluna yalnız tur başına özet (`TelemetryStored`) girer.
- *Kanal neden sınırlı ve "dolunca bekle"?* Veritabanı yavaşlarsa bellek sınırsız büyümesin. Dolunca MQTT işleyicisi bekler → PUBACK gecikir → mesajlar broker kuyruğunda birikir (geri basınç). Yazıcı veritabanı hatasında turu düşürmez, yeniden dener.
- *Neden `unnest` ile tek INSERT?* 1.000 satır tek gidiş-dönüşte; `ON CONFLICT DO NOTHING` tekrarları atlar ve dönen satır sayısı "kaç yeni satır" bilgisini verir.
- *LWT neden çevrimdışı mesajında meta veriyi ezmiyor?* LWT yalnız `online=false` taşır; adaptör ve yetenekler boş gelir. `Vehicle.ApplyState` çevrimdışı mesajında yalnız durumu değiştirir.
- *Fizik neden okuma anında ilerliyor?* `SimAdapter.read_sample()` modeli son okumadan bu yana geçen süre kadar (0,1 sn'lik alt adımlarla) ilerletir. Saat dışarıdan verilebildiği için testler deterministik.
- *Sözleşme testleri neden registry'den parametreli?* `tests/adapters/test_contract.py` registry'deki bütün adaptörlere otomatik uygulanır. Faz 5'te `ReplayAdapter` registry'ye eklendiği anda aynı testler, hiç değişmeden onun için de koşacak (LSP + NFR-2 kanıtı).

**Ortam notu (bulut oturumu):** Konteyner derlemeleri oturum proxy'sinin CA'sını tanımadığı için imajlar, Dockerfile'lara dokunmadan CA'yı geçici olarak enjekte eden bir betikle derlendi. Docker Hub anonim istek sınırına takıldığında temel imajlar Google'ın Docker Hub aynasından (`mirror.gcr.io`) çekildi. Laptopta ve CI'da normal `docker compose up -d --build` yeterlidir.

**Sorulabilecekler**

- *Aynı örnek iki kez gelirse?* `(vehicle_id, seq)` birincil anahtarı; ikinci ekleme sessizce atlanır. Testle gösterildi.
- *Araç başka bir aracın verisini yazabilir mi?* Hayır: broker ACL'i (135 Not authorized) + sunucu konudaki kimliği kullanır.
- *Sunucu araca nasıl ulaşıyor?* Ulaşmıyor: araç broker'a bağlanır, sunucu da broker'a bağlanır (ADR-06).

## Faz 2 — Outbox + canlı + partition (21 Aralık 2026)

**Ne yaptık**

- Ajan: `Outbox` (aiosqlite, WAL; `outbox`, `kv`, `processed_commands` tabloları), kalıcı sayaçlar (`telemetry_seq`, `event_seq`), tavan + `DataDropped` olayı; `Drainer` (önce olaylar/onaylar, sonra 200'lük telemetri, en çok 4 onaysız mesaj, PUBACK → `acked`), 60 sn'de bir onaylıların silinmesi; `state` mesajında gerçek `lastSeq` ve `pendingOutbox`; geçici `DirectPublisher` silindi.
- Kontrol düzlemi: `FleetHub` (`/hubs/fleet`, gruplar `fleet` ve `vehicle:{id}`), `SignalRLivePush` (Adapter), `LiveEventForwarder` (Observer: `VehiclePresenceChanged` → panel); `VehicleTick` artık araç kimliğini taşır; `fleet/+/events` içinden `DataDropped` olayları `telemetry.dropped_ranges`'e yinelemeye dayanıklı yazılır (`event_id` birincil anahtar).
- Panel: tek SignalR bağlantısı (`useFleetHub`, hiç vazgeçmeyen yeniden bağlanma, yeniden bağlanınca abonelikleri ve listeleri tazeler), zustand ile canlı durum; `/fleet` canlı; `/vehicles/[id]`: son 10 dk batarya/derinlik/sıcaklık grafikleri (x ekseni örneğin kendi zaman damgası), çevrimdışı aralık gri bant, 5 sn'den uzun veri yokluğu çizgide boşluk.
- Araçlar: `tools/check_integrity.py` (boşluk, kopya, bildirilmiş düşürme, kayıp; araç `lastSeq` karşılaştırması), `tools/partition_test.py` (kes → çevrimdışı tespiti → bekle → bağla → boşalma → denetim → JSON).
- Compose: kontrol düzlemi sağlık denetimi (`/health/ready`); araçlar kontrol düzlemi hazır olunca başlar; `veh-01` 5 Hz.
- CI: `e2e` işi (compose + 3 araç çevrimiçi + 30 sn partition + bütünlük; ölçüm dosyası ve günlükler artefakt).
- Belgeler: ADR-05, `docs/diagrams/seq-telemetri.md`, `docs/diagrams/seq-kesinti.md`, mimari belgesine ajan içi yapı ve canlı yol.
- Testler: ajan 48 (outbox 11, drainer 6 dahil), .NET 74 (SignalR uçtan uca 3, DataDropped 2 entegrasyon testi dahil).

**Bitti ölçütü:** 5 dk'lık partition testi `lost=0 gaps=0 dups=0`; ölçüm dosyası repoda; çekirdek demo çalışıyor.

**Neden böyle**

- *Outbox neden SQLite, neden MQTT istemcisinin kendi kuyruğu değil?* İstemci kuyruğu bellekte: süreç çökünce gider, derinliği ölçülemez, yeniden bağlanırken yeni istemci nesnesi eskisinin kuyruğunu görmez. SQLite tek dosya, sunucusuz, işlem (transaction) destekli; WAL ile okuma yazmayı bloklamaz.
- *Sayaç neden ayrı `kv` tablosunda?* Onaylanan satırlar silinir; sayacı `max(seq)`'ten türetmek, kuyruk boşken yeniden başlatmada sayacı geri sardırırdı. Sayaç satır ekleme ile aynı işlemde güncellenir: "satır var ama sayaç ilerlememiş" durumu olamaz.
- *Neden en çok 4 onaysız mesaj?* Tek tek göndermek her mesajda bir gidiş-dönüş bekletir (boşaltma yavaşlar); sınırsız göndermek broker'ın istemci başına uçuştaki mesaj sınırına ve belleğe yüklenir. 4 × 200 = 800 örnek yolda.
- *Neden önce olaylar?* Alarm ve görev olayları (Faz 3-4) operatör için telemetriden önemli; 1.500 örneğin arkasında beklememeli.
- *Bağlantı kopunca yoldaki mesajlar ne olur?* Satırlar onaysız kalır; sonraki bağlantıda imleç sıfırdan başlar, yeniden gönderilir. Broker almış ama PUBACK kaybolmuşsa sunucuya iki kez gelir; `(vehicle_id, seq)` tekilliği ikinciyi atlar. "En az bir kez + tekillik = pratikte tam bir kez".
- *`asyncio.shield` neden?* Bağlantı kopunca boşaltma oturumundaki görevler iptal edilir. İptal, başlamış bir onay işlemini commit'siz bırakıyordu: aynı bağlantı kendi commit'lenmemiş güncellemesini gördüğü için satır bir daha gönderilmiyor, bekleyen sayısı hiç sıfırlanmıyordu. Birim testi (`test_iptal_edilen_onay_yarim_kalmaz`) yakaladı; korumasız sürümde başarısız olduğu doğrulandı.
- *Tavanda neden %1'lik parça?* Tavan aşılınca her yeni örnek için bir satır silip bir `DataDropped` olayı üretmek olay kuyruğunu da şişirirdi. 1.000'lik parça → 1.000 örnekte bir olay.
- *Panel çevrimdışını nereden biliyor?* Broker, aracın 1,5 × keepalive (7,5 sn) sessiz kalmasından sonra LWT'yi yayınlar → Fleet `VehiclePresenceChanged` → `LiveEventForwarder` → SignalR. Panel yoklamaz.
- *Grafikteki gri bant neyi gösterir?* Panelin aracı çevrimdışı gördüğü aralığı (sunucunun fark ettiği an). Araç o sürede örneklemeye devam eder; bağlanınca gelen eski zaman damgalı örnekler bandın içini doldurur. Bant tarayıcıda tutulur (sayfa yenilenince yalnız mevcut kesinti gösterilir); sunucuda varlık geçmişi tablosu YAGNI.
- *Telemetri neden yalnız `vehicle:{id}` grubuna?* Her istemci her aracın her örneğini almasın. Filo sayfası listelediği araçlara, araç sayfası tek araca abone olur.

**Gözlemler (rapora girecek)**

- *Soğuk başlangıç kaybı bulundu ve giderildi:* ilk temiz kurulumda her aracın ilk 1-2 örneği yoktu (`min(seq) = 2..3`). Neden: broker'da kontrol düzleminin kalıcı oturumu ilk aboneliğine kadar yok; araçlar daha önce bağlanıp yayın yaptı, broker PUBACK verdi ama mesajı kuyruklayacak abone yoktu. Ajan açısından "teslim edildi" doğru (broker onayladı), uçtan uca değil (TD-05'in bir yüzü). Çözüm: compose'da araçlar kontrol düzleminin sağlıklı olmasını bekliyor; sonrasında bütün araçlar `seq 1..N` eksiksiz. Oturum bir kez oluştuktan sonra kontrol düzlemi kapalıyken gelenler broker'da bekler (Faz 1 gözlemi).
- *Boşaltma bildirimi sürekli örneklemede hiç tetiklenmiyordu:* "kuyruk tam 0" anı, 5 Hz'de yeni örnek her 200 ms'de geldiği için gözlenemiyordu. Ölçüt "bekleyen ≤ 5" olarak değişti; testle (`test_ornekleme_surerken_de_yetisildigi_bildirilir`) korunuyor.
- *30 sn'lik deneme:* 150 beklenen, 150 saklanan, kayıp 0, boşluk 0, kopya 0; çevrimdışı tespiti 7,1-7,3 sn; yeniden bağlanma ağ döndükten 9-12 sn sonra (ajanın üstel beklemesi); boşaltma < 1 sn.
- **5 dk'lık ölçüm (NFR-1), commit `35e0161`:** [`docs/measurements/partition-2026-12-21-300s.json`](measurements/partition-2026-12-21-300s.json). `veh-01`, 5 Hz, 300 sn kesinti: beklenen 1.500, saklanan 1.500, **kayıp 0, boşluk 0, kopya 0**; çevrimdışı tespiti 7,7 sn (hedef ≤ 10); yeniden bağlanma ağ döndükten 4,9 sn sonra; 1.500 örneğin boşalması 0,29 sn (hedef ≤ 30). Aynı oturumda diğer iki araç baştan beri `seq 1..N` eksiksiz. Commit'ten önce aynı kodla yapılan ilk ölçüm de aynı sonucu verdi (1.500/1.500; tespit 6,9 sn, yeniden bağlanma 14,4 sn, boşaltma 0,28 sn): yeniden bağlanma süresi üstel beklemenin o anki adımına göre değişir, kayıp ölçütleri değişmez. "Süresi dolmuş komut 0 kez" ölçütü Faz 3'te ölçüldü (aşağıda).
- *Paneldeki kanıt:* kesinti sırasında araç sayfasında gri bant açık ve içi boş ([ekran görüntüsü](measurements/partition-2026-12-21-panel-cevrimdisi.png)); boşaltmadan sonra bandın içi eski zaman damgalı verilerle kesintisiz dolu ([ekran görüntüsü](measurements/partition-2026-12-21-panel-bosaltma-sonrasi.png)). Son örnek ile bandın başlangıcı arasındaki ~7 sn, broker'ın kopuşu fark etme süresidir (1,5 × keepalive).
- *Boşaltma neden bu kadar hızlı?* Yerel broker; 1.500 örnek 8 mesaj, aynı anda 4'ü yolda. Gerçek saha ağında süre bağlantı hızına bağlı olur; ölçüt (≤ 30 sn) bu yüzden geniş tutuldu.

**Bilinen sınırlamalar (bu fazda eklenen)**

| ID | Sınırlama | Neden kabul edildi | Ne olursa giderilir |
|---|---|---|---|
| TD-10 | Soğuk başlangıç: broker'da kontrol düzleminin oturumu oluşmadan yayınlanan mesajlar kimseye kuyruklanmaz | Yalnız ilk kurulumda; compose sırası önlüyor | Sunucunun "şu `seq`'e kadar yazdım" bildirmesi (TD-05 ile aynı çözüm) |
| TD-11 | Ajanın `/data` volume'u silinirse sayaç 1'den başlar; sunucudaki eski `seq`'lerle çakışan yeni örnekler tekillik yüzünden atlanır | Demo ortamında volume ile birlikte veritabanı da sıfırlanır (`docker compose down -v`) | Mesaja ajan "dönemi" (epoch) eklemek ya da açılışta sunucudan son `seq`'i almak |
| TD-12 | Ağ döndükten sonra yeniden bağlanma ajanın üstel beklemesine bağlı (uzun kesintide 60 sn'ye kadar) | Plan 1→60 sn; broker'ı yüklememek için | Ağ arayüzü olaylarını dinleyip beklemeyi sıfırlamak |

**Sorulabilecekler**

- *Kontrol düzlemi kapalıyken araç verisi nerede?* Önce aracın outbox'ında (broker'a ulaşamıyorsa), sonra broker'daki kontrol düzlemi oturum kuyruğunda (100.000 mesaj sınırı). İkisi de diskte.
- *Ajan süreci kesinti sırasında çökerse?* Outbox diskte; yeniden başlayınca sayaçlar ve bekleyen satırlar yerinde, boşaltma kaldığı yerden sürer (`test_yeniden_acilinca_sayaclar_ve_sira_korunur`).
- *Sıra boşluğu ile kayıp aynı şey mi?* Hayır: `check_integrity` boşluğu, aracın `DataDropped` ile bildirdiği aralıklarla karşılaştırır; açıklanmayan kısım "kayıp"tır.
- *"Kopya 0" anlamlı mı, birincil anahtar zaten engellemiyor mu?* Engelliyor; tekrar teslimler `ON CONFLICT DO NOTHING` ile atlanır. Ölçüm, tekilliğin veritabanı düzeyinde sağlandığını doğrular; tekrar teslimin olmadığını değil.

## Faz 3 — Görevler (21 Aralık 2026)

**Ne yaptık**

- SharedKernel: `AggregateRoot` (sürüm, kaydedilmemiş olaylar, geçmişten yükleme), `IEventStore` + `PostgresEventStore(schema)` (beklenen sürümle ekleme, `event_id` ile yinelemeye dayanıklı olgu ekleme, ham ekleme, akış ve global okuma; akış başına danışma kilidi), `EventTypeRegistry`, `IStreamProjector` (okuma modeli aynı işlemde).
- Missions modülü: `Mission` aggregate + **State deseni** (`MissionState` ← 8 durum), 10 olay tipi, `EventSourcedMissionRepository`, `MissionProjector` (`missions.missions`), `MissionService` (oluştur, ata, başlat, duraklat, sürdür, iptal; denetim kaydı; `MissionStateChanged`), `MissionFactService` + `MissionEventsMqttHandler` (araç olguları), `MissionQueries` (liste, ayrıntı + `applied` bayrağı, tekrar oynatma), `MissionsController` + hata filtresi (409/404/400).
- Fleet modülü: `VehicleCommand` (yalnız ileri giden durum), `CommandDispatcher` (Contracts'taki `ICommandDispatcher` Facade'ı), `CommandPublisher`, `CommandAckService` + `cmd-ack` işleyicisi, `CommandExpiryService` (5 sn), `VehicleCommandsController`, `fleet.commands` tablosu.
- Identity: `identity.audit_entries` ve `IAuditWriter` (Faz 4'teki JWT'ye kadar aktör `anonymous`).
- Ajan: **Command deseni** (`Command` ← 8 somut komut, `CommandFactory`), `CommandExecutor` (tekrar → süre → tür → yetenek → accepted → executed/failed), `processed_commands` ile en çok bir kez yürütme, `SimAdapter` görev yürütme (waypoint takibi, duraklatma, güvenli eylemle iptal, batarya bitince `MissionFailed`), `EventPump` (adaptör olayları → outbox), `Uplink` `cmd` aboneliği.
- Panel: `/missions` (liste, durum süzgeci), `/missions/new` (plana tıklayarak waypoint, yalnız `mission` yetenekli araçlar), `/missions/[id]` (ilerleme, canlı konum ve iz, olay kaydı, State'e göre etkin düğmeler, bitmiş görevde tek istekle tekrar oynatma: kaydırıcı, ×1-×30 hız), araç sayfasında komut paneli ve geçmişi, filo kartlarında aktif görev; SignalR `MissionStateChanged` ve `CommandAcknowledged` sorguları tazeler.
- Sözleşme: `python -m fleet_agent.schemas.export` → `docs/schemas/*.schema.json`; ajanda güncellik testi, .NET'te `MessageSchemaTests` (NJsonSchema, MIT).
- Araçlar: `tools/smoke.py` (Faz 3 adımları; giriş ve alarm Faz 4'te), `partition_test.py`'ye komut adımı (`expired_commands_executed`, `adr10` bölümü); CI `e2e` işine duman testi eklendi.
- Belgeler: ADR-04, ADR-08, ADR-10; CD-3 sınıf ve durum diyagramı (PlantUML, SVG + PNG); komut sıra diyagramı; mimari belgesine görev ve komut yolu, mesaj sözleşmesi.
- Testler: ajan 79 (komut 12, simülatör görevi 6, sözleşme, EventPump, uplink komut, şema güncelliği dahil); .NET 172 (mimari 33, entegrasyon 30: olay deposu 10, görev API 5, komut API 5; sözleşme 9).

**Bitti ölçütü**

- *4 waypoint'lik görev:* panelden oluştur → ata → araç kabul etti → başlat → araç havuz planında ilerler → Completed → aynı sayfada tekrar oynatılır. Playwright ile panel üzerinden ve `tools/smoke.py` ile REST üzerinden doğrulandı. **Ölçüm, commit `29d88d7`, temiz kurulum:** [`docs/measurements/smoke-2026-12-21.json`](measurements/smoke-2026-12-21.json): kabul 0,5 sn, tamamlanma 20,6 sn (hedef ≤ 90), 4/4 waypoint, tekrar oynatmada 127 kare ve 9 olay, araç 21,3 m yol aldı. Panel kanıtı: [oluşturma](measurements/faz3-gorev-olustur.png), [yürütülüyor](measurements/faz3-gorev-yurutuluyor.png), [filoda aktif görev](measurements/faz3-filo-aktif-gorev.png), [tekrar oynatma](measurements/faz3-gorev-replay.png), [görev listesi](measurements/faz3-gorev-listesi.png).
- *Kesintide verilen kısa ömürlü komut `expired` olur:* **ölçüm, commit `29d88d7`:** [`docs/measurements/partition-2026-12-21-30s.json`](measurements/partition-2026-12-21-30s.json). `veh-01`, 30 sn kesinti: 5 sn'lik ping `expired` (`no_ack_before_expiry`), ajan günlüğünde `command_expired` var, **`expired_commands_executed = 0`**; 330 sn'lik ping bağlanınca `executed "pong"`. Aynı koşuda NFR-1: beklenen 150, saklanan 150, kayıp 0, boşluk 0, kopya 0; çevrimdışı tespiti 7,8 sn, yeniden bağlanma 5,9 sn, boşaltma 0,07 sn. Komut paneli: [ekran görüntüsü](measurements/faz3-arac-komutlar.png) (geçmişte bu kesinti koşusunun iki komutu görünür: 06:36:01'de verilen 5 sn'lik ping `süresi doldu`, aynı anda verilen uzun ömürlü ping `yürütüldü`).

**Neden böyle**

- *Event sourcing neden yalnız görev ve alarmda?* Tekrar oynatma gereksinimi yalnız orada; görevin olaylarının çoğu zaten araçtan gelen olgular. Araç kaydı ve telemetri için olay kaydı maliyet getirir, kazanç getirmez (ADR-04, KISS).
- *State deseni neden enum + switch değil?* Her durumun kuralları kendi sınıfında: "Paused'da ne yapılabilir?" sorusunun cevabı tek dosyada, 6 satır. Switch'te aynı bilgi beş işlem × sekiz durum olarak dağılırdı; yeni durum bütün switch'lere dokunurdu (OCP). Varsayılanın "izin yok" olması unutulan bir durumun yanlışlıkla izin vermesini önler. Testler durum × işlem tablosunun tamamını dolaşır (`MissionStateTests`).
- *Neden "start" durumu hemen Running yapmıyor?* Sunucu yalnız komut gönderir; araç `MissionStarted` bildirince durum değişir. Aksi halde araç çevrimdışıyken panel "yürütülüyor" derdi ama araç hiç başlamamış olurdu. Sunucunun kendi verebileceği kararlar (atama, araç henüz yürütmüyorken iptal) sunucu olayıdır.
- *Araçtan geçersiz olgu gelirse neden reddetmiyoruz?* Olgu araçta olmuştur; reddetmek bilgiyi kaybettirir. Kayda girer, durum değişmez, panelde üstü çizili ve "(uygulanmadı)" görünür. Yeniden kurmada aynı kural uygulandığı için sonuç her seferinde aynı (deterministik).
- *İki operatör aynı anda "başlat" derse?* Sunucu olayları beklenen sürümle eklenir; ikincisi `ConcurrencyException` → 409. Araç olgularında beklenen sürüm yok (olgu reddedilemez), sıra danışma kilidiyle korunur.
- *Okuma modeli neden aynı işlemde?* Ayrı bir projeksiyon işçisi "olay yazıldı ama liste eski" aralığı yaratırdı ve kendi imlecini tutmak zorunda kalırdı. Akış küçük (≤ 60 olay), her eklemede baştan kurmak ucuz (KISS).
- *Komut neden "en çok bir kez" yürütülüyor, "en az bir kez" değil?* `accepted` yürütmeden önce yazılır. Ajan tam yürütürken çökerse komut sonuçsuz kalır (sunucu `expired` yazar) ama ikinci kez yürütülmez. Görev komutlarında çift yürütme (iki kez `mission.start`) belirsiz durum üretirdi; sonuçsuz komut ise panelde görünür ve operatör yeniden gönderir.
- *Sunucu `expired` dedikten sonra araç `executed` derse?* Araç kazanır: araç gerçekte yürütmüştür. Yalnız bu geçiş izinli; diğer son durumlar değişmez (`VehicleCommandTests`).
- *Komut yürütücü araç türünü nasıl biliyor?* Bilmiyor: her komut gereken arayüzü `requires` ile bildirir, yürütücü `isinstance` ile bakar (ADR-08). Görev yürütemeyen bir araca görev komutu `rejected "unsupported"` olur, istisna fırlatmaz (LSP).
- *Tekrar oynatma neden tek istek?* `/replay` olayları ve pencere telemetrisini birlikte döner; kaydırıcı tarayıcıda ikili aramayla kareyi bulur. Kare başına istek sunucuyu ve ağı gereksiz yorardı; bitmiş görevin kaydı değişmez (`staleTime: Infinity`).
- *Mesaj sınıfları iki dilde iki kez tanımlı; ayrışmayı ne yakalar?* Şemaların kaynağı pydantic; dışa aktarılan JSON Schema'ya karşı .NET'in ürettiği `cmd` ve okuduğu dört mesajın .NET kayıt tipi doğrulanır. Bir alan adı değişirse "zorunlu alan eksik" ile kırılır (TD-08'in güvencesi).

**Gözlemler (rapora girecek)**

- *NJsonSchema `$defs` referanslarını çözmüyor ve `const` anahtarını yok sayıyor:* ilk sözleşme testi `#/$defs/Metrics has not been resolved` ile çöktü; `v: 2` olan mesaj da geçerli sayıldı (testin kendisini denetleyen negatif vaka sayesinde görüldü). Dışa aktarıcı artık referansları yerine yazıyor ve `const` yanına eşdeğeri `enum: [değer]` ekliyor; anlam değişmedi, dosyalar her doğrulayıcıda kendi içinde yeterli.
- *Panelde `400 Bad Request`:* görev sayfasının iz sorgusu `from=…+00:00` gönderiyordu; URL'de `+` boşluğa dönüşüyor. Playwright koşusunun konsol çıktısında yakalandı, `encodeURIComponent` ile giderildi.
- *Simülatörde görev süresi:* 4 m'lik kare rota, 1 m/s hız ve 1 m derinlikte ~20 sn sürüyor (dönüş hızı 45°/sn ve derinlik değişimi 0,3 m/sn sınırlı). Duman testi bu yüzden rotayı aracın o anki konumunun çevresine çiziyor; süre aracın havuzdaki yerinden bağımsız.
- *Komutun broker'da beklediği görüldü:* kesinti sırasında gönderilen iki komut da sunucuda `sent` oldu (broker yayını kabul etti), araç bağlanınca ikisi de teslim edildi; ayrımı aracın süre denetimi yaptı. Sunucu tarafındaki `expired` kararı 5 sn'lik süre dolduktan ≤ 5 sn sonra yazıldı (`no_ack_before_expiry`), aracın kendi `expired` onayı son durumu değiştirmedi.

**Bilinen sınırlamalar (bu fazda eklenen)**

| ID | Sınırlama | Neden kabul edildi | Ne olursa giderilir |
|---|---|---|---|
| TD-13 | Ajandaki yüklü görev bellekte. Ajan görev sırasında yeniden başlarsa araç görevi unutur; sunucuda görev Running/Paused kalır. İptal komutu araçta `failed "mission_not_loaded"` olur, görev kapanmaz | Simülatörde yeniden başlatma demo akışında yok; olay kaydı ne olduğunu gösterir | Görev tanımını outbox'taki `kv`'ye yazıp açılışta geri yüklemek ya da "araçta yüklü olmayan görevin iptali" için aracın `MissionAborted` bildirmesi |
| TD-14 | Denetim kaydı (`identity`) komut satırıyla (`fleet`) aynı veritabanı işleminde değil | Modüller ayrı şema ve ayrı DbContext; ortak işlem modül sınırını deler | Sunucuda outbox tablosu (TD-03 ile aynı çözüm) |
| TD-15 | `global_seq` commit sırasıyla aynı değil: eşzamanlı iki eklemede küçük numara sonra commit olabilir | Faz 6'daki senkron imleci için önemli; bugün okuyan yok | Senkronda imleci "en büyük görülen − pencere" ile ilerletmek ya da `xmin` tabanlı sıralama |
| TD-16 | `mission.assign` komutunun süresi (60 sn) araç çevrimdışıyken dolarsa görev Assigned'da kalır | Operatör Assigned'da iptal edip yeniden atayabilir (sunucuda iptal) | Atama süresi dolunca görevi otomatik Draft'a döndüren bir kural |

**Sorulabilecekler**

- *Görevin geçmişini nereden görüyorsun?* `missions.events`: her satır bir olay; `metadata.source` sunucu mu araç mı, `vehicleId`, `userId`, `correlationId`. Paneldeki olay kaydı bunun görüntüsü.
- *Okuma modeli bozulursa?* Projektör akışı baştan kurar; satırı silip herhangi bir olayı yeniden eklemek (ya da bir projeksiyon komutu) onu yeniden üretir. Gerçek kaynak olaylardır.
- *Aynı `WaypointReached` iki kez gelirse?* Aynı `event_id` → `ON CONFLICT DO NOTHING`, akış değişmez (`MissionApiTests` ve `EventStoreTests`).
- *Başka bir araç benim görevime olay yazabilir mi?* Hayır: araç kimliği konudan alınır (broker ACL'i aracın yalnız kendi konusuna yazmasına izin verir) ve `MissionFactService` görevin atandığı araç değilse olguyu kaydetmez (uyarı günlüğü; entegrasyon testi).
- *Komut çevrimdışı araca nasıl ulaşıyor?* Ajan kalıcı oturumla (`clean_start=False`, 7 gün) bağlanır ve `cmd` konusuna QoS 1 abonedir; broker mesajı aracın oturumunda saklar, bağlanınca teslim eder.
- *Saatler kayarsa?* `expiresAt` sunucu saati, karşılaştırma araç saati (TD-04). Kayma süre penceresini o kadar kaydırır; çözüm göreli süre.

## Faz 4 — Kurallar + alarmlar + kimlik (21 Aralık 2026)

**Ne yaptık**

- Ajan: kural motoru (`rules/engine.py`: saf `evaluate(rule, state, sample)`; zaman örneğin `ts`'i; `forSeconds`, `cooldownSeconds`, koşul kalkınca `AlarmCleared`), `RuleRunner` (olaylar + kural durumu outbox'a tek işlemde; güvenli eylem `SafeActionExecutor` varsa), `ConfigSync` (kalıcı `config` mesajı → sürüm denetimi → kuralları yükle → `kv`'ye `config` ve `rule_states` → `state.configVersionApplied`; açılışta `kv`'den geri yükleme), `Outbox.add_events(..., kv=...)` ve `get_kv`, `Sampler.on_sample` kancası ve `set_interval`, `Uplink`'te `fleet/{id}/config` aboneliği.
- Alarms modülü: `alarms.rules` CRUD (FluentValidation, alan adıyla 400), `config_state` sürümü (kaydetme + artırma tek işlem), `ConfigPublisherService` (kalıcı QoS 1 yayın, hata olursa 5 sn sonra yeniden; yeni kaydolan araca kendi `config`'i), `Alarm` aggregate + olay kaydı (`alarms.events`) + okuma modeli (`alarms.alarms`: `raised_at` araçtaki an, `received_at` sunucuya ulaşma), `AlarmFactService` (başka aracın alarmına olgu kaydedilmez), `AlarmService.AcknowledgeAsync` (beklenen sürümle, denetim `alarm.ack`), `RulesController`, `AlarmsController`; tohum kural `low-battery` (`battery_pct < 20`, 10 sn, alarm + `surface`).
- Identity: `identity.users` (yalnız e-posta + parola özeti + rol), `UserSeeder` (parolalar `.env`'den), `AuthService` (bilinmeyen e-postada da sahte doğrulama; `auth.login`, `auth.login_failed`), `JwtTokenIssuer` (HS256, 8 saat), politikalar `viewer`/`operator`/`admin` + varsayılan politika (jetonsuz istek 401), `AuditingAuthorizationResultHandler` (her 403 → `access.denied`), `GET /api/me`, `GET /api/audit` (yönetici). Görev, komut, kural ve alarm onayı uçları `operator` ister; SignalR hub'ı jetonla bağlanır.
- Sync: `POST /api/sync/batches` için `X-Api-Key` denetimi (yanlış/eksik → 401 + `sync.rejected`); gövde Faz 6'da (şimdilik 501).
- Panel: gerçek giriş (`POST /api/auth/login`), oturum süresi dolunca ya da 401'de girişe dönüş, `/alarms` (durum ve araç süzgeci, araçta oluşma / sunucuya ulaşma / gecikme, "çevrimdışıyken oluştu" işareti, onay), `/rules` (tablo, oluşturma/düzenleme formu, silme, araç başına "sürüm N uygulandı"), `/audit` (yönetici; eylem/kişi süzgeci, "daha eski"), araç sayfasında açık alarmlar ve uygulanan kural sürümü, menüde onay bekleyen alarm sayısı ve rol. İzleyicide değişiklik düğmeleri (komut, görev işlemleri, "Yeni görev", kural formu, alarm onayı) gösterilmez; karar yine sunucuda.
- Araçlar: `tools/fleet_api.py` (ortak JWT'li istemci; parolalar ortamdan ya da `.env`'den), `smoke.py` gerçek giriş + alarm adımı + `--security` (8 negatif vaka), yeni `tools/offline_alarm_test.py` (kopukken alarm), `partition_test.py` JWT ile; CI `e2e` işine güvenlik ve kopukken alarm adımları eklendi.
- Belgeler: ADR-09, ADR-11, ER diyagramı ([`docs/diagrams/er.md`](diagrams/er.md), SVG + PNG), mimari belgesine kural/alarm yolu ve kimlik.
- Testler: ajan 114 (kural motoru, `ConfigSync`, uplink `config`, örnekleyici kancası dahil; Faz 3'te 79); .NET 215 (Faz 3'te 172: alarm aggregate, kural doğrulayıcı, `config` eşlemesi birim; kural API, alarm API, güvenlik entegrasyon; `config` mesajı sözleşme testi; SignalR'da jetonsuz bağlantı reddi ve alarm itme).

**Bitti ölçütü**

- *`low_battery` + ağ kesik: kural araçta tetiklenir, bağlantı dönünce alarm oluştuğu andaki zaman damgasıyla panelde.* **Ölçüm:** [`docs/measurements/offline-alarm-2026-12-21.json`](measurements/offline-alarm-2026-12-21.json) (`tools/offline_alarm_test.py`). `veh-01` `low_battery.yaml` ile başladı, kural sürümünü uyguladı, 08:06:45.9'da ağı kesildi. Araç 68,7 sn sonra (08:07:54.641) kendi günlüğüne `alarm_raised` yazdı; o an sunucuda alarm yoktu. 15 sn sonra ağ geri geldi (08:08:09.8). Alarm sunucuya 08:09:02.0'da ulaştı. Panelde `raisedAt` **08:07:54.641**, yani araçtaki anla milisaniyesine kadar aynı; `receivedAt` bağlantı döndükten sonra. Fark 67,4 sn. Bağlantı dönüşünden teslime kadar geçen 52,4 sn'nin çoğu ajanın üstel bekleme süresi (TD-12). Panel kanıtı: [kopukken oluşan alarmlar](measurements/faz4-kopukken-alarm.png). "+1 dk 7 sn, çevrimdışıyken oluştu" görünür; aynı koşuda tohum kural `low-battery` da tetiklendi.
- *viewer 403:* [`docs/measurements/security-2026-12-21.json`](measurements/security-2026-12-21.json). 8 vakanın hepsi reddedildi ve izi bulundu:
  - İzleyicinin 5 değişiklik ucu 403 aldı ve her biri için tam bir `access.denied` kaydı yazıldı.
  - Yanlış parola: REST 401 + `auth.login_failed`; MQTT bağlantısı reddedildi ve broker günlüğüne "not authorised" düştü.
  - Anahtarsız senkron: 401 + `sync.rejected`.
  - veh-02 kimliğiyle `fleet/veh-01/telemetry`'ye yayın: broker "Not authorized" (MQTT v5 PUBACK) döndü. Aynı 5 sn'de abone veh-01'in 25 gerçek iletisini aldı, sahte iletiyi almadı.
  - Panelde izleyiciyle kontrol: kural formu, düzenleme, onay, "Yeni görev" ve komut düğmeleri 0 adet; `/audit` "yetkiniz yok". Ekran görüntüleri: [izleyici kurallar](measurements/faz4-izleyici-kurallar.png), [denetim kaydı](measurements/faz4-denetim.png), [hatalı giriş](measurements/faz4-giris-hatali.png).
- *Duman testi yeşil:* [`docs/measurements/smoke-2026-12-21-faz4.json`](measurements/smoke-2026-12-21-faz4.json), temiz kurulum (`docker compose down -v`):
  - giriş;
  - 3 araç çevrimiçi (0,1 sn);
  - görev kabul 0,5 sn, Completed 20,6 sn (≤ 90);
  - `battery < 99` kuralı 0,5 sn'de 3 araçta uygulandı;
  - alarm 0,5 sn'de geldi (≤ 20), onaylandı;
  - kural silinince araç alarmı `rule_removed` ile temizledi (0,5 sn);
  - tekrar oynatma 134 kare.
  
  Aynı yığında 30 sn partition testi de geçti (kayıp 0, boşluk 0, kopya 0; kısa komut `expired`, uzun komut `executed`). `check_integrity` üç araç için "gönderilen = saklanan" verdi; veh-01 iki konteyner yeniden oluşturmasından ve iki kesintiden geçmişti.
- Panel akışı: [kural formu](measurements/faz4-kural-formu.png) → [kurallar ve araç başına uygulanan sürüm](measurements/faz4-kurallar.png) → [alarmlar](measurements/faz4-alarmlar.png) → [onay](measurements/faz4-alarm-onay.png) → [araç sayfasında açık alarm](measurements/faz4-arac-alarmlar.png).

**Neden böyle**

- *Kural neden araçta değerlendiriliyor?* FR-10: bağlantı kesikken de batarya düşer. Sunucuda değerlendirseydik kesintide alarm da güvenli eylem de olmazdı. Sunucu kuralın sahibi (tanım, doğrulama, sürüm, denetim); araç uygulayıcısı (ADR-09).
- *Neden kod değil bildirimsel JSON?* Araca kod göndermek uzaktan kod yürütme kapısıdır ve doğrulanamaz. JSON kural iki tarafta da doğrulanır; hatalı kural 400 alır, ajanda geçersiz `config` yok sayılır ve eski küme sürer (ADR-09, KISS).
- *`evaluate` neden saf fonksiyon ve neden örneğin zamanını kullanıyor?* Testler saatsiz: "10 sn sürdü mü" sorusu örnek dizisiyle sınanır. Gerçek saat kullansaydık outbox'tan geç işlenen örnek yanlış süre üretirdi. Aynı giriş her zaman aynı çıktıyı verir.
- *Kural durumu neden outbox'la aynı işlemde?* Olay yazılıp durum yazılmadan ajan çökerse yeniden açılışta aynı alarm ikinci kez üretilirdi. Tersinde alarm hiç bildirilmezdi. Tek işlem ikisini birlikte ya da hiç yazar.
- *`config` neden kalıcı (retained) mesaj?* Çevrimdışı araç bağlanınca son kural kümesini kendiliğinden alır; sunucunun "kim neyi kaçırdı" takibi gerekmez. Sürüm numarası aynı kümenin tekrar uygulanmasını önler. `configVersionApplied` panelde "uygulandı mı" sorusunu cevaplar.
- *Alarm neden olay kaydında (event sourcing)?* Ne zaman oluştu (araçta), ne zaman geldi, kim onayladı, ne zaman ve neden kapandı: alarmın kendisi bir zaman çizelgesi (ADR-04). Okuma modeli aynı işlemde güncellenir; `received_at` olayın `recorded_at`'ından alınır, yeniden kurulumda değişmez.
- *Rol denetimi neden politika + tek sonuç işleyicisi?* Yeni bir değişiklik ucu yalnız `[Authorize(Policy = Operator)]` ile korunur; reddi kendiliğinden denetim kaydına yazılır. Her denetleyicide `if (role != ...)` yazmak unutulmaya açık olurdu (SRP, kesişen ilgi tek yerde).
- *Bilinmeyen e-postada neden sahte parola doğrulaması?* Yanıt süresi "bu e-posta var mı" bilgisini sızdırmasın. Mesaj da hangi alanın yanlış olduğunu söylemez.
- *Panel neden izleyiciye düğme göstermiyor, sunucu zaten 403 veriyorsa?* Kullanılabilirlik: işe yaramayan düğme kafa karıştırır. Güvenlik sunucuda; panel değiştirilse bile 403 ve `access.denied` kaydı aynı.

**Gözlemler (rapora girecek)**

- *İlk kopukken alarm ölçümü 30 sn sınırını 0,2 sn ile kaçırdı:* alarm bağlantı döndükten 30,2 sn sonra geldi, çünkü ajan yeniden bağlanmayı üstel beklemeyle deniyor (1 → 60 sn, TD-12). Sınır 90 sn yapıldı; ölçümde 52,4 sn. Alarmın kendisi kaybolmadı ve zaman damgası doğruydu.
- *İkinci koşuda alarm hiç üretilmedi, doğru davranış olarak:* kural durumu araçta kalıcı olduğu için önceki koşunun 300 sn'lik bekleme süresi (cooldown) yeni konteynerde de sürüyordu. Test artık her koşuda kendine özel kimlikli bir kural oluşturup sonunda siliyor. Gözlem, durumun yeniden başlatmada korunduğunu da gösterdi.
- *Testte "araç hazır" ölçütü yanıltıcıydı:* konteyner yeniden oluşturulurken REST eski konteynerin son durumunu "çevrimiçi" gösterdi (0,0 sn'de "hazır"). Ölçüt yeni konteynerin kendi günlüğündeki `mqtt_connected` satırına bağlandı.
- *Mosquitto ACL reddini yalnız debug günlüğüne yazıyor:* yanlış konu vakasının izi bu yüzden MQTT v5 PUBACK'teki "Not authorized" kodu (TD-17). Vakanın gerçekten sınandığını göstermek için aynı abonenin aynı sürede veh-01'in gerçek iletilerini aldığı da denetleniyor; abone hiç çalışmasaydı test yanlışlıkla geçerdi.
- *İlk panel denemesinde sıcaklık kuralı hiç tetiklenmedi:* simülatör sıcaklığı ~30 °C, eşik 31,5'ti. Demo kuralı `battery_pct < 90` yapıldı.
- *.NET güvenlik açığı uyarısı:* JwtBearer'ın geçişli bağımlılığı `Microsoft.Bcl.Cryptography` 10.0.2 NU1903 verdi (uyarılar hata sayılıyor). 10.0.16 merkezî paket yönetiminde sabitlendi.
- *Mimari test A4 yakaladı:* `RuleVocabulary` ve `RuleAction` ilk sürümde `public`'ti (Domain dışa açık olmamalı). İkisi `internal` yapıldı; dışarıya `RuleActionDto` açıldı.

**Bilinen sınırlamalar (bu fazda eklenen)**

| ID | Sınırlama | Neden kabul edildi | Ne olursa giderilir |
|---|---|---|---|
| TD-17 | Broker ACL reddi denetim kaydına girmez; Mosquitto bunu yalnız debug düzeyinde günlükler. İz: MQTT v5 PUBACK "Not authorized" ve bağlantı günlüğü | Reddin kendisi broker'da; debug günlüğü her mesajı yazar, gürültü | Mosquitto eklentisi (dynamic security / auth plugin) ile reddi kontrol düzlemine bildirmek |
| TD-18 | Temizlenmiş alarm onaylanamaz (409); onaylanmadan kapanan alarm "görülmedi" olarak işaretlenmez | Koşul kalktı, alarm kapandı; olay kaydı ve panel ne olduğunu gösterir | "Temizlendi ama onaylanmadı" süzgeci ya da temizlenmiş alarmda da onay |
| TD-19 | JWT iptal edilemez: çıkış yalnız tarayıcıdaki jetonu siler; rol değişikliği jeton süresi (8 saat) dolunca etkili olur | Üç sabit kullanıcı (TD-09); kısa demo | Kısa ömürlü jeton + yenileme jetonu ya da sunucuda iptal listesi |
| TD-20 | Jetonsuz istekler (401) denetim kaydına yazılmaz | Kimliği olmayan isteği yazmak kaydı gürültüyle doldurur; yanlış parola `auth.login_failed` olarak yazılıyor | Oran sınırlı bir "anonim erişim" sayacı |
| TD-21 | Kural sözcükleri üç yerde: ajan (pydantic), sunucu (`RuleVocabulary`), panel (`types.ts`). Sözleşme testi ilk ikisini bağlar; panel kopyası denetlenmez | TD-08 ile aynı neden; panel yalnız seçenek listesi gösterir, doğrulama sunucuda | Sözcükleri `GET /api/rules/vocabulary` ile sunmak ya da şemadan üretmek |
| TD-22 | Kural güncellemesi (PUT) aynı kimlikli kuralın araçtaki durumunu korur: bekleme süresi ve açık alarm sürer | Eşik değişince koşul kalkarsa alarm bir sonraki örnekte temizlenir; kural kimliği aynı kural demek | Güncellemede durumu sıfırlamak istenirse yeni kimlik (sil + oluştur) |

**Sorulabilecekler**

- *Araç çevrimdışıyken kural değişirse?* Sunucu sürümü artırır ve kalıcı `config` mesajını yayınlar. Broker son mesajı saklar; araç bağlanınca alır, uygular ve `state` ile yeni sürümü bildirir. Panelde o ana kadar "sürüm N → M (bağlanınca)" görünür.
- *Kural silinince açık alarm ne olur?* Araç yeni kümeyi yüklerken kaldırılan kuralın duyurulmuş alarmı için `AlarmCleared{reason: rule_removed}` üretir (duman testinde ölçüldü).
- *Aynı `AlarmRaised` iki kez gelirse?* `event_id` tekil, `ON CONFLICT DO NOTHING`. Akış değişmez, panelde tek alarm (`AlarmApiTests`).
- *veh-02, veh-01'in alarmını temizlemeye çalışırsa?* Broker izin vermez (ACL). Yine de gelseydi kimlik konudan alınır ve `AlarmFactService` başka araca ait alarma olgu kaydetmez (entegrasyon testi).
- *İzleyici API'yi doğrudan çağırırsa?* 403 + `access.denied` (aktör, hedef, gerekli rol). Panel düğmeleri yalnız görünüm; ölçümdeki 5 vaka doğrudan REST ile yapıldı.
- *JWT çalınırsa?* 8 saat boyunca o kullanıcı adına işlem yapılabilir (TD-19); denetim kaydı kimin adına yapıldığını gösterir ama çalınmayı ayırt edemez. TLS yok (TD-02); jeton localStorage'da (TD-07).
- *Parolalar nerede?* Kodda değil: `.env` (repoda yalnız `.env.example`). Veritabanında PBKDF2 özeti. Tohumlayıcı `.env`'deki parola değişince özeti günceller.

## Faz 5 — İkinci adaptör + mimari kanıtlar (21 Aralık 2026)

**Ne yaptık**

- `ReplayAdapter` (`agent/fleet_agent/adapters/replay.py`): kayıtlı CSV telemetriyi (`sim/recordings/pool_run_01.csv`, 198 satır, 1 Hz) döngü halinde oynatır. Yalnız `TelemetrySource`'u gerçekler; yetenek listesi bundan `["telemetry"]` olarak türer. Oynatma zamana bağlıdır (örnekleme aralığından bağımsız), zaman damgası oynatma anının saatidir ve kesin artar. CSV açılışta doğrulanır: başlık, sütun sayısı, sayılar, sonluluk, kesin artan `t_offset_s`.
- **Tek, ayrı commit** (`d5c4cb5`): `adapters/replay.py`, registry'de tek satır, kayıt dosyası ve açıklaması, compose'da `agent-replay-01` (profil `replay`, araç `rep-01`), oynatıcıya özgü 12 test. Çekirdekte, sunucuda ve panelde değişen dosya yok.
- Panel: komut düğmeleri aracın yeteneğine göre (`rep-01`'de yalnız Ping, "acil eylem desteklemiyor" notu). Görev atama listesi zaten yalnız `mission` yetenekli araçları gösteriyordu.
- `smoke.py`: `rep-01` çevrimiçiyse yetenek `[telemetry]`, görev ataması 409, `vehicle.surface` → `rejected/unsupported` denetlenir. CI `e2e` işi `--profile replay` ile 4 araçla koşar; bütünlük denetimi `rep-01`'i de kapsar.
- Mimari ihlal kanıtı (NFR-5), ana dala birleştirilmeyen iki dal:
  - `demo/boundary-violation` (`7660e44`, tek satır): Missions, Fleet'in iç `FleetDbContext`'ini kullanıyor → derleme hatası CS0234 (modüller arası proje referansı yok).
  - `demo/boundary-violation-archtest` (`a814770`): derleyici proje referansı eklenerek susturuldu, Missions Contracts yerine Fleet'in `IFleetQueries`'ini kullanıyor → derleme yeşil, mimari test A1 kırmızı ve ihlal eden tipi adıyla gösteriyor (`MissionService`).
- CD-2 (ajan sınıf diyagramı) taslağı: [`docs/diagrams/cd2-agent.puml`](diagrams/cd2-agent.puml) (SVG + PNG). Bu diyagramdan itibaren yerleşim Graphviz ile yapılıyor (CD-2'nin boyutunda smetana okunaksız bir yerleşim verdi).
- Testler: ajan 130 (Faz 4'te 114; 12 oynatıcı testi + sözleşme takımının `replay` için kendiliğinden koşan 4 testi). .NET 215 (değişmedi).

**Bitti ölçütü**

- *`git diff --stat`: `adapters/`, `sim/recordings/`, compose ve testler dışında 0 dosya (NFR-2).* [Ekran görüntüsü](measurements/faz5-replay-diff-stat.png):

  ```
  agent/fleet_agent/adapters/registry.py      |   2 +
  agent/fleet_agent/adapters/replay.py        | 126 ++++++++++++++++++
  agent/tests/adapters/test_replay_adapter.py |  95 +++++++++++++
  docker-compose.yml                          |  16 +++
  sim/recordings/.gitkeep                     |   0
  sim/recordings/README.md                    |  21 +++
  sim/recordings/pool_run_01.csv              | 199 ++++++++++++++++++++++++++++
  ```

  Sözleşme testleri (`tests/adapters/test_contract.py`) değişmeden `replay` için de koştu ve geçti (`TelemetrySource` takımının 4 testi; `MissionExecutor` ve `SafeActionExecutor` takımları ona uygulanmaz çünkü o arayüzleri gerçeklemiyor).
- *`rep-01` panelde görünür:* [filo](measurements/faz5-filo-rep01.png) (havuz planının doğu yarısında, "replay · telemetry"), [araç sayfası](measurements/faz5-rep01-arac.png) (yalnız Ping; reddedilen `vehicle.surface` komutu "unsupported"). Duman testi 4 araçla geçti: [`smoke-2026-12-21-faz5.json`](measurements/smoke-2026-12-21-faz5.json) (`replay_only_telemetry`, `replay_assign_409`, `replay_command_unsupported` dahil 11/11). `check_integrity --vehicle rep-01`: "gönderilen = saklanan".
- *İhlal ekran görüntüsü `docs/` altında:* [derleyici (CS0234)](measurements/faz5-ihlal-derleme.png), [mimari test A1](measurements/faz5-ihlal-mimari-test.png). Görüntüler bu oturumdaki yerel `dotnet build` / `dotnet test` çıktısıdır. Dallar GitHub'a itilince CI'ın `control-plane` işi aynı adımlarda kırmızıya döner; o bağlantı rapora eklenecek.

**Neden böyle**

- *Kayıt oynatıcı neden görev arayüzünü hiç almıyor, "desteklenmiyor" fırlatsa olmaz mıydı?* Fırlatsaydı `MissionExecutor` sözleşmesini bozan bir alt tür olurdu (LSP) ve çekirdek her çağrıda istisna beklemek zorunda kalırdı. Gereksiz metotları gerçeklemeye zorlanmak ISP ihlali. Arayüzü almayınca yetenek listesi kendiliğinden doğru çıkıyor, komut yürütücü komutu çalıştırmadan reddediyor, sunucu atamayı 409 ile durduruyor. Bunların hepsi Faz 0-3'te yazılmış koddu; Faz 5'te hiçbiri değişmedi.
- *Neden zamana bağlı oynatma?* Örnekleme aralığı yapılandırmadan (ya da `config` mesajından) değişebilir. Satır satır oynatsaydık aralık değişince kayıt hızlanır ya da yavaşlardı. Zaman damgası şimdiki saat çünkü sunucu ve panel örneği "şimdi" olarak görüyor; kayıttaki saat 2026'da anlamsız.
- *Kayıt gerçek bir araçtan değil, neden?* Donanım yok (plan 1.6). CSV simülatör modelinin başka bir rotada bir kez koşturulmasıyla üretildi ve bu `sim/recordings/README.md`'de yazıyor. Oynatıcı için fark yok: CSV'nin kaynağını bilmez.
- *İhlal için neden iki dal?* Modül sınırını iki katman koruyor: önce derleyici (modüller birbirine proje referansı vermez), sonra mimari test (referans eklenirse bile bağımlılık IL'de görünür ve A1 kırmızıya döner). Tek dal yalnız birinci katmanı gösterirdi; "csproj'a bir satır ekleyen geliştirici" sorusunun cevabı ikinci dalda.
- *Panel düğmeyi gizliyorsa sunucu neden komutu yine kabul ediyor?* Karar araçta (ADR-10): yetenek araçtaki arayüzden türer, sunucunun bildiği yalnız son `state` mesajı. Komut araca ulaşır ve `rejected/unsupported` onayı geri gelir; bu iz komut geçmişinde kalır. Görev ataması farklı: sunucu görev durumunu değiştirmeden önce denetler (409), çünkü yanlış atama olay kaydına girerdi.

**Gözlemler (rapora girecek)**

- *ReplayAdapter commit'inin ilk denemesinde ruff iki hata verdi* (`itertools.pairwise` önerisi ve satır uzunluğu); düzeltme commit'ten önce yapıldı, diff yine yalnız adaptör dosyalarında.
- *`VEHICLE_NAME` ayarı hiçbir yerde kullanılmıyor:* compose'a eklenip geri alındı. Araç adı sunucuda ilk `state` mesajında `vehicleId`'den türer. Bilinen sınırlama olarak yazıldı (TD-23).
- *CD-2 smetana yerleşimiyle 4096 px genişliği aştı ve sağ tarafı kesildi.* Graphviz kurulup yerleşim değiştirildi; SVG ve PNG repoda olduğu için okuyucunun Graphviz kurması gerekmiyor.
- *Mimari test ihlali adıyla gösteriyor:* A1'in hata mesajındaki "Kuralı ihlal eden tipler: …MissionService" satırı Faz 0'da `Arch.Explain` ile eklenmişti; ilk kez gerçek bir ihlalde görüldü.

**Bilinen sınırlamalar (bu fazda eklenen)**

| ID | Sınırlama | Neden kabul edildi | Ne olursa giderilir |
|---|---|---|---|
| TD-23 | Araç adı yapılandırılamaz; panelde `vehicleId` görünür (`VEHICLE_NAME` ayarı tanımlı ama kullanılmıyor) | Dört araç, kimlikler okunaklı | `state` mesajına `name` alanı (şema v2) |
| TD-24 | Kayıt oynatıcının kaydı tek dosya ve döngüde başa dönünce batarya sıçrar (83,9 → 88,0 %) | Demo kaydı; sıçrama kuralları bir kez tetikleyip temizleyebilir | Birden çok kayıt ya da döngü sonunda yumuşak geçiş |
| TD-25 | İhlal dallarının kırmızı CI çıktısı bu oturumda yerel derleme/test çıktısıyla belgelendi | Oturumdan GitHub'a doğrudan itme yetkisi yok; dallar Nisa tarafından itilecek | Dallar itilince GitHub Actions bağlantısı rapora eklenir |

**Sorulabilecekler**

- *Gerçek bir araç (ör. MAVLink) gelse neyi değiştirirdin?* Yeni bir adaptör sınıfı (yaptığı işe göre bir, iki ya da üç arayüz) ve registry'de bir satır. ReplayAdapter commit'i bunun provasıydı: çekirdekte 0 dosya.
- *Sözleşme testleri yeni adaptörü nasıl buluyor?* `AdapterRegistry.names()` üzerinden parametrik; registry'ye eklenen her ad için `TelemetrySource` takımı kendiliğinden koşar, diğer takımlar `isinstance` ile süzülür.
- *Birisi A1 testini silerse?* Test kodu da kod incelemesinden geçer; ayrıca ilk savunma hattı (proje referansı yok) testten bağımsız. İkisini birden kaldırmak iki dosyada bilinçli değişiklik ister.
- *Kayıt oynatıcıya kural gidiyor mu?* Evet; kurallar telemetri üzerinde çalışır ve `rep-01` telemetri üretir. Ölçümde `batarya-uyari` kuralı `rep-01`'de de tetiklendi. Güvenli eylemli kural tetiklenirse eylem uygulanmaz (`SafeActionExecutor` yok), alarm yine üretilir.

## Faz 6 — Saha → bulut senkronu (21 Aralık 2026)

**Ne yaptık**

- **Sync modülü** (`FleetControl.Modules.Sync`): saha örneğinde `SyncWorker` her akış için imleçten sonrasını okur, `POST /api/sync/batches` ile buluta gönderir, **yalnız 2xx yanıtta** imleci ilerletir. İmleçler, son hata ve son başarı `sync.cursors`'ta; bulut tarafında (akış × saha örneği) özet `sync.inbound`'da. Başarıdan sonra 15 sn, hatadan sonra 1-2-4-8-16-30 sn bekler; `POST /api/sync/run` beklemeyi erken bitirir.
- **Beş akış, her biri sahibi olan modülde** (Sync modülü yalnız `Contracts`'taki `ISyncSource`/`ISyncSink` sözleşmesini bilir): `telemetry` (`ingest_seq`), `mission-events` ve `alarm-events` (`global_seq`), `vehicles` (içeriğin SHA-256 parmak izi), `rules` (`config_version`). `rules` planda yoktu; Sync modülüne dokunmadan eklendi.
- **Kararlılık penceresi:** son 3 sn içinde başlamış işlemlerin satırları ve onlardan sonrakiler bu tura alınmaz. TD-15'in (`global_seq` onay sırasıyla aynı değil) çözümü. Olay deposuna `ReadSettledAsync` ve `CountAfterAsync` eklendi.
- **Aynı kod iki modda:** `MODE=cloud` örneğinde MQTT kapalı; Host'taki `CloudReadOnlyFilter` GET dışındaki her `/api` isteğini 409 ile reddeder, istisna yalnız giriş ve senkron toplusu (`[AllowOnCloud]`). Toplu ucu API anahtarı ister; yanlış anahtar 401 + denetim kaydı.
- **Bulut kurulumu:** `docker-compose.cloud.yml` (ayrı compose projesi `fleet-cloud`: PostgreSQL 5433, kontrol düzlemi 8081, panel 3001). Saha `host.docker.internal:8081`'e gönderir; ayarlar `.env`'de (`SYNC_CLOUD_URL`, `SYNC_API_KEY`).
- **Panel:** üst çubukta senkron rozeti (saha: "Senkron güncel · X önce" / "Senkron hatası · N bekliyor"; bulut: "Son senkron X önce"), bulutta BULUT etiketi ve "salt okunur" bandı; değişiklik düğmeleri `useCanChange()` (rol ∧ saha) ile gizlenir. Toplu uygulanınca `SyncBatchApplied` olayı SignalR ile panele gider, ilgili sorgular tazelenir.
- `tools/sync_demo.py`: bulutu durdurur, kesintide sahada görev ve kural oluşturur, bulutu başlatır, iki taraftaki kümelerin sayısını ve kimliklerinin MD5'ini karşılaştırarak yakınsama süresini ölçer. CI `e2e` işi bunu 30 sn kesintiyle koşar.
- ADR-07, [dağıtım diyagramı](diagrams/dep-saha-bulut.svg) (`dep-saha-bulut.puml`), [senkron sıra diyagramı](diagrams/seq-senkron.md), `architecture.md`'de "Saha → bulut senkronu" bölümü.
- Testler: .NET 234 (Faz 5'te 215; `SyncWorkerTests` birim testleri, bekleme süresi teorisi, iki veritabanı ve iki kontrol düzlemi örneğiyle 6 entegrasyon testi, `LiveEventForwarder`'da `SyncBatchApplied`). Ajan 130 (değişmedi; ajan senkronu bilmez).

**Bitti ölçütü**

- *300 sn kesintiden sonra bulut ≤ 60 sn'de sahayla aynı; kayıp 0, çift 0 (NFR-4):* [`sync-2026-12-21-300s.json`](measurements/sync-2026-12-21-300s.json), [çıktı](measurements/faz6-sync-demo-300s.png). Bulut 2,1 sn'de ayağa kalktı, **6,8 sn'de** beş kümenin beşi birebir aynıydı (telemetri 37.385 satır, görev olayı 54, alarm olayı 66, okuma modeli 9 görev, kurallar v24). 45 sn'lik koşu: [`sync-2026-12-21-45s.json`](measurements/sync-2026-12-21-45s.json), 22,1 sn. Bulutun `sync.inbound` özetinde bütün akışlarda `duplicates = 0`.
- *Kesintide saha etkilenmez:* kesinti sırasında görev oluştur/ata/başlat ve kural ekle istekleri 2xx döndü; saha durumunda hata (`Connection refused`, art arda 14) ve 2.497 bekleyen kayıt görüldü, bulut dönünce hata temizlendi. Panel kanıtı: [saha, senkron güncel](measurements/faz6-saha-guncel.png), [saha, kesintide](measurements/faz6-saha-kesinti.png).
- *Bulut salt okunur ve tam:* [filo](measurements/faz6-bulut-filo.png), [araç sayfası](measurements/faz6-bulut-arac.png) (komut düğmesi yok), [görev listesi](measurements/faz6-bulut-gorevler.png) ("Yeni görev" yok), [görev ve tekrar oynatma](measurements/faz6-bulut-gorev.png) (sahada yürütülen görev bulutta Tamamlandı, olay geçmişiyle). Entegrasyon testi: bulutta değişiklik uçları 409, giriş açık.

**Neden böyle**

- *Neden veritabanı replikasyonu değil de uygulama düzeyinde akışlar?* PostgreSQL mantıksal replikasyonu saha veritabanını dışarı açmayı ve iki tarafta aynı şemayı ister; modül sınırlarını atlar ve bulutta projeksiyon çalışmaz. Uygulama düzeyinde her modül kendi verisini kendi sözleşmesiyle verir; bulutta görev olayları aynı `AppendRawAsync` + projeksiyon yolundan geçer, okuma modeli bulutta yeniden kurulur. Karar ve kod aynı yerde, savunmada gösterilebilir.
- *Neden imleç yalnız 2xx'te ilerliyor, yanıt kaybolursa?* Bulut yazıp yanıt kaybolursa saha aynı aralığı yeniden gönderir. Alıcı yinelemeye dayanıklı (`ON CONFLICT DO NOTHING`, `event_id` tekilliği, sürüm karşılaştırması): ikinci gönderim `accepted = 0, duplicates = N` döner. En az bir kez gönderim + yinelemeye dayanıklı alıcı = etkin olarak bir kez. Entegrasyon testi imleci geri alıp yeniden gönderiyor ve bulutta çift oluşmadığını gösteriyor.
- *Kararlılık penceresi neden gerekli?* Kimlik sütunu numarayı işlem içinde verir, işlemler başka sırada onaylanabilir. Okuyucu 51'i görüp henüz onaylanmamış 50'yi görmezse imleç 51'e geçer ve 50 bir daha okunmaz. Pencere, son 3 sn içinde başlamış işlemlerin satırlarını ve sonrasını bir sonraki tura bırakır. Bedel: bulut en az 3 sn geride.
- *Bir akış başarısız olunca neden tur duruyor?* Hatanın en olası nedeni bulutun ulaşılamaması; diğer akışları denemek aynı hatayı birkaç kez daha üretir. İmleçler akış başına olduğu için durmak veri kaybettirmez, yalnız geciktirir.
- *Salt okunurluk neden modüllerde değil Host'ta?* Kural tek yerde: altı modülün controller'ı moddan habersiz. Yeni bir yazma ucu eklenirse varsayılan olarak bulutta kapalıdır; açmak için `[AllowOnCloud]` yazmak gerekir (güvenli varsayılan).
- *Sync modülü diğer modülleri nasıl tanıyor?* Tanımıyor. Her modül `ISyncSource`/`ISyncSink`'i DI'a kaydeder, Sync modülü `IEnumerable<ISyncSource>` alır (DIP, OCP). A1 mimari testi Sync modülü için de geçiyor.

**Gözlemler (rapora girecek)**

- *Yakınsama süresi kesintinin uzunluğuna değil, üstel beklemenin evresine bağlı:* 45 sn'lik kesintide 22,1 sn, 300 sn'lik kesintide 6,8 sn. 300 sn'de saha 30 sn'lik döngüdeydi ve bir sonraki deneme bulut açıldıktan hemen sonraya denk geldi. Üst sınır yaklaşık 30 sn + aktarım. 2.497 birikmiş kayıt birkaç topluda birkaç saniyede aktarıldı.
- *İlk rozet tasarımı hep "N bekliyor" gösterdi:* canlı sistemde her an kararlılık penceresinde ya da bir sonraki turu bekleyen satır var. Rozet artık bekleyen sayıya değil son başarının tazeliğine bakıyor (sarı: son başarı 3 tur aralığından eski).
- *`sync_demo.py`'nin ilk sürümü görevi araç kabul etmeden başlatmaya çalıştı (409) ve aracı "meşgul" bıraktı.* Betik artık boşta bir araç seçiyor ve görevin `accepted` olmasını bekliyor; ölçüm sonunda kendi kuralını siliyor.
- *Bulut araç sayfasında "operatör rolü gerekir" yazıyordu;* bulutta rol ne olursa olsun komut verilemez, yazı yanıltıcıydı. Komut paneli bulutta "Bulut örneğinden komut gönderilmez ve komut geçmişi buluta aktarılmaz (ADR-07)" notunu gösteriyor.
- *Mermaid sıra diyagramında not içindeki `;` ayırıcı sayıldı* ve diyagram derlenmedi; " — " ile değiştirildi. Bütün Mermaid blokları `mermaid` ayrıştırıcısıyla denetleniyor.

**Bilinen sınırlamalar (bu fazda eklenen)**

| ID | Sınırlama | Neden kabul edildi | Ne olursa giderilir |
|---|---|---|---|
| TD-26 | Komutlar, denetim kaydı, düşürülen aralıklar (`dropped_ranges`) ve kullanıcılar buluta aktarılmaz; bulut panelinde komut geçmişi boş | Bulutta komut verilmez; kullanıcılar her örnekte ayrı; denetim kaydı yerel güvenlik izi | Komut geçmişi ve denetim kaydı için iki imleçli akış daha (Sync modülü değişmez) |
| TD-27 | `rules` akışı "son yazan kazanır"; birden çok saha örneği aynı buluta kural gönderirse kurallar birbirini ezer | Tek saha istasyonu (plan 1.6) | Kuralları saha örneği başına ayrı tutmak ya da kural yönetimini buluta taşıyıp yönü çevirmek |
| TD-28 | Bulutta aracın "çevrimiçi" bilgisi son senkron anındaki haldir; saha bağlantısı koparsa bulut aracı çevrimiçi göstermeye devam eder | Rozet son senkronun ne zaman olduğunu gösteriyor | Bulut panelinde araç durumunu "son senkronda" diye etiketlemek ya da `sync.inbound`'daki son alım zamanıyla soldurmak |

**Sorulabilecekler**

- *YAGNI'ye rağmen senkron modülü neden var? (soru 9)* Ana senaryo (havuz başında internetsiz çalışma) için şart değil; plan bunu açıkça yazıyor ve kesme merdiveninde ilk sırada. Alındı çünkü dersin mimari kataloğundaki "dağıtık veritabanı" ve "bulut tabanlı" satırlarını kodla göstermenin en küçük yolu bu. YAGNI'yi kapsamı daraltarak uyguladım: tek yön, çakışma çözümü yok, bulutta düzenleme yok (TD-06), tek protokol (HTTP + API anahtarı). Bedeli tek bir modül ve beş küçük akış sınıfı; saha kodu buna bağımlı değil (Sync kapatılınca saha aynen çalışır).
- *Bulut 10 dakika kapalı kalırsa ne olur?* Saha etkilenmez; imleçler yerinde kalır, bekleyen sayı artar, rozet kırmızı olur. Bulut dönünce en geç 30 sn içinde deneme yapılır, birikmiş veri akış başına tur başına en çok 50 toplu (50.000 kayıt) halinde boşaltılır.
- *Aynı topluyu iki kez gönderirsem?* İkincisi `accepted = 0`; test var. Yineleme koruması satır düzeyinde (birincil anahtar, `event_id`), işlem düzeyinde değil; bu yüzden toplu yarıda kesilse bile yeniden göndermek güvenli.
- *Bulutta biri veriyi değiştirebilir mi?* Hayır: GET dışı her uç 409. Veritabanına doğrudan yazılırsa sahayla ayrışır ve bir sonraki senkron onu düzeltmez (tek yön); bu yüzden bulut veritabanı dışarı açılmaz.
- *İki saha istasyonu olsa?* Telemetri, görev ve alarm akışları çakışmaz (araç kimlikleri sahaya özgü, olay kimlikleri GUID); `sync.inbound` örnek başına tutulur. Kurallar çakışır (TD-27).
- *Saatler farklıysa kararlılık penceresi bozulur mu?* Hayır: pencere sahanın kendi veritabanı saatiyle (`now()` ve `recorded_at` aynı sunucudan) hesaplanır; bulutun saati işe karışmaz.
