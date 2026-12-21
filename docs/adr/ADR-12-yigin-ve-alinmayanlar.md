# ADR-12 — Yığın seçimi ve YAGNI ile alınmayanlar

- **Tür:** Teknoloji
- **Durum:** Kabul edildi
- **Tarih:** 2026-12-21

## Bağlam

Tek kişi, üç hafta, donanım yok; her şey Docker'da ve tek laptopta çalışmalı. Kodlama Linux bulut oturumunda, gösterim Windows 11 + Docker Desktop'ta.

## Karar

| Parça | Seçim | Not |
|---|---|---|
| Ajan | Python 3.12, asyncio, aiosqlite, aiomqtt, pydantic | Simülasyon ve hızlı geliştirme |
| Broker | Mosquitto 2 (MQTT 5) | Kalıcı oturum, ACL, LWT |
| Kontrol düzlemi | .NET 10 (LTS), ASP.NET Core | Ubuntu 24.04 arşivinden SDK 10.0.116 |
| Veritabanı | PostgreSQL 17 (düz tablolar) | |
| Panel | Next.js 16, React 19, SignalR istemcisi, Tailwind 4 | |
| Dağıtım | docker compose | Saha ve bulut iki ayrı compose projesi |

**Sürüm sabitleme notları (21 Aralık 2026):**

- NuGet'te .NET 11 sürüm hattı (EF Core 11, Npgsql 11, ASP.NET Core 11 paketleri) yayımlanmış durumda; bunlar `net11.0` hedefler. Proje LTS olan .NET 10'da kalır; bu yüzden EF Core / Npgsql / JwtBearer / Mvc.Testing paketlerinin **10.x** hattı kullanılır. Sürümler `control-plane/Directory.Packages.props` içinde merkezi olarak tutulur.
- Test: xUnit 2.9, Shouldly, NetArchTest, Testcontainers.
- Panelde eslint 9 kullanılır: `eslint-config-next` 16'nın içerdiği eklentiler (react, import, jsx-a11y) eslint 10'u henüz desteklemiyor.

## Alınmayanlar ve neden

| Alınmayan | Neden |
|---|---|
| TimescaleDB | 3 araç × 5 Hz düz tabloda sorunsuz |
| Prometheus / Grafana | Ölçüm tek sorgudan çıkıyor (`check_integrity`) |
| Kafka | Tek broker yeterli |
| Kubernetes | Tek makine |
| MediatR, FluentAssertions 8 | Ticari lisans; 60 satırlık olay yolu ve Shouldly yeterli |
| TLS | Tek makinede demo (TD-02) |

## Sonuçlar

- \+ Her parça tek komutla kalkar; hiçbir bileşen GPU, seri port ya da ağda başka cihaz gerektirmez.
- − İki dil (Python, C#): mesaj sınıfları iki kez tanımlı (TD-08); şema testi ayrışmayı yakalar.

## Hangi ilke / kalite iyileşir

KISS, YAGNI.

## Ne değişirse yeniden ele alınır

Plan bölüm 5.1'deki tetikleyiciler (veri hacmi, sürekli işletim, çok ekip, donanım).
