# ADR-02 — Modül içi N katman ve MVC controller'lar

- **Tür:** Mimari
- **Durum:** Kabul edildi
- **Tarih:** 2026-12-21

## Bağlam

İş kuralları (görev durum makinesi, kural doğrulama, komut süresi) çerçeveden ve veritabanından bağımsız test edilebilmeli. İstek karşılama, iş mantığı ve veri erişimi ayrı ayrı değişebilmeli.

## Seçenekler

| Seçenek | Özet |
|---|---|
| (a) Modül içi dikey katmanlar | Her modülde `Controllers → Application → Domain ← Infrastructure` |
| (b) Katmansız | Her şey controller'da |
| (c) Yatay ortak katmanlar | Bütün controller'lar bir projede, bütün veri erişimi bir projede |

## Karar

**(a).** Katmanlar modülün içinde, modüller dikey dilimler. Sunum katmanı ASP.NET Core MVC controller'larıdır (Web API biçimi); "View" tarayıcıdaki Next.js panelidir ve sunucudan JSON alır.

| MVC rolü | Projede |
|---|---|
| Controller | `Modules/*/Controllers/*Controller` |
| Model | `Domain` ve `Application` sınıfları |
| View | `panel/` bileşenleri |

Bağımlılık yönü: `Controllers → Application → Domain`; `Infrastructure → Application, Domain`. Domain hiçbir çerçeveye bağımlı değildir. Domain ve Infrastructure tipleri `internal`'dır; modülün dışına yalnız `XModule`, controller'lar ve controller'ların kullandığı Application tipleri açılır. Controller'lar Host'ta `AddControllers().AddApplicationPart(modülDerlemesi)` ile yüklenir.

## Sonuçlar

- \+ Domain saf ve birim test edilebilir; controller ince kalır.
- \+ Kurallar otomatik denetlenir: A2 (Domain çerçeveye bağımlı değil), A3 (Controller Infrastructure'a bağımlı değil), A4 (Domain/Infrastructure internal).
- − Küçük modüllerde dört klasör fazla görünebilir.

## Hangi ilke / kalite iyileşir

SRP, DIP, high cohesion; değiştirilebilirlik ve test edilebilirlik.

## Ne değişirse yeniden ele alınır

Bir modül yalnız CRUD ise katmanlar birleştirilebilir.
