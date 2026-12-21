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
| `expired_commands_executed` | Kesintide verilen kısa ömürlü komutun yürütülme sayısı (Faz 3'te eklenecek; şimdilik `null`) |
| `nfr1`, `passed` | NFR-1 ölçütleri ve hepsinin sağlanıp sağlanmadığı |
| `env.commit`, `env.runner` | Ölçüm anındaki commit ve ortam (`local` / `github-actions`) |

CI'daki `e2e` işi aynı testi 30 sn ile her itmede çalıştırır ve dosyayı artefakt olarak saklar.
