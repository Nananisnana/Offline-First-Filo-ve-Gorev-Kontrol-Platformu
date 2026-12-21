# ADR-10 — Komut teslimi: Command + geçerlilik süresi + yinelemeye dayanıklı onay

- **Tür:** Mimari + tasarım
- **Durum:** Kabul edildi
- **Tarih:** 2026-12-21

## Bağlam

Araç sık sık çevrimdışı. Çevrimdışı araca verilen komut ne olmalı? Bayat bir komut (ör. 10 dk önce verilmiş "yüzeye çık") bağlantı dönünce yürütülmemeli. MQTT en az bir kez teslim eder: aynı komut iki kez gelebilir ve iki kez yürütülmemeli. Her komutun kim tarafından verildiği ve nasıl sonuçlandığı görülmeli.

## Seçenekler

| Seçenek | Özet | Sorun |
|---|---|---|
| (a) Yalnız çevrimiçiyken komut | Araç çevrimdışıysa 409 | Kısa kopmalarda operatör tekrar tekrar dener; kopma ile komut arasında yarış |
| (b) Kalıcı MQTT oturumu + `expiresAt` + `cmdId` ile tekrar denetimi; komutlar nesne | Broker çevrimdışı aracın komutlarını saklar; araç süreyi ve tekrarı kendisi denetler | Saat varsayımı: araç ile sunucunun saati yakın olmalı |
| (c) Sunucuda kuyruk + ajan yoklaması | Ajan periyodik "bana komut var mı" sorar | Gecikme = yoklama aralığı; ADR-06'daki tek bağlantı modelini bozar (araç REST'e de çıkmalı) |

## Karar

**(b)**.

**Sunucu (Fleet modülü)**
- `VehicleCommand` (alan nesnesi): `pending → sent → accepted → executed | failed`, ayrıca `rejected`, `expired`. Durum **yalnız ileri** gider; son durumdaki komut yeni onayı yok sayar. Tek istisna: sunucunun kendi süre dolumu kararı (`expired "no_ack_before_expiry"`), araçtan sonradan gelen `accepted/executed/failed` ile geçersiz kılınır (araç gerçekte yürütmüştür; doğruyu araç bilir).
- `CommandDispatcher`: tür izinli listede mi, `1 sn ≤ ttl ≤ 1 sa`, araç kayıtlı mı → satır `pending` + denetim kaydı (`command.send`) → `fleet/{id}/cmd` QoS 1 yayın → `sent`. Broker'a ulaşılamazsa satır `pending` kalır.
- `CommandExpiryService` (5 sn'de bir): süresi geçmiş `pending/sent` → `expired`; 3 sn'den eski `pending` → yeniden yayın.
- `CommandAckService`: `cmd-ack` konusunun aracı ile gövdedeki araç aynı olmalı; başka araca ait ya da bilinmeyen `cmdId` yok sayılır (uyarı günlüğü). Durum değiştiyse `CommandAcknowledged` olayı → SignalR `vehicle:{id}` grubu.
- REST: `POST /api/vehicles/{id}/commands` yalnız `vehicle.stop`, `vehicle.surface`, `agent.ping` (görev komutlarını `MissionService` üretir); `GET` komut geçmişi.

**Ajan**
- **Command deseni:** her komut tipi bir sınıf (`Command` ← 8 somut sınıf: `mission.assign/start/pause/resume/abort`, `vehicle.stop/surface`, `agent.ping`). Kurucu argümanları doğrular, `execute(vehicle)` yürütür, `requires` gereken araç arayüzünü bildirir (ADR-08). `CommandFactory` (registry) `type` metninden sınıfı seçer.
- **`CommandExecutor` denetim sırası:** (1) `processed_commands`'ta varsa → `duplicate` (detay: önceki sonuç), (2) `now > expiresAt` → `expired "late_by_Xs"`, (3) bilinmeyen tür / geçersiz argüman → `rejected`, (4) araç `requires` arayüzünü gerçeklemiyor → `rejected "unsupported"`, (5) `accepted` kaydı → yürüt → `executed` ya da `failed`.
- **En çok bir kez:** `accepted`, yürütmeden **önce**, `processed_commands` ve outbox'a **aynı SQLite işleminde** yazılır (`asyncio.shield` ile iptale karşı korunur). Yürütme sırasında çökme → yeniden gelen komut `duplicate (accepted)`; ikinci kez yürütülmez.
- Onaylar outbox üzerinden gider (ADR-05): bağlantı yokken de kaybolmaz, olaylarla birlikte telemetriden önce boşaltılır.
- **Kalıcı oturum:** ajan `clean_start=False` ve 7 günlük oturum süresiyle bağlanır, `fleet/{id}/cmd`'ye QoS 1 abonedir; broker çevrimdışı aracın komutlarını saklar (`max_queued_messages 100000`).

## Ölçüm

`tools/partition_test.py 30` (Faz 3 komut adımı eklendi): araç çevrimdışı görüldükten sonra 5 sn ve 330 sn geçerli iki `agent.ping` gönderilir.

| | Sonuç |
|---|---|
| Kısa ömürlü komut (5 sn) | `expired` (sunucu: `no_ack_before_expiry`); ajan günlüğünde `command_expired` var, `command_executed` yok |
| `expired_commands_executed` | **0** |
| Uzun ömürlü komut | bağlantı dönünce teslim edildi, `executed "pong"` |
| NFR-1 ölçütleri aynı koşuda | kayıp 0, boşluk 0, kopya 0 |

Sonuç dosyası: `docs/measurements/partition-*-30s.json` (`adr10` bölümü). CI'daki `e2e` işi her itmede aynı adımı çalıştırır.

## Sonuçlar

- \+ Kısa kopmada komut kaçmaz (broker saklar); uzun kopmada bayat komut yürütülmez.
- \+ Tekrar teslim zararsız: aynı `cmdId` bir kez yürütülür (`test_ayni_cmd_id_bir_kez_yurutulur` vb., 12 test).
- \+ Her komutun kaydı ve sonucu: `fleet.commands` + `identity.audit_entries` + panelde komut geçmişi.
- \+ Yeni komut = yeni `Command` sınıfı + listeye bir satır (OCP).
- − **Saat varsayımı (TD-04):** `expiresAt` sunucu saatiyle yazılır, araç kendi saatiyle karşılaştırır. Saatler kayarsa komut erken ya da geç `expired` olur.
- − Yürütme sırasında çöken ajan için komut sonuçsuz kalır (sunucu süre dolunca `expired` yazar); "en az bir kez yürütme" yerine "en çok bir kez" seçildi: bir aracın iki kez "yüzeye çık" yapması, hiç yapmamasından daha tehlikeli değil ama `mission.start` gibi komutlarda belirsizlik yaratırdı.
- − Denetim kaydı komut satırıyla aynı veritabanı işleminde değil (modüller ayrı şema ve ayrı DbContext; TD-14).

## Hangi ilke / kalite iyileşir

OCP (Command deseni), SRP (yürütücü yalnız denetler, komut yalnız yürütür); güvenilirlik, denetlenebilirlik.

## Ne değişirse yeniden ele alınır

Saat kayması gözlenirse göreli süre (`ttl` + aracın aldığı an) ya da NTP zorunluluğu.
