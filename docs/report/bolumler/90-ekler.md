# Ek B — REST API

Bütün uçlar `/api` altındadır. Yetki sütunu: *giriş* = herhangi bir rol, *operatör* = operatör ya da yönetici, *yönetici* = yalnız yönetici. Bulut örneğinde GET dışındaki istekler 409 alır; istisnalar giriş ve senkron toplusudur. Swagger arayüzü: `http://localhost:8080/swagger`.

| Yöntem | Yol | Yetki | Modül |
|---|---|---|---|
| POST | `/api/auth/login` | anonim | Identity |
| GET | `/api/me` | giriş | Identity |
| GET | `/api/audit` | yönetici | Identity |
| GET | `/api/vehicles` | giriş | Fleet |
| GET | `/api/vehicles/{vehicleId}` | giriş | Fleet |
| GET | `/api/vehicles/{vehicleId}/commands` | giriş | Fleet |
| POST | `/api/vehicles/{vehicleId}/commands` | operatör | Fleet |
| GET | `/api/vehicles/{vehicleId}/telemetry` | giriş | Telemetry |
| GET | `/api/vehicles/{vehicleId}/telemetry/latest` | giriş | Telemetry |
| GET | `/api/missions` | giriş | Missions |
| POST | `/api/missions` | operatör | Missions |
| GET | `/api/missions/{missionId}` | giriş | Missions |
| POST | `/api/missions/{missionId}/assign` | operatör | Missions |
| POST | `/api/missions/{missionId}/start` | operatör | Missions |
| POST | `/api/missions/{missionId}/pause` | operatör | Missions |
| POST | `/api/missions/{missionId}/resume` | operatör | Missions |
| POST | `/api/missions/{missionId}/abort` | operatör | Missions |
| GET | `/api/missions/{missionId}/replay` | giriş | Missions |
| GET | `/api/rules` | giriş | Alarms |
| GET | `/api/rules/{ruleId}` | giriş | Alarms |
| POST | `/api/rules` | operatör | Alarms |
| PUT | `/api/rules/{ruleId}` | operatör | Alarms |
| DELETE | `/api/rules/{ruleId}` | operatör | Alarms |
| GET | `/api/alarms` | giriş | Alarms |
| GET | `/api/alarms/{alarmId}` | giriş | Alarms |
| POST | `/api/alarms/{alarmId}/ack` | operatör | Alarms |
| POST | `/api/sync/batches` | API anahtarı (`X-Api-Key`) | Sync (yalnız bulut) |
| GET | `/api/sync/status` | giriş | Sync |
| POST | `/api/sync/run` | operatör | Sync (yalnız saha) |
| GET | `/api/system/info` | anonim | Host (mod ve örnek kimliği) |
| GET | `/health/ready` | anonim | Host (veritabanı + broker) |

Canlı güncellemeler SignalR hub'ından gelir (`/hubs/fleet`, JWT ile). İstemci filo grubuna ve açtığı aracın grubuna katılır.

# Ek C — MQTT sözleşmesi

Bütün konular `fleet/{vehicleId}/…` biçimindedir. Broker ACL'i her aracın yalnız kendi konularına yazmasına izin verir (NFR-3). Şemaların tek kaynağı ajandaki pydantic modelleridir; JSON Schema dosyaları `docs/schemas/` altındadır.

| Konu | Yön | QoS | Kalıcı (retained) | İçerik |
|---|---|---|---|---|
| `telemetry` | araç → sunucu | 1 | hayır | 1-200 örneklik toplu mesaj; her örnekte araç başına artan `seq` |
| `events` | araç → sunucu | 1 | hayır | Görev, alarm ve `DataDropped` olayları; her olayda `eventId` |
| `state` | araç → sunucu | 1 | evet | Durum özeti (adaptör, yetenekler, son `seq`, bekleyen outbox, uygulanan kural sürümü). Ajanın son isteği (LWT) buraya `online: false` yazar |
| `cmd` | sunucu → araç | 1 | hayır | Komut: `cmdId`, `type`, `issuedAt`, `expiresAt`, `args`. Kalıcı oturum kuyruğa alır |
| `cmd-ack` | araç → sunucu | 1 | hayır | `accepted`, `rejected`, `executed`, `failed`, `expired`, `duplicate` |
| `config` | sunucu → araç | 1 | evet | Kural kümesi + `configVersion` |

QoS 2 kullanılmaz. QoS 1 + alıcıda tekillik pratikte tam bir kez teslim sağlar.

# Ek D — Demo adımları (4 dk)

Hazırlık: `docker compose --profile replay up -d`; panelde filo sayfası ve `veh-01`; ikinci pencerede `docker logs -f agent-sim-01`. Yedek: önceden çekilmiş ekran kaydı (`docs/demo/`).

| Zaman | Eylem | Söylenen |
|---|---|---|
| 0:00 | 4 araç çevrimiçi; `veh-01` görevde | "Üç simüle araç ve bir kayıt oynatıcı; hepsi konteyner" |
| 0:20 | `docker network disconnect fleet-net agent-sim-01` | "Aracın bağlantısını kestim; araç görevine devam ediyor" |
| 0:30 | Panel ≤ 10 sn'de çevrimdışı | "Araç bağlanır, sunucu araca ulaşamaz; kopuşu broker'ın last-will mesajıyla öğrenir" |
| 0:50 | Günlükte `offline_buffering`, sonra `alarm_raised` | "Kural araçta çalıştı; alarm outbox'ta bekliyor" |
| 1:10 | Panelden kısa ömürlü `vehicle.surface` komutu | "Command deseni: komut bir nesne; kuyrukta bekliyor, süresi var" |
| 1:50 | `docker network connect fleet-net agent-sim-01` | "Bağlantı döndü" |
| 2:00 | Çevrimiçi; alarm eski zaman damgasıyla; komut `expired` | "Önce olaylar geldi; bayat komut yürütülmedi" |
| 2:20 | `python tools/check_integrity.py --vehicle veh-01 --since 5m` | "Gönderilen = saklanan, boşluk 0, kopya 0" |
| 2:40 | Grafikte boşluk yok; görev tekrar oynatılır | "Olay kaydı sayesinde görev baştan oynatılabiliyor" |
| 3:10 | `git show --stat d5c4cb5` | "Yeni araç türü: çekirdekte sıfır değişiklik. Strategy + Factory + OCP" |
| 3:40 | İhlal dalının mimari test çıktısı | "Modül sınırını delen kod birleşemiyor" |

# Ek E — Geliştirme süreci

Kod sekiz sıralı fazda yazıldı. Her faz şu ölçütlerle kapandı:

- testler yeşil;
- o fazın ADR'leri yazılmış;
- `docs/defense-notes.md`'ye "ne yaptık, neden, gözlemler, bilinen sınırlamalar" eklenmiş;
- commit atılmış ve etiketlenmiş.

| Etiket | Faz | Bitti ölçütü |
|---|---|---|
| `v0.0` | 0 Hazırlık | Derleme, mimari testler, CI yeşil |
| `v0.1` | 1 Yürüyen iskelet | 3 araç panelde |
| `v0.2` | 2 Outbox + canlı + kesinti | 5 dk kesinti: kayıp 0, boşluk 0, kopya 0 |
| `faz-3` | 3 Görevler | Görev oluştur → ata → başlat → Completed → tekrar oynat; bayat komut `expired` |
| `v0.3` | 4 Kurallar + alarmlar + kimlik | Kopukken alarm doğru zaman damgasıyla; güvenlik 8/8 |
| `v0.4` | 5 İkinci adaptör + mimari kanıtlar | NFR-2 ve NFR-5 kanıtları |
| `v0.5` | 6 Senkron | NFR-4: 5 dk bulut kesintisi, ≤ 60 sn'de eşit |
| `v1.0` | 7 UML + rapor + sunum | Teslim paketi |
