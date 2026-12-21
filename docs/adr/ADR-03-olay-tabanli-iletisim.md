# ADR-03 — Olay tabanlı iletişim: MQTT + süreç içi olay yolu

- **Tür:** Mimari
- **Durum:** Kabul edildi
- **Tarih:** 2026-12-21

## Bağlam

Araç ve sunucu aynı anda ayakta olmak zorunda değil: sahada bağlantı sık kesilir. Sunucu içinde de modüller birbirini tanımamalı (ADR-01'deki modül sınırı).

## Seçenekler

| Seçenek | Özet |
|---|---|
| (a) Olay tabanlı | Araç ↔ sunucu MQTT publish-subscribe; modüller arası süreç içi olay yolu (`IEventBus`) |
| (b) İstek-yanıt | Araçtan sunucuya REST/gRPC |
| (c) Doğrudan çağrı | Modüller birbirinin sınıflarını çağırır |

## Karar

**(a).** Üç düzeyde olay:

1. **Araç ↔ sunucu:** MQTT 5, QoS 1, kalıcı oturum. Araç konuya yazar, kimin okuduğunu bilmez.
2. **Modüller arası:** `IEventBus` (Observer). Örnek (Faz 1): Telemetry `TelemetryStored` yayınlar; Fleet bu olayı dinleyip aracın son görülme zamanını günceller. Telemetry, Fleet'i tanımaz.
3. **Görev ve alarm kayıtları:** olay olarak saklanır (ADR-04, Faz 3).

Senkron sorgular (ör. "bu araç var mı?") yalnız `Contracts` arayüzleriyle yapılır.

Telemetri sıcak yolu bilinçli olarak olay yoluna girmez: `MqttIngestService` → Telemetry'nin `IMqttInboundHandler`'ı → sınırlı kanal → toplu yazıcı. Saniyede yüzlerce örneğin sıralı işleyicileri kilitlememesi için olay yoluna yalnız tur başına, araç başına bir özet olay (`TelemetryStored`) girer.

## Sonuçlar

- \+ Zamansal ayrışma: araç çevrimdışıyken de çalışır; sunucu kapalıyken broker mesajları kalıcı oturumda tutar (Faz 1'de kontrol düzlemi yeniden başlatıldı, telemetride yeni boşluk oluşmadı).
- \+ Yeni dinleyici eklemek üreticiyi değiştirmez (OCP).
- − En az bir kez teslim → alıcıda tekillik denetimi şart: telemetride `(vehicle_id, seq)` birincil anahtarı + `ON CONFLICT DO NOTHING`; olaylarda `event_id` (Faz 3).
- − Akışı izlemek zorlaşır: her log satırında `vehicleId` / `correlationId`.
- − Süreç içi olaylar kalıcı değil (TD-03): süreç çökerse işlenmemiş olay kaçar; kaynak gerçekler veritabanında kalıcıdır.

## Hangi ilke / kalite iyileşir

Low coupling, OCP; erişilebilirlik (NFR-1).

## Ne değişirse yeniden ele alınır

İşleyici kaçırmanın pratikte gözlenmesi → sunucuda kalıcı olay (outbox) tablosu.
