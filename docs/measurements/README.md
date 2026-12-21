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

## Duman testi (Faz 3)

`tools/smoke.py --json <dosya>`: 3 araç çevrimiçi → 4 waypoint'lik görev oluştur, ata, başlat → Completed → tekrar oynatma. `steps` süreleri (sn) ve sayıları, `checks` ölçütleri taşır (`completed_le_90s`, `all_waypoints`, `replay_frames_gt_0`, `vehicle_moved`). Giriş ve alarm adımları Faz 4'e kadar `skipped`.

## Ekran görüntüleri

`faz3-*.png`: panel üzerinden Playwright ile yürütülen görev akışı (oluşturma, yürütme, filo, tekrar oynatma, görev listesi, araç komut paneli). `partition-*-panel-*.png`: Faz 2 kesinti kanıtı.
