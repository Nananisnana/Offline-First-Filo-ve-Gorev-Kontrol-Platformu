# ADR-07 — Saha → bulut tek yönlü çoğaltma; bulut salt okunur

- **Tür:** Mimari (dağıtık veritabanı, bulut tabanlı)
- **Durum:** Kabul edildi, gerçeklendi (Faz 6)
- **Tarih:** 2026-12-21

## Bağlam

Sistemin ana iddiası offline-first: saha istasyonu (havuz başındaki laptop) internetsiz tam çalışır (FR-16, NFR-4). Merkezdeki birinin aynı veriyi sonradan görmesi istenir: araç listesi, telemetri geçmişi, görevler ve tekrar oynatma, alarmlar, kurallar. Bulut sahaya bağımlı olabilir; saha buluta bağımlı olamaz.

Kısıtlar: tek saha örneği (ileride birden çok olabilir), buluttan araca komut gerekmez, gösterim tek laptopta (iki ayrı compose projesi).

## Seçenekler

| Seçenek | Özet | Sorun |
|---|---|---|
| (a) Yalnız bulut | Araçlar ve panel doğrudan buluta bağlanır | Saha internetsiz çalışamaz: ana iddiayla çelişir |
| (b) İki ayrı veritabanı; saha ekleme-yalnız akışları sıra numarasıyla iter; bulut salt okunur | Uygulama düzeyinde tek yönlü çoğaltma, HTTP + API anahtarı | Bulutta düzenleme yok; bulut "biraz geride" (nihai tutarlılık) |
| (c) Çift yönlü birleştirme (LWW, çakışma günlüğü) | İki tarafta da yazılabilir | Çakışma çözümü, saat varsayımları, test yükü; ihtiyaç yok (YAGNI) |
| (d) Veritabanı düzeyinde replikasyon (PostgreSQL mantıksal replikasyon) | Yayın/abonelik, satır düzeyinde | Saha veritabanını dışarı açmak; şema değişikliklerinde kırılganlık; modül sınırlarını atlar (bulutta projeksiyon çalışmaz); "dağıtık veritabanı" kararı uygulama dışına kaçar, savunmada gösterilemez |

## Karar

**(b)**. Aynı kontrol düzlemi kodu iki modda çalışır: `MODE=field` (araçlar, broker, tam yetki) ve `MODE=cloud` (MQTT yok, salt okunur, yalnız senkron toplusu kabul eder).

### Akışlar (her biri sahibi olan modülde; Sync modülü yalnız sözleşmeyi bilir)

| Akış | Sahibi | Tür | İmleç / sürüm | Alıcıda yineleme koruması |
|---|---|---|---|---|
| `vehicles` | Fleet | Anlık görüntü | İçeriğin SHA-256 parmak izi; değişmediyse gönderilmez | Upsert; yalnız gerçekten değişen satır "kabul" |
| `telemetry` | Telemetry | İmleçli | `ingest_seq` | `(vehicle_id, seq)` birincil anahtarı, `ON CONFLICT DO NOTHING` |
| `mission-events` | Missions | İmleçli | `global_seq` | `event_id` tekilliği; `AppendRawAsync` + aynı projeksiyon (okuma modeli bulutta kurulur) |
| `alarm-events` | Alarms | İmleçli | `global_seq` | aynı |
| `rules` | Alarms | Anlık görüntü | `config_version` | Sürüm aynıysa atlanır; farklıysa küme tek işlemde değiştirilir |

`rules` akışı planda yoktu; Sync modülüne dokunmadan eklendi (OCP kanıtı: yeni akış = sahibi modülde bir `ISyncSource` + `ISyncSink` kaydı).

### Tur (saha, `SyncWorker`)

Her akış için: imleçten sonrasını oku → `POST /api/sync/batches` (`X-Api-Key`) → yalnız **2xx** yanıtta imleci ilerlet. Toplu doluysa aynı akıştan devam (birikmiş veriyi boşaltma; akış başına tur başına en çok 50 toplu). Gönderim başarısızsa imleç yerinde kalır, hata `sync.cursors`'a yazılır, **tur durur** (bulut büyük olasılıkla ulaşılamıyor). `SyncWorkerService`: başarıdan sonra 15 sn, hatadan sonra 1-2-4-8-16-30 sn (üst sınır 30) bekler; `POST /api/sync/run` beklemeyi erken bitirir.

Teslim anlamı: **en az bir kez** gönderim + yinelemeye dayanıklı alıcı = **etkin olarak bir kez**. Bulut topluyu yazıp yanıt kaybolursa aynı aralık yeniden gelir; alıcı hepsini "yineleme" sayar.

### Kararlılık penceresi (ince nokta)

`global_seq` ve `ingest_seq` kimlik sütunlarıdır: numara işlem içinde verilir, ama işlemler farklı sırada onaylanabilir. Okuyucu 51'i görüp 50'yi (henüz onaylanmamış) görmezse imleç 51'e ilerler ve 50 **sonsuza kadar kaçırılır**. Önlem: okuma son `SettleSeconds` (varsayılan 3 sn) içinde başlamış işlemlerin satırlarını ve **onlardan sonraki bütün satırları** bu tura almaz (aday pencere içinde ilk "taze" satırda kesilir). `recorded_at`/`received_at` = `now()` = işlemin başlangıç zamanı olduğundan, işlem süreleri pencerenin yarısından kısa kaldıkça kaçırma olmaz. Bedel: bulut en az 3 sn geride. Test: `Kararlilik_penceresindeki_olaylar_bu_turda_okunmaz`.

### Bulut tarafı

- `POST /api/sync/batches`: anahtar yok/yanlış → 401 + denetim kaydı; saha örneği → 409; biçim hatası, bilinmeyen akış ya da 5.000'den çok kayıt → 400; aksi halde akışın alıcısı uygular → `{accepted, duplicates}`; `sync.inbound`'a (akış × saha örneği) özet yazılır; `SyncBatchApplied` olayı → SignalR → panel ilgili sorguları tazeler.
- **Salt okunur:** Host'taki `CloudReadOnlyFilter` GET/HEAD/OPTIONS dışındaki her `/api` isteğini 409 ile reddeder; `[AllowOnCloud]` yalnız giriş ve senkron toplusunda. Kural tek yerde: modüllerin controller'ları moddan habersiz. Panel `GET /api/system/info`'dan modu okur; değişiklik düğmelerini gizler (`useCanChange` = rol ∧ saha), BULUT etiketi ve bilgi bandı gösterir.
- Birden çok saha örneği: akışlar çakışmaz (görev ve alarm kimlikleri GUID, araç kimlikleri sahaya özgü); `sync.inbound` örnek başına tutulur. Kural akışı "son yazan kazanır" olur (tek saha varsayımı, TD-27).

### Bilerek aktarılmayanlar

Komutlar (`fleet.commands`), denetim kaydı (`identity.audit`), düşürülen aralıklar (`telemetry.dropped_ranges`), kullanıcılar. Bulutta komut gönderilmez ve kullanıcılar her örnekte ayrı tohumlanır. Bulut panelinde komut geçmişi boş görünür (TD-26).

### Plandan sapmalar

| Plan (6.6) | Gerçekleme | Neden |
|---|---|---|
| `vehicles` her turda tam liste upsert | Parmak izi değişince tam liste | Boş turda gereksiz istek yok; içerik aynıysa ağ sessiz |
| Toplu sınırı 2.000 telemetri / 500 olay | Gönderen `Sync:MaxBatch` (varsayılan 1.000, bütün akışlar); alıcı en çok 5.000 | Tek ayar yeterli; alıcı sınırı kötü niyetli/bozuk istemciye karşı |
| — | `rules` akışı, `POST /api/sync/run`, kararlılık penceresi | OCP kanıtı; gösterimde bekleme kısaltma; doğruluk |

## Ölçüm (NFR-4)

`tools/sync_demo.py`: bulut kontrol düzlemi durdurulur; kesintide sahada görev oluşturulur/atanır/başlatılır, kural eklenir (her araçta alarm), telemetri akar. T0 anında sahadaki kümeler (`received_at`/`recorded_at` ≤ T0) sayılır ve kimliklerinin MD5'i alınır; bulut başlatılır; bulutta aynı kümeler birebir aynı olana kadar geçen süre ölçülür.

| Koşu | Kesinti | Sahada hata | Bulut hazır | Yakınsama | Küme eşitliği (kayıp 0, çift 0) |
|---|---|---|---|---|---|
| `sync-2026-12-21-45s.json` | 45 sn | 0 (5 istek, hepsi 2xx) | 2,2 sn | **22,1 sn** | 5/5 küme (telemetri 34.255, görev olayı 48, alarm olayı 58, okuma modeli 8 görev, kurallar v22) |
| `sync-2026-12-21-300s.json` | 300 sn (NFR-4 senaryosu) | 0 (5 istek, hepsi 2xx) | 2,1 sn | **6,8 sn** | 5/5 küme (telemetri 37.385, görev olayı 54, alarm olayı 66, okuma modeli 9 görev, kurallar v24) |

Yakınsama süresinin çoğu üstel beklemedir: bulut açıldığında saha en geç 30 sn sonra yeniden dener. Bu yüzden süre kesintinin uzunluğuna değil, bulutun bekleme döngüsünün neresinde döndüğüne bağlıdır: 45 sn'lik koşuda 22,1 sn, 300 sn'lik koşuda 6,8 sn (saha 14 başarısız denemeden sonra 30 sn'lik döngüdeydi ve bir sonraki deneme bulut açıldıktan hemen sonraya denk geldi). Birikmiş veri miktarı süreyi pek etkilemez: 300 sn'de 2.497 bekleyen kayıt birkaç toplu ile birkaç saniyede aktarıldı. Kesinti sırasında saha durumu: `'vehicles' akışı gönderilemedi: Bulut ulaşılamadı: Connection refused`, art arda 14 hata, 2.497 bekleyen kayıt; saha uçları etkilenmedi. Hedef ≤ 60 sn = bekleme üst sınırı (30) + birikmiş verinin aktarımı + kararlılık penceresi için pay.

Entegrasyon testleri (iki veritabanı, iki kontrol düzlemi örneği, gerçek `HttpSyncTransport` bulutun test sunucusuna bağlı): aynı toplu iki kez → ikincisi `accepted=0`; uçtan uca tur bütün akışları taşır ve ikinci tur boş geçer; imleç geri alınıp yeniden gönderilen telemetri bulutta çift oluşturmaz; bulutta değişiklik uçları 409, giriş açık.

## Sonuçlar

- **+** Saha buluttan tamamen bağımsız: bulut yokken tek fark, durum rozetinin kırmızı olması ve bekleyen sayının artması.
- **+** Yinelemeye dayanıklılık satır düzeyinde; yeniden deneme her zaman güvenli. Aynı event store ve projeksiyon iki örnekte de çalışır: bulutta tekrar oynatma dahil bütün görev ekranları çalışır.
- **+** Yeni akış eklemek Sync modülünü değiştirmez (OCP); Sync modülü diğer modüllere bağımlı değil (A1).
- **−** Bulut nihai tutarlı: en az kararlılık penceresi + tur aralığı kadar geride. "Çevrimiçi" bilgisi son senkron anındaki haldir.
- **−** Bulutta düzenleme yok (TD-06). Komut ve denetim kaydı aktarılmaz (TD-26).
- **−** Senkron, EF Core yerine ham Npgsql kullanan üçüncü yer (toplu, satır düzeyinde `ON CONFLICT`). Bilinçli, tek tek sınıflarda sınırlı.

**İlkeler:** KISS (tek yön, tek protokol), YAGNI (çakışma çözümü yok), OCP (akış ekleme), DIP (Sync modülü `ISyncSource`/`ISyncSink`/`ISyncTransport` soyutlamalarına bağlı).

**Yeniden ele alma:** Bulutta düzenleme ihtiyacı (→ çift yönlü, çakışma günlüğü); birden çok saha istasyonunun aynı kuralları yönetmesi; telemetri hacminin HTTP toplularını zorlaması (→ sıkıştırma ya da nesne deposu).
