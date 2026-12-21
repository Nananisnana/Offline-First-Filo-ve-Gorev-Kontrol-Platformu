# ADR-01 — Monolitik dağıtım, 6 modül

- **Tür:** Mimari
- **Durum:** Kabul edildi
- **Tarih:** 2026-12-21

## Bağlam

Tek geliştirici, teslime üç hafta. Sahada internet yok; bütün sunucu tek bir kutuda, `docker compose up` ile tek komutta çalışmalı. Filo hedefi 3-50 araç, araç başına 1-5 Hz telemetri.

## Seçenekler

| Seçenek | Özet |
|---|---|
| (a) Modüllü monolit | Tek ASP.NET Core süreci; içinde 6 modül (Fleet, Telemetry, Missions, Alarms, Identity, Sync) |
| (b) Mikroservis | 6 ayrı servis, servisler arası ağ, dağıtık işlem |
| (c) SOA | Kurumsal servis yolu, ortak sözleşme yönetimi |
| (d) Sunucusuz | Bulut sağlayıcıda kısa ömürlü işlevler |

Karar matrisi (plan 3.3): monolit 84, mikroservis 45, SOA 46, sunucusuz 46 (en çok 90).

## Karar

**(a) Modüllü monolit.** Modül sınırı derleyici (modüller birbirine proje referansı veremez) ve otomatik mimari testlerle (NetArchTest A1-A5) korunur.

## Sonuçlar

- \+ Tek dağıtım birimi, tek veritabanı, süreç içi çağrı (ağ gecikmesi yok), kolay test.
- \+ İnternetsiz sahada çalışır; sunucusuz seçeneğin aksine bulut sağlayıcı gerekmez.
- − Tek ölçekleme birimi: telemetri yükü artarsa bütün süreç ölçeklenir.
- − Modül sınırı disiplin ister; bu disiplin derleyici ve mimari testlerle otomatikleştirildi.

## Hangi ilke / kalite iyileşir

KISS, YAGNI; modül sınırlarıyla low coupling; erişilebilirlik (sahada tek kutu).

## Ne değişirse yeniden ele alınır

Birden çok ekip, bağımsız dağıtım ihtiyacı ya da telemetri yükünün diğer modülleri yavaşlattığının ölçülmesi.
