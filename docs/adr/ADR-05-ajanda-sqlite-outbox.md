# ADR-05 — Ajanda veri merkezli yapı: SQLite outbox

- **Tür:** Mimari
- **Durum:** Kabul edildi
- **Tarih:** 2026-12-21

## Bağlam

Sahada araç ile broker arasındaki bağlantı sık ve uzun süre kesilir. Kesinti ya da ajan süreci çökmesi veri kaybettirmemeli; örnekleme ağdan etkilenmemeli. Ajandaki bileşenler (örnekleyici, ileride kural motoru ve komut yürütücü) birbirini ve ağ katmanını tanımamalı.

## Seçenekler

| Seçenek | Özet | Sorun |
|---|---|---|
| (a) MQTT istemcisinin bellek içi kuyruğu | paho/aiomqtt yeniden göndermeyi kendisi yapar | Süreç çökünce kuyruk gider; derinliği ölçülemez; yeni istemci nesnesi eskisinin kuyruğunu görmez |
| (b) Ortak kalıcı tablo (outbox) | Bütün üreticiler SQLite tablosuna yazar, yalnız `Uplink` okur | Disk yazımı; tekrar gönderim → sunucuda tekillik şart |
| (c) Doğrudan çağrı | Bileşenler `Uplink.publish()`'i çağırır | Bağlantı yokken veri kaybolur (Faz 1'de ölçüldü: seq 1 kayboldu); örnekleyici ağa bağımlı olur |

## Karar

**(b)**, veri merkezli (data-centric) mimari: ajan içinde ortak kalıcı depo, etrafında birbirini tanımayan bileşenler.

- Şema plan 6.5'teki gibi: `outbox(seq, kind, payload, created_at, acked)`, `kv` (kalıcı sayaçlar), `processed_commands` (Faz 3). `PRAGMA journal_mode=WAL; synchronous=NORMAL`.
- **Kalıcı sıra numaraları:** her örnek `telemetry_seq`, her olay `event_seq` alır; sayaç `kv`'de ve satır ekleme ile aynı işlemde (transaction) güncellenir. Ajan yeniden başlasa da sayaç kaldığı yerden sürer, sunucu boşluğu `seq - lag(seq) = 1` ile denetler.
- **Boşaltma (`Drainer`, `uplink.py`):** önce olaylar ve komut onayları, sonra 200'lük telemetri mesajları; aynı anda en çok 4 onaysız mesaj. Satır yalnız broker PUBACK verince `acked=1` olur; onaylananlar 60 sn'de bir silinir. Her bağlantı bir "oturum"dur: önceki bağlantıda gönderilip onayı gelmemiş satırlar yeniden gönderilir (en az bir kez teslim).
- **Tavan:** onaysız telemetri 100.000 satırı aşarsa en eski telemetri silinir ve `DataDropped{fromSeq,toSeq,count}` olayı yazılır. Tavanda her örnek için ayrı olay üretmemek için tavanın %1'i kadar parça birden silinir. Olaylar ve onaylar asla silinmez. Sunucu bu olayları `telemetry.dropped_ranges`'e yazar; `check_integrity` boşluğu "bildirilmiş düşürme" ile "kayıp" diye ayırır.
- **Kesintiye dayanıklı yazım:** bütün yazımlar tek kilitle sıralanır ve `asyncio.shield` ile korunur. Bağlantı kopunca yoldaki gönderimler iptal edilir; iptal, başlamış bir `UPDATE ... acked=1` işlemini yarıda bırakmamalı. (Bu hata birim testiyle yakalandı: iptal edilen onay commit'siz kalıyor, satır bir daha gönderilmiyor ve bekleyen sayısı hiç sıfırlanmıyordu.)

## Sonuçlar

- \+ Çökmeye ve kesintiye dayanıklı; sıra korunur; kuyruk derinliği ölçülebilir (`state.pendingOutbox`, panelde görünür).
- \+ Örnekleme ağdan bağımsız: `Sampler` yalnız diske yazar.
- \+ Yeni üretici (kural motoru, komut yürütücü) eklemek `Uplink`'i değiştirmez (SRP, low coupling).
- − Her örnek için disk yazımı (5 Hz × 3 araçta önemsiz).
- − Tekrar gönderim → sunucuda tekillik: telemetride `(vehicle_id, seq)`, olaylarda `event_id`.
- − "Sıfır kayıp" iddiası araç ↔ broker bağlantısı ve ajan çökmesiyle sınırlı; broker ↔ kontrol düzlemi tarafı broker'daki kalıcı oturuma dayanır (TD-05, TD-10).

## Ölçüm

`tools/partition_test.py 300` (5 dk kesinti, 5 Hz): sonuç `docs/measurements/partition-*.json` dosyasında; CI'daki `e2e` işi her itmede 30 sn'lik sürümünü çalıştırır.

## Hangi ilke / kalite iyileşir

SRP, low coupling; erişilebilirlik (NFR-1).

## Ne değişirse yeniden ele alınır

Kesinti süreleri tavanı düzenli aşarsa (5 Hz'de 100.000 satır ≈ 5,5 saat): seyreltme (downsample) ya da daha büyük disk.
