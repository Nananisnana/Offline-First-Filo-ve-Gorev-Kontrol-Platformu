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
- **5 dk'lık ölçüm (NFR-1), commit `35e0161`:** [`docs/measurements/partition-2026-12-21-300s.json`](measurements/partition-2026-12-21-300s.json). `veh-01`, 5 Hz, 300 sn kesinti: beklenen 1.500, saklanan 1.500, **kayıp 0, boşluk 0, kopya 0**; çevrimdışı tespiti 7,7 sn (hedef ≤ 10); yeniden bağlanma ağ döndükten 4,9 sn sonra; 1.500 örneğin boşalması 0,29 sn (hedef ≤ 30). Aynı oturumda diğer iki araç baştan beri `seq 1..N` eksiksiz. Commit'ten önce aynı kodla yapılan ilk ölçüm de aynı sonucu verdi (1.500/1.500; tespit 6,9 sn, yeniden bağlanma 14,4 sn, boşaltma 0,28 sn): yeniden bağlanma süresi üstel beklemenin o anki adımına göre değişir, kayıp ölçütleri değişmez. "Süresi dolmuş komut 0 kez" ölçütü Faz 3'te komutlar gelince ölçülecek.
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
