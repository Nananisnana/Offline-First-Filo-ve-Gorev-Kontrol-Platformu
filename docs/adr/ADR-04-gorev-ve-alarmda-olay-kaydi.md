# ADR-04 — Görev ve alarmda olay kaydı (event sourcing)

- **Tür:** Mimari
- **Durum:** Kabul edildi (görevler Faz 3'te; alarmlar Faz 4'te aynı altyapıyla)
- **Tarih:** 2026-12-21

## Bağlam

"Biten görevi tekrar oynat" bir gereksinim. Görev boyunca olanların çoğu (kabul, başlama, waypoint'e varma, bitiş) araçtan gelen **olgulardır**: araçta oluşmuştur, sunucu yalnız öğrenir. Araçtan gelen mesajlar en az bir kez teslim edilir, yani aynı olgu iki kez gelebilir. Senkron modülü (Faz 6) sahadan buluta yalnız ekleme yapılan veriyi taşıyacak.

## Seçenekler

| Seçenek | Özet | Sorun |
|---|---|---|
| (a) Yalnız CRUD | `missions` tablosunda durum sütunu güncellenir | Geçmiş kaybolur; tekrar oynatma için ayrı bir geçmiş tablosu yazmak gerekir (aynı şeyi ikinci kez kaydetmek); tekrar teslimde sonuç sıraya bağlı |
| (b) Görev ve alarmda olay kaydı + aynı işlemde güncellenen okuma modeli | Gerçek kaynak `missions.events`; `missions.missions` ondan türetilir | CRUD'dan karmaşık; olay şeması evrimi sorumluluk getirir |
| (c) Bütün sistemde olay kaydı | Araçlar, kullanıcılar, komutlar da olay | Telemetri ve araç kaydı için kazanç yok, maliyet var (KISS ihlali) |

## Karar

**(b)**, yalnız gerektiği yerde.

- **Tek olay deposu, modül başına şema:** `PostgresEventStore(schema)` SharedKernel'de bir kez yazılır (DRY); Missions `missions.events`, Alarms (Faz 4) `alarms.events` ile kullanır. Tablo: `global_seq` (bigserial), `event_id` (uuid, tekil), `stream_id`, `version`, `event_type`, `payload` (jsonb), `metadata` (jsonb: kaynak, araç, kullanıcı, korelasyon), `occurred_at`, `recorded_at`; `(stream_id, version)` tekil.
- **İki tür ekleme:**
  - *Sunucu kararları* (`MissionCreated`, `MissionAssigned`, sunucuda iptal): `AppendAsync(stream, expectedVersion, events)`. Akışın sürümü beklenenden farklıysa `ConcurrencyException` → HTTP 409. İyimser eşzamanlılık.
  - *Araç olguları* (`MissionAccepted`, `WaypointReached`, …): `AppendFactAsync(stream, fact)`. Beklenen sürüm yok (olgu zaten olmuştur, reddedilemez); aynı `event_id` ikinci kez gelirse `ON CONFLICT (event_id) DO NOTHING` ile atlanır (yinelemeye dayanıklı).
- **Akış başına sıralama:** her ekleme `pg_advisory_xact_lock(hashtextextended('missions/' || stream_id, 0))` alır; sürüm numaraları boşluksuz ve çakışmasız (20 eşzamanlı olgu → 1..20, entegrasyon testi).
- **Okuma modeli aynı işlemde:** `IStreamProjector` (Missions'ta `MissionProjector`) ekleme ile aynı veritabanı işleminde akışı baştan okuyup `Mission`'ı yeniden kurar ve `missions.missions` satırını yazar. Projeksiyon hata verirse olay da eklenmez (test: `Projeksiyon_ayni_islemde_calisir_hata_verirse_olay_da_geri_alinir`). Okuma modeli hiçbir zaman olaylardan geride değildir.
- **Geçersiz olgu:** durum makinesine uymayan bir olgu (ör. tamamlanmış göreve gelen `WaypointReached`) **kaydedilir ama durumu değiştirmez**; panelde `applied = false` (üstü çizili) görünür. Olgu gerçektir; reddetmek bilgiyi kaybettirirdi. Aynı kural yeniden kurmada da uygulandığı için sonuç deterministik.
- **Anlık görüntü yok:** bir görev en çok ~60 olay (50 waypoint + 10). Her yüklemede akış baştan okunur.
- **Tekrar oynatma:** `GET /api/missions/{id}/replay` tek yanıtta görevin olaylarını ve `startedAt − 5 sn … finishedAt + 5 sn` penceresindeki telemetriyi döner (30 dk'dan uzunsa kovalanır, 24 sa sınırı). Panel kareleri tarayıcıda gezer; kare başına istek yok.

## Sonuçlar

- \+ Tekrar oynatma ve denetim doğal: "ne zaman, kim, hangi araçtan" olayın kendisinde.
- \+ Yinelemeye dayanıklı: aynı olgunun ikinci teslimi akışı değiştirmez (entegrasyon testi).
- \+ Senkron (Faz 6) için hazır: `ReadAllAsync(afterGlobalSeq)` ve `AppendRawAsync` (aynı `event_id` ile idempotent).
- − CRUD'dan karmaşık: `AggregateRoot`, olay tipi kaydı, projektör.
- − Olay şeması evrimi: bir olay tipinin alanı değişirse eski kayıtlar da okunabilmeli (şimdilik tek sürüm; gerekirse olay başına `v` alanı ve yükseltici).
- − `global_seq` commit sırasıyla aynı değil (iki eşzamanlı işlemde küçük numara sonra commit olabilir). Senkron imleci bunu hesaba katmalı (TD-15).

## Hangi ilke / kalite iyileşir

KISS ile bilinçli denge (yalnız iki modülde); SRP (yazma modeli ve okuma modeli ayrı); denetlenebilirlik.

## Ne değişirse yeniden ele alınır

Akış başına binlerce olay → anlık görüntü. Tekrar oynatma gereksinimi kalkarsa → CRUD.
