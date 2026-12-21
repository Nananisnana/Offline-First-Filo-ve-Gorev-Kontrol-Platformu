# Ölçümler

`tools/partition_test.py <saniye>` her çalıştığında buraya `partition-<tarih>-<süre>s.json` yazar (NFR-1).

| Alan | Anlamı |
|---|---|
| `outage_s` | Ağın gerçekten kesik kaldığı süre (`docker network disconnect` → `connect`) |
| `rate_hz` | Aracın örnekleme hızı (konteynerin `SAMPLE_INTERVAL_S` değerinden) |
| `expected` | Kesinti penceresinde (örnek zaman damgasına göre) üretilmiş örnek sayısı: `max(seq) - min(seq) + 1` |
| `expected_by_rate` | `outage_s × rate_hz` (karşılaştırma için) |
| `stored` | Pencerede veritabanına yazılmış örnek sayısı |
| `lost` | Boşluk olup aracın `DataDropped` ile bildirmediği örnek sayısı |
| `seq_gaps` | `seq - lag(seq) > 1` boşluklarının toplam örnek sayısı |
| `dups` | `count(*) - count(DISTINCT seq)` (birincil anahtar nedeniyle 0 olmalı) |
| `backlog_rows` | Kesintide üretilip bağlantı döndükten sonra gelen örnek sayısı |
| `drain_s` | Ajanın yeniden bağlandığı an (kendi günlüğü) → kesintide üretilen son örneğin veritabanına yazıldığı an |
| `agent_drain_log_s`, `agent_drain_log_rows` | Ajanın kendi ölçtüğü boşaltma (`outbox_drained` günlük satırı: bağlantı anından bekleyen ≤ 5 olana kadar) |
| `offline_detected_s` | Ağ kesildi → REST'te araç çevrimdışı (broker LWT'si; hedef ≤ 10 sn) |
| `reconnect_s` | Ağ döndü → REST'te araç çevrimiçi (ajanın üstel bekleme süresi dahil; en çok ~60 sn) |
| `expired_commands_executed` | Kesintide verilen kısa ömürlü (5 sn) komutun araçta yürütülme sayısı; 0 olmalı (ADR-10). Faz 2 dosyalarında `null` |
| `commands` | İki komutun son durumu ve ayrıntısı: kısa ömürlü (`short_*`; ajanın süre dolumunu görüp görmediği dahil) ve uzun ömürlü (`long_*`, bağlanınca yürütülmeli) |
| `nfr1` | NFR-1 ölçütleri |
| `adr10` | Komut ölçütleri: kısa komut `expired`, yürütülmedi, uzun komut `executed` |
| `passed` | `nfr1` ve `adr10` ölçütlerinin hepsi sağlandı mı |
| `env.commit`, `env.runner` | Ölçüm anındaki commit ve ortam (`local` / `github-actions`) |

CI'daki `e2e` işi aynı testi 30 sn ile her itmede çalıştırır ve dosyayı artefakt olarak saklar.

## Duman testi (Faz 3, Faz 4, Faz 5)

`tools/smoke.py --json <dosya>`: giriş → 3 araç çevrimiçi → 4 waypoint'lik görev oluştur, ata, başlat → Completed → `battery < 99` kuralı → alarm → onay → kural silinince temizlenme → tekrar oynatma. `steps` süreleri (sn) ve sayıları, `checks` ölçütleri taşır (`completed_le_90s`, `all_waypoints`, `replay_frames_gt_0`, `vehicle_moved`, `alarm_le_20s`, `alarm_acknowledged`, `alarm_cleared_on_rule_delete`). `smoke-2026-12-21.json` Faz 3 koşusu (giriş ve alarm adımları o zaman `skipped`), `smoke-2026-12-21-faz4.json` Faz 4 koşusu, `smoke-2026-12-21-faz5.json` Faz 5 koşusu (4 araç; kayıt oynatıcı adımı: `replay_only_telemetry`, `replay_assign_409`, `replay_command_unsupported`).

## Güvenlik vakaları (Faz 4, NFR-3)

`tools/smoke.py --security --json <dosya>` → `security-*.json`. Her vaka için `rejected` (istek reddedildi mi) ve `audited` (izi bulundu mu: denetim kaydı satırı, broker günlüğü ya da broker'ın yanıtı; TD-17) ve `detail`. `passed`: 8 vakanın hepsinde ikisi de doğru.

## Kopukken alarm (Faz 4 "bitti" ölçütü)

`tools/offline_alarm_test.py` → `offline-alarm-<tarih>.json`.

| Alan | Anlamı |
|---|---|
| `times.disconnected_at`, `reconnected_at` | Ağın kesildiği ve geri geldiği an (test makinesi saati) |
| `times.vehicle_occurred_at` | Ajan günlüğündeki `alarm_raised` satırının `occurred_at`'ı (araçta koşulun gerçekleştiği an) |
| `times.server_raised_at`, `server_received_at` | REST'teki alarmın `raisedAt` ve `receivedAt` alanları |
| `durations_s.raised_to_received` | Araçta oluşma → sunucuya ulaşma |
| `durations_s.delivery_after_reconnect` | Ağ dönüşü → alarmın REST'te görünmesi (ajanın üstel bekleme süresi dahil, TD-12) |
| `checks` | kopukken araçta oluştu, kopukken sunucuda yoktu, `raisedAt` araçtaki an (±1 sn), yeniden bağlanmadan önce oluştu, sonra ulaştı, ≤ 90 sn'de teslim |

## Saha → bulut senkronu (Faz 6, NFR-4)

`tools/sync_demo.py --outage <saniye>` → `sync-<tarih>-<süre>s.json` (yanında konsol çıktısı `.txt`).

| Alan | Anlamı |
|---|---|
| `outage_s` | Bulut kontrol düzleminin durdurulduğu süre |
| `field_actions` | Kesintide sahaya yapılan istekler (görev oluştur/ata/başlat, kural ekle, filo listesi) ve HTTP durumları; hepsi 2xx olmalı |
| `field_status_during_outage` | Kesintinin sonunda sahanın `GET /api/sync/status` yanıtından: son hata, art arda hata sayısı, bekleyen kayıt |
| `t0` | Kümelerin sayıldığı an; sahada `received_at`/`recorded_at` ≤ T0 olan satırlar |
| `sets_field`, `sets_cloud` | Küme başına [sayı, kimliklerin sıralı MD5'i]: telemetri `(vehicle_id, seq)`, görev ve alarm olayları `event_id`, okuma modeli (T0'a kadar olayı olan görevlerin `missions.missions`'taki kimlikleri; bulutta projeksiyonun çalıştığını gösterir), kurallar (`config_version` ve `rule_id:threshold` listesinin MD5'i) |
| `cloud_ready_s` | Bulut başlatıldı → `/health/ready` |
| `convergence_s` | Bulut başlatıldı → beş kümenin beşi bulutta sahadakiyle aynı |
| `cloud_inbound` | Bulutun `sync.inbound` özeti: akış başına kabul edilen ve yineleme sayıları |
| `checks` | saha etkilenmedi, kesintide hata bildirdi, bekleyen kayıt birikti, yakınsadı, ≤ 60 sn, kümeler aynı (kayıp ve çift 0), hata temizlendi |

`sync-2026-12-21-45s.json` (22,1 sn) ve `sync-2026-12-21-300s.json` (NFR-4 senaryosu, 6,8 sn). Yakınsama süresi kesintinin uzunluğuna değil, sahanın üstel beklemesinin evresine bağlıdır (en çok ~30 sn + aktarım). CI'daki `e2e` işi 30 sn'lik kesintiyle koşar.

## Ekran görüntüleri

`faz3-*.png`: panel üzerinden Playwright ile yürütülen görev akışı (oluşturma, yürütme, filo, tekrar oynatma, görev listesi, araç komut paneli). `faz4-*.png`: hatalı giriş, kural formu, kurallar ve araç başına uygulanan sürüm, alarmlar ve onay, araç sayfasında açık alarm, kopukken oluşan alarmlar, izleyicinin kural sayfası (düğmesiz), yönetici denetim kaydı. `partition-*-panel-*.png`: Faz 2 kesinti kanıtı. `faz5-*.png`: filoda kayıt oynatıcı, `rep-01` araç sayfası (yalnız Ping, reddedilen komut), ReplayAdapter commit'inin `git show --stat` çıktısı (NFR-2) ve iki ihlal dalının derleme / mimari test çıktısı (NFR-5; yerel çıktı, yollar repo köküne göre kısaltıldı). `faz6-*.png`: saha rozeti senkron güncelken ve kesintide, bulut filo / araç / görev listesi / görev ve tekrar oynatma sayfaları (salt okunur), `sync_demo.py` çıktıları (45 sn ve 300 sn).
