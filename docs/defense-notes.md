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
