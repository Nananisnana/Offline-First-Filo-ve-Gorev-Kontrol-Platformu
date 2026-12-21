# Problem tanımı ve gereksinim analizi

*Rubrik: Problem tanımı ve gereksinim analizi (%5).*

## Problem, amaç, kapsam

**Problem.** Otonom araç filolarını (su altı aracı, kara robotu) izleyen platformlar çoğunlukla sürekli ağ bağlantısı varsayar. Sahada bağlantı sık kesilir: araç su altına iner, havuzun öbür ucuna gider, telsiz menzil dışına çıkar. Kesinti sırasında üç şey bozulur:

- telemetri kaybolur;
- alarmlar üretilmez, çünkü kurallar sunucuda çalışır;
- kesintide verilmiş komutlar sonradan, bayatlamış halde yürütülür.

**Amaç.** Bağlantı kesintisinde çalışmaya devam eden, bağlantı gelince veriyi kayıpsız ve kopyasız aktaran bir filo izleme, görev yönetimi ve alarm platformu geliştirmek. Bunu yaparken mimari ve tasarım kararlarını gerekçeleriyle belgelemek.

**Kapsam içi.** Simüle araç ajanı, mesaj aracısı (broker), kontrol düzlemi (sunucu), web paneli ve saha → bulut tek yönlü veri aktarımı.

**Kapsam dışı (bilinçli).** Gerçek donanım, kamera ve görüntü işleme, uzaktan yazılım güncelleme, çok kiracılı kullanım, mobil istemci, TLS, e-posta ve webhook bildirimi.

**Tamamen sanal çalışma.** Donanım olmadığı için her gerçek dünya öğesinin yazılımda bir karşılığı vardır:

| Gerçek dünyada | Projedeki karşılığı |
|---|---|
| Araç | `fleet-agent` çalıştıran bir Docker konteyneri; fizik `SimAdapter` içinde hesaplanır |
| Farklı araç türü | `ReplayAdapter`: kayıtlı bir CSV telemetri dosyasını oynatır |
| Araç–istasyon telsiz bağlantısı | Docker ağı `fleet-net` |
| Bağlantı kesintisi | `docker network disconnect fleet-net agent-sim-01` |
| Saha istasyonu / bulut | Aynı makinede iki ayrı compose projesi |

## Aktörler

| Aktör | Tür | Açıklama |
|---|---|---|
| İzleyici | İnsan | Filoyu, telemetriyi, görevleri ve alarmları yalnız görüntüler |
| Operatör | İnsan | İzleyicinin yaptıklarına ek olarak görev oluşturur ve yürütür, kural tanımlar, alarm onaylar, komut gönderir |
| Yönetici | İnsan | Operatörün yaptıklarına ek olarak denetim kaydını inceler |
| Araç (ajan) | Sistem | Telemetri üretir, kuralları yerelde değerlendirir, komut yürütür |
| Bulut örneği | Sistem | Saha örneğinden aktarılan veriyi kabul eder ve salt okunur gösterir |

## İşlevsel gereksinimler

Son sütun gereksinimin nerede karşılandığını ve kanıtını gösterir.

| ID | Gereksinim | Use case | Karşılanma |
|---|---|---|---|
| FR-01 | E-posta ve parolayla giriş; role göre yetki | UC-01 | JWT, üç rol; yanlış parola 401 + denetim kaydı |
| FR-02 | Bağlanan araç otomatik kaydedilir; çevrimiçi/çevrimdışı ≤ 10 sn'de görünür | UC-02 | Broker LWT; ölçüm 7,7 sn |
| FR-03 | Telemetri (batarya, derinlik, yön, hız, konum, sıcaklık) canlı grafikte | UC-03 | SignalR, araç sayfası |
| FR-04 | Havuz planında waypoint'lerle görev oluşturma | UC-04 | `/missions/new` |
| FR-05 | Görevi araca atama; araç kabul eder | UC-05 | `mission.assign` komutu, `MissionAccepted` |
| FR-06 | Görevi başlat, duraklat, sürdür, iptal et | UC-06 | State deseni, 409 ile korunur |
| FR-07 | Görev ilerlemesi canlı | UC-07 | `WaypointReached` olayları |
| FR-08 | Biten görevi zaman kaydırıcısıyla tekrar oynatma | UC-08 | `GET /api/missions/{id}/replay` |
| FR-09 | Eşik tabanlı alarm kuralı; araçlara iletilir | UC-09 | Kalıcı (retained) `config` mesajı |
| FR-10 | Araç kuralı yerelde değerlendirir; bağlantı yokken de alarm üretir | UC-16 | Kopukken alarm testi |
| FR-11 | Alarmlar oluştukları andaki zaman damgasıyla listelenir; onaylanır | UC-10, UC-11 | `raisedAt` = araçtaki an |
| FR-12 | Acil komut (dur, yüzeye çık); geçerlilik süresi var | UC-12 | `expiresAt` |
| FR-13 | Bağlantı yokken kalıcı biriktirme, sonra sıralı aktarım | UC-15 | SQLite outbox |
| FR-14 | Süresi dolmuş komut yürütülmez; aynı komut iki kez yürütülmez | UC-17 | Partition testi: 0 kez yürütüldü |
| FR-15 | Her değişiklik işlemi denetim kaydına yazılır | UC-13 | `identity.audit` |
| FR-16 | Saha telemetri ve olayları buluta aktarır; bulut yokken saha tam çalışır | UC-18 | Sync modülü, NFR-4 ölçümü |

## İşlevsel olmayan gereksinimler (kalite senaryoları)

Hedefler tek laptopta, 3-4 simüle araçla ölçülmüştür. Son sütun ölçüm sonucudur; ayrıntı Bölüm 6'da.

| ID | Kalite | Senaryo | Ölçüt | Sonuç |
|---|---|---|---|---|
| NFR-1 | Erişilebilirlik | Aracın ağı 5 dk kesilir; araç 5 Hz üretmeye devam eder | Kayıp 0, kopya 0, boşluk 0; çevrimdışı ≤ 10 sn; 1.500 örnek ≤ 30 sn'de boşalır; süresi dolmuş komut 0 kez yürütülür | **Geçti**: 1.500/1.500, 0/0/0; 7,7 sn; 0,29 sn; 0 |
| NFR-2 | Değiştirilebilirlik | Yeni araç türü (kayıt oynatıcı) eklenir | Adaptör, kayıt, compose ve testler dışında 0 dosya değişir | **Geçti**: tek commit, 7 dosya, çekirdekte 0 |
| NFR-3 | Güvenlik | Bir araç başka aracın konusuna yazar; izleyici değişiklik dener; anahtarsız senkron | 8 negatif vakanın 8'i reddedilir ve izi kalır | **Geçti**: 8/8 |
| NFR-4 | Erişilebilirlik (saha/bulut) | Bulut 5 dk kapalı; sahada çalışma sürer | Sahada hata 0; bulut açıldıktan ≤ 60 sn sonra kümeler eşit; kopya 0 | **Geçti**: 6,8 sn, 5/5 küme |
| NFR-5 | Bakım yapılabilirlik | Geliştirici modül sınırını ihlal eder | Derleme ya da mimari test başarısız olur | **Geçti**: CS0234 ve A1 kırmızı |

## Kısıtlar

| Grup | Kısıt |
|---|---|
| İş | Tek kişi; teslime üç hafta |
| Teknik | Donanım yok, her şey Docker konteynerinde. Gösterim laptopu Windows 11 + Docker Desktop |
| Yasal | Kullanıcı hesaplarında yalnız e-posta tutulur. MediatR ve FluentAssertions 8 ticari lisanslı olduğu için kullanılmadı |
| Operasyon | Sahada internet yok varsayımı; tek makine; demo `docker compose up` ile tek komutta kalkar |
