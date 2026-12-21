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
