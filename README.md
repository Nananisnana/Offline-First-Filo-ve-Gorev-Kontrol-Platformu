# fleet-control — Offline-First Filo ve Görev Kontrol Platformu

YMH 311 Yazılım Tasarımı ve Mimarisi dönem projesi. Otonom araç filoları için filo izleme, görev yönetimi ve alarm platformu; araçlar tamamen simüle edilir.

**Ana iddia:** Araç ile istasyon arasındaki bağlantı kesildiğinde araç çalışmaya ve veri biriktirmeye devam eder; bağlantı gelince veri kayıpsız ve kopyasız aktarılır.

> Durum: **Faz 3 (görevler)** tamamlandı: panelden çizilen görev araca atanır, araç havuz planında rotayı izler, görev olay kaydından (event sourcing) tekrar oynatılır; komutlar geçerlilik süresi ve tekrar denetimiyle teslim edilir, çevrimdışıyken süresi dolan komut yürütülmez. Faz 2'den: araç ağı kesilince veriyi SQLite outbox'ta biriktirir, bağlanınca kayıpsız boşaltır. Ölçümler [`docs/measurements/`](docs/measurements/) klasöründe. İlerleme ve kararlar: [`docs/defense-notes.md`](docs/defense-notes.md), [`docs/architecture.md`](docs/architecture.md), [`docs/adr/`](docs/adr/).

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
| http://localhost:3000 | Panel (giriş: `operator@fleet.local`, Faz 4'e kadar parola denetlenmez) |
| http://localhost:3000/vehicles/veh-01 | Araç sayfası: canlı grafikler, çevrimdışı aralık gri bant, komut paneli (dur, yüzeye çık, ping) ve komut geçmişi |
| http://localhost:3000/missions | Görevler: liste, yeni görev (plana tıklayarak waypoint), ayrıntı (canlı konum, olay kaydı, başlat/duraklat/sürdür/iptal), bitmiş görevde tekrar oynatma |
| http://localhost:8080/swagger | REST API |
| http://localhost:8080/health/ready | Veritabanı + broker sağlık denetimi |

Telemetrinin yazıldığını görmek için:

```bash
docker exec postgres psql -U fleet -d fleet -c "SELECT vehicle_id, count(*), max(seq) FROM telemetry.samples GROUP BY 1"
```

## Çekirdek demo: bağlantı kesintisi

```bash
docker network disconnect fleet-net agent-sim-01
```

Panel ≤ 10 sn'de aracı çevrimdışı gösterir; araç örneklemeye devam eder (`docker logs -f agent-sim-01` → `offline_buffering pending=…`).

```bash
docker network connect fleet-net agent-sim-01
```

Araç yeniden bağlanır, önce olayları sonra birikmiş telemetriyi gönderir. Doğrulama:

```bash
python3 -m venv tools/.venv && tools/.venv/bin/pip install -r tools/requirements.txt
```

```bash
tools/.venv/bin/python tools/check_integrity.py --vehicle veh-01 --since 10m
```

Otomatik ölçüm (kes → bekle → bağla → boşalmayı bekle → denetle → `docs/measurements/partition-*.json`):

```bash
tools/.venv/bin/python tools/partition_test.py 300
```

`veh-01` varsayılan olarak 5 Hz örnekler (NFR-1 senaryosu); diğer araçlar 1 Hz. Faz 3'ten beri test, araç çevrimdışıyken iki komut da gönderir: 5 sn geçerli olan `expired` olmalı ve yürütülmemeli (`expired_commands_executed = 0`), uzun ömürlü olan bağlanınca yürütülmeli.

## Görev demosu

Panelden: **Görevler → Yeni görev** → plana dört kez tıkla → araç seç → **Oluştur ve ata** → araç kabul edince **Başlat**. Araç rotayı izler; bitince aynı sayfada kaydırıcıyla tekrar oynatılır.

Aynı akışın otomatik hali (3 araç çevrimiçi → 4 waypoint'lik görev oluştur, ata, başlat → ≤ 90 sn'de Completed → replay kare sayısı > 0; giriş ve alarm adımları Faz 4'te):

```bash
python3 tools/smoke.py
```

## Mesaj şemaları

MQTT mesajlarının tek kaynağı ajandaki pydantic modelleridir; JSON Schema dosyaları [`docs/schemas/`](docs/schemas/) altında. Model değişince:

```bash
cd agent && .venv/bin/python -m fleet_agent.schemas.export
```

Ajandaki test dosyaların güncel olduğunu, .NET'teki `MessageSchemaTests` sunucunun mesajlarının bu şemalara uyduğunu denetler.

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
