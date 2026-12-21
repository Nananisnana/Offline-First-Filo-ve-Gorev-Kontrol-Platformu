# fleet-control — Offline-First Filo ve Görev Kontrol Platformu

YMH 311 Yazılım Tasarımı ve Mimarisi dönem projesi. Otonom araç filoları için filo izleme, görev yönetimi ve alarm platformu; araçlar tamamen simüle edilir.

**Ana iddia:** Araç ile istasyon arasındaki bağlantı kesildiğinde araç çalışmaya ve veri biriktirmeye devam eder; bağlantı gelince veri kayıpsız ve kopyasız aktarılır.

> Durum: **Faz 6 (saha → bulut senkronu)** tamamlandı: aynı kontrol düzlemi `MODE=cloud` ile salt okunur bulut örneği olarak çalışır; saha beş akışı (telemetri, görev olayları, alarm olayları, araçlar, kurallar) imleçle ve yinelemeye dayanıklı biçimde buluta iter. 300 sn bulut kesintisinden sonra bulut 6,8 sn'de sahayla birebir aynı (NFR-4, ADR-07). Faz 5'ten: kayıt oynatıcı (`rep-01`) tek commit'te, çekirdeğe dokunmadan eklendi; modül sınırını delen kodun önce derleyicide, sonra mimari testte yakalandığı iki demo dalı var. Faz 4'ten: kurallar araçta değerlendirilir, bağlantı kesikken oluşan alarm oluştuğu anın zaman damgasıyla gelir; giriş JWT ve üç rolle, her değişiklik denetim kaydında. Faz 3'ten: görevler olay kaydından tekrar oynatılır, komutlar geçerlilik süresiyle teslim edilir. Faz 2'den: araç ağı kesilince veriyi SQLite outbox'ta biriktirir, bağlanınca kayıpsız boşaltır. Ölçümler [`docs/measurements/`](docs/measurements/) klasöründe. İlerleme ve kararlar: [`docs/defense-notes.md`](docs/defense-notes.md), [`docs/architecture.md`](docs/architecture.md), [`docs/adr/`](docs/adr/), veri modeli [`docs/diagrams/er.md`](docs/diagrams/er.md).

## Depo düzeni

| Klasör | İçerik |
|---|---|
| `control-plane/` | .NET 10 kontrol düzlemi: Host + SharedKernel + Contracts + 6 modül + testler |
| `agent/` | Python 3.12 araç ajanı (`fleet_agent`) |
| `panel/` | Next.js web paneli |
| `sim/` | Simülasyon senaryoları ve kayıtlı telemetri |
| `deploy/` | Mosquitto yapılandırması |
| `tools/` | Bütünlük denetimi, partition testi, duman + güvenlik testi, kopukken alarm testi, senkron gösterimi |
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
| http://localhost:3000 | Panel. Kullanıcılar `admin@fleet.local`, `operator@fleet.local`, `viewer@fleet.local`; parolaları `.env`'deki `SEED_*_PASSWORD` değerleri |
| http://localhost:3000/alarms | Alarmlar: araçta oluşma ve sunucuya ulaşma anı, gecikme, onay (operatör) |
| http://localhost:3000/rules | Kurallar: tablo, oluşturma/düzenleme, araç başına uygulanan kural sürümü |
| http://localhost:3000/audit | Denetim kaydı (yalnız yönetici) |
| http://localhost:3000/vehicles/veh-01 | Araç sayfası: canlı grafikler, çevrimdışı aralık gri bant, komut paneli (dur, yüzeye çık, ping) ve komut geçmişi |
| http://localhost:3000/missions | Görevler: liste, yeni görev (plana tıklayarak waypoint), ayrıntı (canlı konum, olay kaydı, başlat/duraklat/sürdür/iptal), bitmiş görevde tekrar oynatma |
| http://localhost:8080/swagger | REST API ("Authorize" düğmesine `POST /api/auth/login` yanıtındaki jeton) |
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

Aynı akışın otomatik hali, duman testi (giriş → 3 araç çevrimiçi → 4 waypoint'lik görev oluştur, ata, başlat → ≤ 90 sn'de Completed → `battery < 99` kuralı → ≤ 20 sn'de alarm → onay → kural silinince alarm temizlenir → replay kare sayısı > 0). Araçlar parolaları ortamdan ya da `.env`'den okur:

```bash
python3 tools/smoke.py
```

## Kural ve alarm demosu (Faz 4)

Panelden: **Kurallar → Yeni kural** (ör. `battery_pct < 90`, süre 5 sn) → **Kaydet**. Alttaki "Araçlarda uygulanan sürüm" birkaç saniyede yeni sürüme döner; koşulu sağlayan araçlar için **Alarmlar**'da satır belirir, menüde onay bekleyen sayısı görünür, **Onayla** ile onaylanır.

Bağlantı kesikken alarm (asıl iddia): `veh-01` düşük batarya senaryosuyla başlatılır, ağı kesilir, kural araçta tetiklenir; ağ dönünce alarm panelde **araçta oluştuğu anla** görünür ("çevrimdışıyken oluştu"). Otomatik hali (~3 dk; sonuç `docs/measurements/offline-alarm-*.json`):

```bash
tools/.venv/bin/python tools/offline_alarm_test.py
```

Elle yapmak için önce aracı senaryoyla yeniden oluşturun, sonra yukarıdaki gibi ağı kesin ve ~80 sn sonra geri bağlayın:

```bash
VEH01_SCENARIO=low_battery.yaml docker compose up -d --no-build --force-recreate agent-sim-01
```

Güvenlik vakaları (NFR-3: başka aracın konusuna yazma, yanlış parola, izleyicinin 5 değişiklik ucu, anahtarsız senkron; hepsi reddedilmeli ve izi bulunmalı):

```bash
python3 tools/smoke.py --security
```

## Kayıt oynatıcı ve mimari kanıtlar (Faz 5)

Dördüncü araç `rep-01` kayıtlı bir CSV'yi oynatır (`sim/recordings/pool_run_01.csv`); yalnız telemetri yeteneği vardır, panelde komut düğmesi olarak yalnız Ping görünür:

```bash
docker compose --profile replay up -d --build
```

Yeni araç türünün çekirdeği değiştirmediğinin kanıtı (NFR-2): ReplayAdapter commit'inde `adapters/`, `sim/recordings/`, compose ve testler dışında dosya yok.

```bash
git log --grep "ReplayAdapter" --format=%h -1 | xargs git show --stat
```

Modül sınırı ihlali (NFR-5) ana dala birleştirilmeyen iki dalda: `demo/boundary-violation` derlenmez (CS0234), `demo/boundary-violation-archtest` derlenir ama mimari test A1 kırmızıya döner.

```bash
git switch demo/boundary-violation-archtest && cd control-plane && dotnet test --filter "FullyQualifiedName~Architecture"
```

## Saha → bulut senkronu (Faz 6)

Bulut örneği ayrı bir compose projesidir (PostgreSQL 5433, kontrol düzlemi 8081, panel 3001). Saha `.env`'deki `SYNC_CLOUD_URL` adresine `SYNC_API_KEY` ile gönderir; bulut aynı anahtarı bekler.

```bash
docker compose -f docker-compose.cloud.yml up -d --build
```

| Adres | Ne |
|---|---|
| http://localhost:3001 | Bulut paneli: BULUT etiketi, salt okunur bant, değişiklik düğmeleri yok; üst çubukta "Son senkron X önce" |
| `GET :8081/api/sync/status` | Bulutun aldıkları: akış × saha örneği, toplu sayısı, kabul ve yineleme (giriş gerekir; Swagger: http://localhost:8081/swagger) |
| `GET :8080/api/sync/status` | Sahanın durumu: akış başına imleç, bekleyen kayıt, son hata, bir sonraki deneme (giriş gerekir) |

Saha panelinin üst çubuğundaki rozet senkronun durumunu gösterir ("Senkron güncel" / "Senkron hatası · N bekliyor"). Bulut kurulmadıysa rozet kırmızı kalır, saha etkilenmez; senkronu tamamen kapatmak için `.env`'de `SYNC_CLOUD_URL=` boş bırakılır.

Kesinti gösterimi (NFR-4): bulutu durdurur, kesintide sahada görev ve kural oluşturur, bulutu başlatır, iki taraftaki kümeler birebir aynı olana kadar geçen süreyi ölçer.

```bash
python tools/sync_demo.py --outage 300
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
