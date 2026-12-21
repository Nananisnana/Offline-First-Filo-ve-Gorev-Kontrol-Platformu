# UML diyagramları

*Rubrik: UML Class Diagram (%10), UML Use Case Diagram (%5).*

Notlanan diyagramlar PlantUML ile çizilmiştir (`docs/diagrams/*.puml`; SVG ve PNG repoda). Sıra, ER ve bileşen diyagramları Mermaid ile Markdown içindedir.

## Use case diyagramı

Sistem sınırı "Filo Kontrol Platformu" dikdörtgenidir. Aktörler sınırın dışındadır: solda insanlar, sağda sistemler. Operatör İzleyici'den, Yönetici Operatör'den genelleme ile türer; bu yüzden İzleyici'nin her use case'ini Operatör ve Yönetici de yapabilir. Kod tarafında bu, rol politikalarının kapsayıcılığıdır (`viewer` ⊂ `operator` ⊂ `admin`).

![Şekil 4.1 — Use case diyagramı: 5 aktör, 19 use case, «include» ve «extend»](../diagrams/uc-use-case.png){width=56%}

| ID | Use case | Birincil aktör | İlişki | Gerçekleyen |
|---|---|---|---|---|
| UC-01 | Giriş yap | İzleyici | UC-02..13 «include» UC-01 | `AuthController` |
| UC-02 | Filoyu izle | İzleyici | | `/fleet`, `VehiclesController` |
| UC-03 | Araç telemetrisini canlı izle | İzleyici | | `/vehicles/[id]`, SignalR |
| UC-04 | Görev oluştur | Operatör | | `/missions/new` |
| UC-05 | Görevi araca ata | Operatör | «include» UC-12a | `MissionService.AssignAsync` |
| UC-06 | Görevi başlat / duraklat / sürdür / iptal et | Operatör | «include» UC-12a | State deseni |
| UC-07 | Görev ilerlemesini izle | İzleyici | | `/missions/[id]` |
| UC-08 | Görevi tekrar oynat | İzleyici | «extend» UC-07 [görev bitmişse] | `GET …/replay` |
| UC-09 | Alarm kuralı tanımla | Operatör | | `/rules`, `RulesController` |
| UC-10 | Alarmları görüntüle | İzleyici | | `/alarms` |
| UC-11 | Alarmı onayla | Operatör | «extend» UC-10 [alarm açıksa] | `Alarm.Acknowledge` |
| UC-12 | Acil komut gönder (dur, yüzeye çık) | Operatör | «include» UC-12a | `VehicleCommandsController` |
| UC-12a | Araca komut ilet | (iç) | Araç ikincil aktör | `ICommandDispatcher` |
| UC-13 | Denetim kaydını incele | Yönetici | | `/audit` |
| UC-14 | Telemetri gönder | Araç | | `Sampler`, `Uplink` |
| UC-15 | Çevrimdışıyken biriktir ve sonra aktar | Araç | «extend» UC-14 [bağlantı yoksa] | `Outbox`, `Drainer` |
| UC-16 | Kuralı yerelde değerlendir ve alarm üret | Araç | | `RuleEngine`, `RuleRunner` |
| UC-17 | Komutu yürüt ve onayla | Araç | | `CommandExecutor` |
| UC-18 | Saha verisini eşitle | Bulut örneği | | Sync modülü |

### Senaryo: UC-05 Görevi araca ata

| | |
|---|---|
| **Aktörler** | Operatör (birincil), Araç (ikincil, UC-12a üzerinden) |
| **Ön koşul** | Operatör giriş yapmış. Görev Draft durumunda. Araç kayıtlı ve `mission` yeteneği var |
| **Son koşul** | Görev Assigned, araç kabul edince Accepted. Komut kaydı ve denetim kaydı yazılmış |

**Ana akış**

1. Operatör görev sayfasında aracı seçer ve "Ata"ya basar → `POST /api/missions/{id}/assign`.
2. Sunucu rolü denetler (operatör politikası). Görevi olay akışından yükler; `Draft.EnsureCanAssign()` izin verir.
3. `IVehicleDirectory.FindAsync` aracı bulur; yetenek listesinde `mission` vardır.
4. `Mission.Assign` bir `MissionAssigned` olayı üretir. Olay, beklenen sürümle olay kaydına eklenir.
5. `ICommandDispatcher.SendAsync(mission.assign, ttl = 60 sn)`. Komut `pending` kaydedilir, MQTT'ye yayınlanır, `sent` olur. Denetim kaydına `mission.assign` yazılır. Yanıt: 202.
6. Ajanda `CommandExecutor` dört denetimi yapar (tekrar, süre, tür, yetenek). `MissionAssignCommand.run` görevi yükler.
7. Araç `MissionAccepted` olgusunu `events` konusuna gönderir. Sunucu olguyu `ApplyFact` ile uygular → Accepted. `MissionStateChanged` SignalR ile panele gider.

**Alternatif akışlar**

- **2a.** Görev Draft değilse → 409 ("Geçersiz durum geçişi").
- **3a.** Araç yoksa → 400. Aracın `mission` yeteneği yoksa (kayıt oynatıcı `rep-01`) → 409 ("Araç görev yürütemez").
- **5a.** Araç çevrimdışıysa komut broker'daki kalıcı oturumda bekler. Araç 60 sn içinde bağlanırsa akış 6'dan sürer. Bağlanmazsa komut `expired` olur ve görev Assigned'da kalır; operatör iptal edip yeniden atar (TD-16).
- **6a.** Araç başka görevi yürütüyorsa komut `failed` (`busy`) onayı alır; araç sayfasındaki komut geçmişinde görünür.

### Senaryo: UC-15 Çevrimdışıyken biriktir ve sonra aktar

| | |
|---|---|
| **Aktörler** | Araç (birincil) |
| **Ön koşul** | Ajan çalışıyor, outbox açık. Araç telemetri gönderiyor (UC-14) |
| **Tetik** | Broker bağlantısı kopar |
| **Son koşul** | Kesintide üretilen her örnek ve olay sunucuda tam bir kez var |

**Ana akış**

1. Bağlantı kopar. Broker, ajanın son isteğini (LWT) `state` konusuna yazar (`online: false`). Sunucu aracı çevrimdışı işaretler, panel çevrimdışı bandını gösterir (ölçüm: 7,7 sn).
2. `Sampler` örneklemeye devam eder. Her örnek artan `seq` ile outbox'a yazılır. Kural olayları da outbox'a yazılır (UC-16).
3. `Uplink` üstel beklemeyle (1 → 60 sn) yeniden bağlanmayı dener.
4. Bağlantı döner. Ajan `state` (`online: true`) yayınlar. `Drainer` outbox'ı boşaltır: önce olaylar (toplu en çok 50), sonra telemetri (toplu en çok 200). Broker onayı (PUBACK) gelen kayıtlar `acked` işaretlenir ve silinir.
5. Sunucu telemetriyi `ON CONFLICT (vehicle_id, seq) DO NOTHING` ile, olayları `event_id` tekilliğiyle yazar. Panel grafiği kesinti aralığını doldurur.

**Alternatif akışlar**

- **2a.** Outbox telemetri tavanına ulaşırsa en eski telemetri silinir ve bir `DataDropped` olayı üretilir. Sunucu aralığı `dropped_ranges`'e yazar, panel gri bant gösterir. Olaylar silinmez.
- **4a.** Boşaltma sırasında bağlantı yeniden koparsa onaylanmamış kayıtlar sonra yeniden gönderilir; sunucudaki tekillik çifti önler.
- **4b.** Ajan süreci çökerse yeniden açılışta outbox ve `seq` sayacı diskten okunur; numaralandırma kaldığı yerden sürer.

**Ölçüm (NFR-1).** 300 sn kesintide 1.500 örnek üretildi, 1.500'ü saklandı. Kayıp 0, sıra boşluğu 0, kopya 0. Birikmiş veri 0,29 sn'de boşaldı.

### Senaryo: UC-16 Kuralı yerelde değerlendir ve alarm üret

| | |
|---|---|
| **Aktörler** | Araç (birincil); Operatör kuralı tanımlamıştır (UC-09) |
| **Ön koşul** | Ajan son kural kümesini (`config`, sürüm N) uygulamış ve panelde "sürüm N uygulandı" görünüyor |
| **Son koşul** | Alarm sunucuda, araçta oluştuğu andaki zaman damgasıyla var |

**Ana akış**

1. Her örnekte `RuleRunner`, `RuleEngine.evaluate(rule, state, sample)`'ı çağırır. Bu saf bir fonksiyondur ve zaman olarak örneğin kendi zaman damgasını kullanır.
2. Koşul `forSeconds` boyunca doğru kalır → `AlarmRaised` olayı (`occurredAt` = örneğin zamanı). Olay ve kural durumu outbox'a **tek işlemde** yazılır.
3. Kuralda güvenli eylem varsa (`stop`, `surface`) ve adaptör `SafeActionExecutor`'ı gerçekliyorsa eylem uygulanır.
4. Olay hemen ya da bağlantı dönünce gönderilir (UC-15). Sunucuda `Alarm` olay kaydına eklenir. Okuma modelinde `raised_at` araçtaki an, `received_at` sunucuya ulaşma anıdır. SignalR ile panele gider.
5. Koşul kalkınca araç `AlarmCleared` gönderir.

**Alternatif akışlar**

- **2a.** `cooldownSeconds` dolmadan aynı kural yeniden tetiklenmez.
- **3a.** Adaptörde güvenli eylem yoksa (kayıt oynatıcı) alarm yine üretilir, eylem uygulanmaz.
- **4a.** Kural silinirse araç açık alarmı `rule_removed` nedeniyle temizler.
- **4b.** Geçersiz bir `config` gelirse yok sayılır, eski kural kümesi sürer.

**Ölçüm.** Ağ kesikken araç alarmı ürettiğinde sunucuda alarm yoktu. Bağlantı dönünce gelen alarmın `raisedAt` değeri araçtaki anla milisaniyesine kadar aynıydı; araçta oluşma ile sunucuya ulaşma arası 67,4 sn ölçüldü.

## Sınıf diyagramları

Her sınıf diyagramı şunları gösterir:

- görünürlük işaretli nitelikler ve tipleri;
- parametre ve dönüş tipli metotlar;
- ilişki türleri: kalıtım, gerçekleme, bileşim, toplama, ilişki, bağımlılık;
- ilişki uçlarında çokluk.

**Koda karşı doğrulama.** `tools/check_diagrams.py` her diyagramdaki tipleri, üyeleri ve kalıtım/gerçekleme kenarlarını koda karşı denetler ve CI'da koşar. Son durum: CD-1'de 25 tip ve 158 üye, CD-2'de 31 tip ve 96 üye, CD-3'te 17 tip ve 85 üye; tutarsızlık 0. Denetim ilk koşusunda iki kayma buldu:

- `MissionCommand` diyagramda soyuttu, kodda değildi. Kod düzeltildi: `run` artık `@abstractmethod`.
- `SafeActionCommand` diyagramda soyut çizilmişti, kodda somuttu. Bunda diyagram düzeltildi.

**CD-1 — Kontrol düzlemi alan modeli (Şekil 4.2).** Modüller paket çerçeveleriyle gösterilmiştir. Paketler arasında yalnız kimlik değeri taşınır (`vehicleId`, `ruleId`). Noktalı ilişki çizgileri bu "kimlikle ilişki"yi gösterir; bir modül başka modülün sınıfını görmez (A1, A4). Plandan sapmalar diyagramdaki notta yazılıdır: `Rule` sınıfının adı `AlarmRule` oldu; `Alarm.Clear` metodu yok, çünkü temizlenme araçtan gelen bir olgudur; `AuditEntry` bir alan sınıfı değildir, denetim kaydını Contracts'taki `IAuditWriter` yazar.

**CD-2 — Araç ajanı (Şekil 4.3).** `AgentRuntime` bileşim köküdür: bütün bileşenlerin ömrüne sahiptir (bileşim, 1—1). Bileşenler arasındaki ilişkiler veri akışını gösterir: herkes outbox'a yazar, yalnız `Drainer` okur. Strategy, Factory ve Command desenleri not kutularıyla işaretlenmiştir.

**CD-3 — State deseni (Şekil 4.4).** `Mission` → `MissionState` çokluğu 0..* — 1'dir. Durum nesneleri paylaşılan tekil örnekler olduğu için birçok görev aynı `RunningState` nesnesini gösterebilir. Diyagramdaki tablo her durumda izin verilen operatör işlemlerini gösterir; olayların götürdüğü durumları gösteren durum diyagramı Şekil 3.4'tedir.

![Şekil 4.2 — CD-1: Kontrol düzlemi alan modeli](../diagrams/cd1-domain.png)

![Şekil 4.3 — CD-2: Araç ajanı (fleet_agent)](../diagrams/cd2-agent.png)

![Şekil 4.4 — CD-3: Görev, State deseni](../diagrams/cd3-mission-state.png)

## Sıra, dağıtım ve veri diyagramları

Dağıtım diyagramı Şekil 2.1'de, bileşen diyagramı Şekil 2.2'dedir. Sıra diyagramlarının kaynağı `docs/diagrams/seq-*.md` içindeki Mermaid bloklarıdır; raporda basılı sayfaya sığması için aynı kaynaktan PlantUML'e çevrilmiş hâlleri kullanılır (`docs/report/mermaid_seq.py`). Telemetri yolu (`seq-telemetri.md`) ve ER diyagramı (`er.md`, modül başına şema) repodadır.

![Şekil 4.5 — Sıra diyagramı: bağlantı kesintisi ve boşaltma](img/seq-kesinti.png)

![Şekil 4.6 — Sıra diyagramı: komut ve onay (tekrar, süre, yetenek denetimi)](img/seq-komut.png)

![Şekil 4.7 — Sıra diyagramı: saha → bulut senkron turu](img/seq-senkron.png)
