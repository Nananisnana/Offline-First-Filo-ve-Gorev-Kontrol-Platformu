# fleet-control — Offline-First Filo ve Görev Kontrol Platformu

YMH 311 Yazılım Tasarımı ve Mimarisi dönem projesi. Otonom araç filoları için filo izleme, görev yönetimi ve alarm platformu; araçlar tamamen simüle edilir.

**Ana iddia:** Araç ile istasyon arasındaki bağlantı kesildiğinde araç çalışmaya ve veri biriktirmeye devam eder; bağlantı gelince veri kayıpsız ve kopyasız aktarılır.

> Durum: **Faz 1 (yürüyen iskelet)** tamamlandı: üç simüle araç panelde canlı görünür. İlerleme ve kararlar: [`docs/defense-notes.md`](docs/defense-notes.md), [`docs/architecture.md`](docs/architecture.md), [`docs/adr/`](docs/adr/).

## Depo düzeni

| Klasör | İçerik |
|---|---|
| `control-plane/` | .NET 10 kontrol düzlemi: Host + SharedKernel + Contracts + 6 modül + testler |
| `agent/` | Python 3.12 araç ajanı (`fleet_agent`) |
| `panel/` | Next.js web paneli |
| `sim/` | Simülasyon senaryoları ve kayıtlı telemetri |
| `deploy/` | Mosquitto yapılandırması |
| `tools/` | Bütünlük denetimi, partition testi, duman testi |
| `docs/` | Mimari, ADR'ler, diyagramlar, ölçümler, mesaj şemaları |

## Çalıştırma

Gereken: Docker (Desktop). Geliştirme için ayrıca .NET 10 SDK, Python 3.12, Node 22.

```bash
cp .env.example .env
```

```bash
docker compose up -d --build
```

| Adres | Ne |
|---|---|
| http://localhost:3000 | Panel (giriş: `operator@fleet.local`, Faz 1'de parola denetlenmez) |
| http://localhost:8080/swagger | REST API |
| http://localhost:8080/health/ready | Veritabanı + broker sağlık denetimi |

Telemetrinin yazıldığını görmek için:

```bash
docker exec postgres psql -U fleet -d fleet -c "SELECT vehicle_id, count(*), max(seq) FROM telemetry.samples GROUP BY 1"
```

## Testler

```bash
cd control-plane && dotnet test
```

```bash
cd agent && python3.12 -m venv .venv && .venv/bin/pip install -e ".[dev]" && .venv/bin/pytest && .venv/bin/lint-imports
```

```bash
cd panel && npm ci && npm run lint && npm run build
```

`dotnet test` içindeki entegrasyon testleri Testcontainers ile geçici bir PostgreSQL açar (Docker gerekir). Dış bir veritabanı kullanmak için `TEST_PG_CONN` verin; yalnız Docker gerektirmeyen testler için `dotnet test --filter "Category!=Integration"`.
