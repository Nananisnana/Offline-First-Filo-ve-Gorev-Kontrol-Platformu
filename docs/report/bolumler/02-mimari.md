# Mimari seçimi

*Rubrik: Mimari seçimi ve tasarım desenleri (%45), mimari yarısı.*

## Büyük resim

Sistem üç çalışma zamanı parçasından oluşur:

- **Ajan** (araçta) telemetri üretir, kuralları değerlendirir, komut yürütür. Hiçbir port dinlemez, yalnız broker'a bağlanır.
- **Kontrol düzlemi** (sunucu) tek bir ASP.NET Core sürecidir. Sahada da bulutta da aynı kod çalışır (`MODE=field|cloud`).
- **Panel** tarayıcıda çalışır; REST ile sorgular, SignalR ile canlı güncelleme alır.

Araç ile sunucu arasında Mosquitto (MQTT 5, QoS 1) vardır. Her kontrol düzlemi örneğinin kendi PostgreSQL veritabanı vardır.

![Şekil 2.1 — Saha ve bulut dağıtımı: konteynerler, ağlar ve kesinti noktaları (UML dağıtım diyagramı)](../diagrams/dep-saha-bulut.png){width=100%}

## Mimari kataloğu

Dersteki mimari listesinin her satırı için karar verilmiştir. "Reddedildi" satırları da bilinçli kararlardır ve ADR'lerde gerekçelendirilmiştir.

| Dersteki mimari | Karar | Projede nerede | Neden | Kanıt |
|---|---|---|---|---|
| Tek katmanlı (monolitik) | **Kullanıldı** | Kontrol düzlemi tek süreç; 6 modül aynı süreçte | Tek kişi, üç hafta; sahada tek kutu; modüller arası çağrı ağ gecikmesi taşımaz | ADR-01; tek konteyner `control-plane` |
| Üç katmanlı | **Kullanıldı** | Panel → kontrol düzlemi → PostgreSQL | Panel, sunucu ve veritabanı ayrı değişir; panel veritabanına erişmez | Şekil 2.1; panelde SQL yok |
| N katmanlı | **Kullanıldı** | Her modülün içi: Controllers → Application → Domain ← Infrastructure | İş kuralları çerçeveden ve veritabanından bağımsız test edilebilmeli | ADR-02; mimari test A2, A3 |
| MVC | **Kullanıldı** (Web API biçimi) | Controller: `*Controller` sınıfları. Model: Domain + Application. View: panel bileşenleri (JSON alır) | İstek karşılama, iş mantığı ve gösterim ayrılır | ADR-02; `Controllers/` klasörleri |
| Mikroservis | **Reddedildi** | — | 6 servis + ağ + dağıtık işlem yükü; bağımsız dağıtım ve ölçekleme ihtiyacı yok | ADR-01; karar matrisi |
| Servis odaklı (SOA) | **Reddedildi** | — | Entegre edilecek ayrı kurumsal sistem yok; servis yolu karşılıksız | ADR-01 |
| Olay tabanlı | **Kullanıldı** (ana iletişim) | (a) Araç ↔ sunucu MQTT. (b) Modüller arası süreç içi `IEventBus`. (c) Görev ve alarm olay kaydı | Araç ve sunucu aynı anda ayakta olmak zorunda değil; üretici tüketiciyi tanımaz; tekrar oynatma olay kaydından çıkar | ADR-03, ADR-04; partition testi |
| Sunucusuz | **Reddedildi** | — | Sahada internet yok; sürekli açık MQTT ve SignalR kısa ömürlü işlevlere uymaz | ADR-01 |
| Veri merkezli | **Kısmen** | Ajanda: bileşenler birbirini çağırmaz, SQLite outbox'a yazar; Uplink oradan okur. Sunucuda ortak tablo **reddedildi** (modül başına şema) | Ajanda kalıcı ortak depo çökme ve kesintiye dayanıklılık sağlar; sunucuda ortak tablo modülleri kilitlerdi | ADR-05; A1 |
| İstemci-sunucu | **Kullanıldı** | Panel ↔ kontrol düzlemi; ajan ↔ broker. Araç port dinlemez | Araçlar NAT arkasında; saldırı yüzeyi küçük | ADR-06 |
| P2P | **Reddedildi** | — | Araçların birbirinden veri aldığı senaryo yok; merkezi yetki ve denetim gerekli | ADR-06 |
| Dağıtık veritabanı | **Kullanıldı** | Saha ve bulutun ayrı PostgreSQL'i; saha → bulut tek yönlü, sıra numaralı, yinelemeye dayanıklı çoğaltma | Saha internetsiz çalışmalı, bulut sonradan aynı veriye kavuşmalı (nihai tutarlılık) | ADR-07; `sync_demo.py` |
| Bulut tabanlı | **Kısmen** | Bulut örneği isteğe bağlı, salt okunur ikinci kopya | Buluta bağımlılık offline-first iddiasıyla çelişir; bulut yalnız merkezi görüntüleme | ADR-07 |

"Veri merkezli mimari" burada "bileşenlerin ortak bir veri deposu üzerinden haberleştiği mimari" anlamında kullanılmıştır.

## Neden birden çok mimari: düzeyler

"Bu kadar mimari karmaşık değil mi?" itirazının cevabı şudur: tek bir mimari bütün sistemi açıklamaz. Her düzeyde bir soru vardır ve o soruya bir cevap seçilmiştir.

| Düzey | Soru | Seçilen mimari |
|---|---|---|
| Sistem | Parçalar birbirini nasıl bulur ve nasıl konuşur? | İstemci-sunucu + olay tabanlı |
| Kontrol düzlemi (dağıtım) | Sunucu kaç parça olarak dağıtılır? | Monolitik |
| Kontrol düzlemi (iç yapı) | Kod nasıl bölünür? | 6 modül; her modül N katmanlı; istek karşılama MVC |
| Ajan | Kesintide veri nerede durur? | Veri merkezli (outbox etrafında) |
| Saha ↔ bulut | İki kopya nasıl aynı kalır? | Dağıtık veritabanı (tek yönlü çoğaltma) |

## Karar matrisi: kontrol düzleminin dağıtım mimarisi

Puanlar 1-5; ağırlıklar Bölüm 1'deki kısıtlardan türetildi.

| Ölçüt | Ağırlık | Monolitik (modüllü) | Mikroservis | SOA | Sunucusuz |
|---|---|---|---|---|---|
| İnternetsiz sahada çalışma | 5 | 5 | 3 | 3 | 1 |
| Tek kişi, üç hafta: geliştirme maliyeti | 5 | 5 | 1 | 2 | 3 |
| Dağıtım basitliği (tek komut) | 4 | 5 | 2 | 2 | 3 |
| Değiştirilebilirlik | 3 | 4 | 4 | 3 | 3 |
| Bağımsız ölçeklenebilirlik | 1 | 2 | 5 | 4 | 5 |
| **Toplam (en çok 90)** | | **84** | **45** | **46** | **46** |

Monolitin zayıf olduğu tek ölçüt bağımsız ölçeklenebilirliktir ve 3-50 araçlık hedefte ağırlığı en düşüktür. Doğru cümle "monolit yeterli ve en ucuz"dur, "monolit mikroservisten iyidir" değil. Ölçümler (Bölüm 6) yeterliliği gösterir, üstünlüğü göstermez. Mikroservise geçiş koşulu ADR-01'de yazılıdır: birden çok ekip, bağımsız dağıtım ihtiyacı ya da telemetri yükünün diğer modülleri yavaşlattığının ölçülmesi.

## Kontrol düzleminin iç yapısı: modüler monolit

Altı modül vardır: **Fleet** (araçlar, komutlar), **Telemetry**, **Missions** (görevler), **Alarms** (kurallar, alarmlar), **Identity** (giriş, roller, denetim kaydı) ve **Sync** (saha → bulut). Her modül ayrı bir .NET projesi ve ayrı bir PostgreSQL şemasıdır. Kendi şemasını DbUp betikleriyle kurar.

Modül sınırını üç şey korur:

1. **Derleyici.** Modül projeleri birbirine proje referansı vermez. Modüller yalnız `FleetControl.Contracts` (arayüzler ve olay kayıtları) ile `FleetControl.SharedKernel`'i (olay yolu, olay deposu, saat) görür.
2. **Erişim belirleyici.** Domain ve Infrastructure tiplerinin hepsi `internal`'dır (A4).
3. **Mimari testler.** NetArchTest kuralları A1-A5 her derlemede koşar (Bölüm 5).

Modüller arası iletişim iki yoldan olur:

- **Eşzamanlı sorgu ve komut.** `Contracts`'taki küçük arayüzlerle (Facade), örneğin `ICommandDispatcher` ve `IVehicleDirectory`.
- **Olay.** `IEventBus` ile (Observer), örneğin `VehiclePresenceChanged` ve `MissionStateChanged`.

![Şekil 2.2 — Bileşen diyagramı: modüller, Contracts ve SharedKernel; oklar izin verilen bağımlılıklardır (= mimari test kuralları)](img/bilesen.png){width=48%}

## Olay tabanlı iletişim

Olay tabanlı yapı üç yerde kullanılır. Her birinin bedeli de yazılmıştır.

| Nerede | Nasıl | Kazanç | Bedel ve önlem |
|---|---|---|---|
| Araç ↔ sunucu | MQTT publish-subscribe; konu başına bir mesaj türü (Ek C); QoS 1; araç ve sunucu kalıcı oturum | Zamansal ayrışma: araç sunucu kapalıyken de yayın yapar, komut araç kapalıyken kuyrukta bekler | En az bir kez teslim → sunucuda `(vehicle_id, seq)` ve `event_id` tekilliği (Idempotent Receiver) |
| Modüller arası | Süreç içi `IEventBus` (60 satır; MediatR yok) | Yayınlayan dinleyeni tanımaz; yeni dinleyici yayınlayanı değiştirmez | Süreç içi olay kalıcı değil (TD-03); kaynak gerçekler veritabanında |
| Görev ve alarm kaydı | Event sourcing: durum olaylardan kurulur, ayrı okuma modeli aynı işlemde güncellenir | Tekrar oynatma ve "ne zaman, kim" sorusu kayıttan doğal çıkar | CRUD'dan karmaşık; yalnız iki modülde (ADR-04) |

## Ajanın iç yapısı: veri merkezli

Ajanın bileşenleri birbirini çağırmaz: `Sampler`, `RuleRunner`, `CommandExecutor` ve `EventPump` SQLite outbox'a yazar; yalnız `Drainer` okur ve `Uplink` ile gönderir.

Bu yapının üç sonucu vardır. **Kesinti şeffaftır:** bağlantı yokken yazanlar hiçbir şey fark etmez, yalnız outbox büyür. **Çökmeye dayanıklıdır:** bir olay ile ona bağlı kural durumu aynı SQLite işleminde yazılır; ajan çökerse ikisi birlikte ya da hiç yazılmamış olur. **Sıra korunur:** boşaltmada önce olaylar (alarm, görev), sonra telemetri gönderilir; kesintiden dönen araç önce "ne oldu"yu, sonra "nasıl geçti"yi bildirir.

Outbox'ın tavanı vardır. Dolarsa en eski telemetri silinir ve bir `DataDropped` olayı üretilir; sunucu bu aralığı panelde gri bant olarak gösterir. Olaylar hiç silinmez.

## Mimari karar kayıtları (ADR)

On iki ADR yazılmıştır. Her biri şu sırayla ilerler: Bağlam → Seçenekler → Karar → Sonuçlar (+/−) → İlkeler → Yeniden ele alma koşulu. Tam metinler Ek A'dadır.

| ADR | Tür | Karar | Reddedilenler |
|---|---|---|---|
| 01 | Mimari | Monolitik dağıtım, 6 modül | Mikroservis, SOA, sunucusuz |
| 02 | Mimari | Modül içi N katman + MVC controller'lar | Katmansız "her şey controller'da"; modüller arası ortak katmanlar |
| 03 | Mimari | Olay tabanlı iletişim: MQTT + süreç içi olay yolu | Modüller arası doğrudan çağrı; araç için REST/gRPC |
| 04 | Mimari | Görev ve alarmda olay kaydı + ayrı okuma modeli | Yalnız CRUD; bütün sistemde event sourcing |
| 05 | Mimari | Ajanda veri merkezli yapı: SQLite outbox | Bellek içi kuyruk; bileşenlerin doğrudan çağrısı |
| 06 | Mimari | İstemci-sunucu; araç yalnız dışa bağlanır | P2P; araçta sunucu |
| 07 | Mimari | Saha → bulut tek yönlü çoğaltma; bulut salt okunur | Yalnız bulut; çift yönlü birleştirme; veritabanı replikasyonu |
| 08 | Tasarım | Araç arayüzleri: üç küçük arayüz + Strategy + Factory | Tek büyük arayüz; `if adapter == ...` dallanması |
| 09 | Tasarım | Kural motoru: bildirimsel JSON kural, araçta değerlendirme | Araca kod yükleme; gömülü betik dili; sunucuda değerlendirme |
| 10 | Tasarım | Komut teslimi: Command + geçerlilik süresi + yinelemeye dayanıklı onay | Yalnız çevrimiçiyken komut; sunucudan yoklama |
| 11 | Tasarım | Kimlik: araç başına MQTT kimliği + ACL, JWT rolleri, denetim kaydı | Ortak parola; harici kimlik sağlayıcı |
| 12 | Teknoloji | Yığın seçimi ve YAGNI ile alınmayanlar | TimescaleDB, Prometheus/Grafana, Kafka, Kubernetes, MediatR |

**ADR-07'den bir ayrıntı: kararlılık penceresi.** Saha, ekleme-yalnız tabloları bir imleçle (`global_seq`, `ingest_seq`) buluta iter. Numara işlem içinde verilir ama işlemler başka sırada onaylanabilir: okuyucu 51'i görüp henüz onaylanmamış 50'yi görmezse 50 bir daha okunmaz. Bu yüzden okuma, son 3 sn içinde başlamış işlemlerin satırlarını ve sonrasını bir sonraki tura bırakır; bedeli bulutun en az 3 sn geride kalmasıdır. Faz 3'te bilinen sınırlama olarak yazılan bu sorun (TD-15) Faz 6'da böyle çözüldü.
