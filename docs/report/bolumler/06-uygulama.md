# Uygulama ve doğrulama

*Rubrik: Çalışabilirlik ve kod kalitesi (%5).*

## Teknoloji yığını ve çalıştırma

| Parça | Teknoloji | Boyut |
|---|---|---|
| Ajan | Python 3.12, asyncio, aiomqtt, pydantic v2, aiosqlite | 2.823 satır + 1.892 satır test |
| Broker | Eclipse Mosquitto 2 (MQTT 5), araç başına kullanıcı + ACL | — |
| Kontrol düzlemi | .NET 10, ASP.NET Core, EF Core + Npgsql, MQTTnet, SignalR, DbUp, FluentValidation | 153 dosya, 7.371 satır + 3.368 satır test |
| Veritabanı | PostgreSQL 17, modül başına şema | — |
| Panel | Next.js 16, React 19, TanStack Query, SignalR istemcisi, Tailwind 4 | 3.431 satır |
| Araçlar | Python: kesinti testi, bütünlük denetimi, duman ve güvenlik testi, senkron gösterimi, diyagram denetimi | 2.000 satır civarı |

Bütün sistem tek komutla kalkar. Gereken yalnız Docker'dır:

```
cp .env.example .env
docker compose --profile replay up -d --build
```

Sonra panel `http://localhost:3000`'dedir. Parolalar ve API anahtarları `.env`'dedir; repoda yalnız `.env.example` vardır. Bulut örneği ayrı bir compose projesidir:

```
docker compose -f docker-compose.cloud.yml up -d --build
```

## Testler

| Takım | Sayı | İçerik |
|---|---|---|
| .NET birim + mimari + sözleşme + entegrasyon | 234 | Alan sınıfları (State geçişleri, komut durumları, alarm), uygulama servisleri (sahte repository'lerle), mimari kurallar A1-A5, mesaj şeması sözleşmesi, API ve senkron entegrasyon testleri (Testcontainers ile gerçek PostgreSQL; senkronda iki veritabanı ve iki kontrol düzlemi örneği) |
| Ajan (pytest) | 130 | Outbox (tavan, öncelik, çökme sonrası açılış), uplink, kural motoru (saf fonksiyon, saatsiz), komutlar (tekrar, süre, yetenek), adaptör sözleşme testleri (registry'deki her adaptöre parametrik), şema dışa aktarımı |
| Statik denetimler | — | .NET `TreatWarningsAsErrors`; ruff, mypy, import-linter (P1-P3); panelde TypeScript, ESLint, Prettier; `check_diagrams.py` |
| Uçtan uca (CI `e2e` işi) | 6 betik | Bütün yığın konteynerlerde kalkar: duman testi, 30 sn kesinti testi, güvenlik vakaları, kopukken alarm, bütünlük denetimi, 30 sn senkron gösterimi |

## Ölçümler

Bütün ölçümler betikle alınmış ve JSON olarak `docs/measurements/` altında saklanmıştır. Her dosya ölçüm anındaki commit'i taşır.

| Gereksinim | Betik | Sonuç |
|---|---|---|
| NFR-1 (5 dk kesinti) | `partition_test.py 300` | Beklenen 1.500, saklanan 1.500; kayıp 0, boşluk 0, kopya 0; çevrimdışı 7,7 sn'de görüldü; yeniden bağlanma 4,9 sn; boşaltma 0,29 sn |
| NFR-1 (komut) | `partition_test.py 30` | Kesintide verilen 5 sn ömürlü komut `expired`, **0 kez yürütüldü**; uzun ömürlü komut `executed` |
| NFR-2 | `git show --stat d5c4cb5` | 7 dosya: adaptör, registry'de 2 satır, kayıt, compose, testler; çekirdekte 0 |
| NFR-3 | `smoke.py --security` | 8 vakanın 8'i reddedildi ve her birinin izi bulundu (denetim kaydı ya da broker günlüğü) |
| NFR-4 (5 dk bulut kesintisi) | `sync_demo.py --outage 300` | Kesintide sahada 5 istek, hepsi 2xx; bulut açıldıktan **6,8 sn** sonra 5/5 küme birebir aynı (telemetri 37.385 satır) |
| NFR-5 | İki ihlal dalı | CS0234; A1 kırmızı |
| FR-10, FR-11 | `offline_alarm_test.py` | Alarm ağ kesikken araçta oluştu; sunucudaki `raisedAt` araçtaki anla aynı; ulaşma 67,4 sn sonra |
| Ana akış | `smoke.py` | 4 araç çevrimiçi; 4 waypoint'lik görev 16,6 sn'de Completed; kural 0,5 sn'de araçlarda; alarm 0,5 sn'de geldi; tekrar oynatma 115 kare |

![Şekil 6.1 — Kesinti testinde araç sayfası. Solda kesinti sırasında: araç çevrimdışı, grafik durdu. Sağda boşaltmadan sonra: kesinti aralığı eski zaman damgalı verilerle doldu, boşluk yok.](img/partition-panel.png){width=100%}

## Hata yönetimi

| Durum | Davranış |
|---|---|
| Geçersiz istek | FluentValidation, alan adıyla 400 (ProblemDetails) |
| İzin verilmeyen durum geçişi | State deseni → `InvalidMissionTransitionException` → 409 |
| Eşzamanlı güncelleme | Olay deposunda beklenen sürüm; çakışmada 409 |
| Yetki | Jetonsuz istek 401, yetersiz rol 403; her 403 denetim kaydına (`access.denied`) |
| Bulutta yazma isteği | `CloudReadOnlyFilter` → 409 "Bulut örneği salt okunur" |
| Broker veya veritabanı yok | `/health/ready` kırmızı; MQTT yayıncısı bağlantıyı yeniden kurar; komut 3 sn'de broker'a ulaşmadıysa yeniden yayınlanır |
| Yinelenen mesaj | Telemetri `(vehicle_id, seq)`, olaylar `event_id`, komutlar `cmdId`, senkron toplusu satır düzeyinde tekil |
| Bozuk mesaj | Ajan: geçersiz `config` yok sayılır, eski kural kümesi sürer. Sunucu: bozuk mesaj günlüğe yazılır ve atlanır, alım durmaz |
| Ajan çökmesi | Outbox ve sayaçlar diskte; olay ile kural durumu aynı işlemde |
| Bulut ulaşılamaz | İmleç yerinde kalır; 1-2-4-8-16-30 sn bekleme; panel rozeti kırmızı, bekleyen kayıt sayısını gösterir |
