# Tasarım desenleri

*Rubrik: Mimari seçimi ve tasarım desenleri (%45), desenler yarısı.*

Her desen aynı şablonla anlatılır: **Problem → Desen ve katılımcılar → Desen olmasaydı → Kod konumu**. Sınıf diyagramı parçaları koddan çizilmiştir; tam diyagramlar Bölüm 4'tedir.

| Desen | Çözdüğü proje problemi | Kod konumu |
|---|---|---|
| Strategy | Araç türü çalışma anında seçilir; çekirdek hangi araçla çalıştığını bilmez | `agent/fleet_agent/ports.py`, `adapters/` |
| Strategy (2.) | Kural işleci (`<`, `<=`, `>`, `>=`, `==`) veriyle seçilir | `agent/fleet_agent/rules/operators.py` |
| Adapter | MQTTnet ve SignalR arayüzleri uygulamanın beklediğiyle uyuşmaz; CSV satırı telemetri örneği değildir | `Host/Mqtt/MqttPublisher.cs`, `Host/Live/SignalRLivePush.cs`, `adapters/replay.py` |
| Factory | Adaptör, komut ve olay nesneleri bir metin adından üretilir | `adapters/registry.py`, `commands/registry.py`, `SharedKernel/EventStore/EventTypeRegistry.cs` |
| Observer | Bir modülde olan şeyden diğer modüller ve panel haberdar olmalı | `SharedKernel/Events/`, `Host/Live/LiveEventForwarder.cs` |
| State | Görevin 8 durumu var; her durumda izin verilen işlem farklı | `Modules/Missions/Domain/MissionState.cs` |
| Command | Operatör isteği ağ üzerinden taşınır, kuyrukta bekler, süresi dolabilir, bir kez yürütülür | `agent/fleet_agent/commands/`, `Modules/Fleet/Domain/VehicleCommand.cs` |
| Repository | Alan sınıfları veritabanını bilmemeli | `Modules/*/Application` (arayüz), `Infrastructure/` (gerçekleme) |
| Facade | Bir modülün iç yapısı diğer modüllerden gizlenmeli | `FleetControl.Contracts/` |

## Strategy + Factory: araç türleri

**Problem.** Ajan farklı araç türleriyle çalışmalıdır (simülatör, kayıt oynatıcı, ileride gerçek araç). Örnekleyici (`Sampler`), kural motoru ve komut yürütücü hangi araçla çalıştığını bilmemelidir.

**Desen.** `TelemetrySource` soyut stratejidir (`start`, `stop`, `read_sample`). `SimAdapter` ve `ReplayAdapter` somut stratejilerdir; bağlam `Sampler`'dır. Hangi stratejinin kullanılacağına yapılandırma (`ADAPTER=sim|replay`) karar verir. Nesneyi `AdapterRegistry.create(name, settings)` fabrikası üretir. Fabrikanın içi bir sözlüktür (`_FACTORIES`): yeni araç türü bir sınıf ve bir satırdır.

**Desen olmasaydı.** `Sampler` içinde `if adapter == "sim": ... elif adapter == "replay": ...` olurdu. Her yeni araç türü çekirdeği değiştirirdi.

**Kanıt (NFR-2).** `ReplayAdapter` tek ve ayrı bir commit'te eklendi (`d5c4cb5`). `git show --stat` çıktısında 7 dosya vardır: adaptör, registry'de 2 satır, kayıt dosyası, açıklaması, compose profili ve testler. Çekirdekte, sunucuda ve panelde değişen dosya yoktur.

![Şekil 3.1 — Strategy + Factory](../diagrams/desen-strategy-factory.png){width=85%}

**Strategy'nin ikinci kullanımı.** Kural motorunda karşılaştırma işleci veriyle seçilir: `OPERATORS: dict[str, Comparison]` sözlüğü `"<"` gibi bir metni bir karşılaştırma fonksiyonuna eşler. İç içe `if op == ...` zinciri yoktur. Yeni işleç sözlükte bir satırdır.

**Strategy ile Adapter farkı.** `SimAdapter`, adında "adapter" geçse de bu yapıda bir **somut stratejidir**: aynı arayüzün değiştirilebilir gerçeklemelerinden biridir. Adapter deseni ise var olan, uyumsuz bir arayüzü beklenen arayüze çevirir (aşağıda). `ReplayAdapter` ikisini birden yapar: strateji olarak `TelemetrySource`'u gerçekler, içeride CSV satırını `TelemetrySample`'a çevirir.

## Adapter: üçüncü taraf kütüphaneler

**Problem.** Modüller mesaj yayınlamak (MQTT) ve panele canlı bildirim göndermek (SignalR) ister. Ama MQTTnet'in `IMqttClient`'ı ve SignalR'ın `IHubContext<FleetHub>`'ı modüllerin dilinde değildir: QoS, mesaj kurucusu, hub grupları gibi ayrıntılar taşırlar.

**Desen.** Hedef arayüzler SharedKernel'dedir: `IMqttPublisher.PublishAsync(topic, payload, retain)` ve `ILivePush.ToFleetAsync / ToVehicleAsync`. Adaptörler Host'tadır: `MqttPublisher` ve `SignalRLivePush`. Uyarlanan tipler (adaptee) kütüphanelerin arayüzleridir.

**Desen olmasaydı.** Altı modül MQTTnet ve SignalR tiplerine doğrudan bağımlı olurdu. Kütüphane sürümü değişince her modül değişirdi, birim testi için broker gerekirdi. Mimari test A2 de bunu yasaklar: Domain, MQTTnet'e bağımlı olamaz.

![Şekil 3.2 — Adapter](../diagrams/desen-adapter.png){width=90%}

## Observer: olay yolu

**Problem.** Fleet modülü bir aracın çevrimdışı olduğunu öğrenir. Panel bunu anında göstermeli, ileride başka modüller de tepki verebilmeli. Ama Fleet ne paneli ne de diğer modülleri tanımalıdır.

**Desen.** Konu (subject) `IEventBus`'tır; gerçeklemesi `InProcessEventBus`. Gözlemciler `IEventHandler<T>` arayüzünü gerçekler. Yayınlayan (`VehicleStateService`) yalnız `PublishAsync(new VehiclePresenceChanged(...))` çağırır. Olay yolu o tip için DI kapsayıcısına kaydedilmiş bütün işleyicileri bulur ve çağırır. `LiveEventForwarder` yedi olayın gözlemcisidir ve her birini SignalR ile panele iletir.

**Desen olmasaydı.** Fleet; Alarms, Missions ve SignalR hub'ını doğrudan çağırırdı. Modüller arasında bağımlılık döngüsü oluşurdu ve A1 kırmızıya dönerdi.

**Bedeli.** Bir işleyicinin hatası günlüğe yazılır, yayınlayanı durdurmaz; bu yüzden olay kaçabilir (TD-03). Kaynak gerçekler (tablolar, olay kayıtları) her zaman veritabanındadır, panel yeniden sorgulayarak toparlanır.

![Şekil 3.3 — Observer](../diagrams/desen-observer.png){width=75%}

## State: görev yaşam döngüsü

**Problem.** Bir görevin sekiz durumu vardır: Draft, Assigned, Accepted, Running, Paused, Completed, Aborted, Failed. Her durumda izin verilen operatör işlemi farklıdır; örneğin yalnız Running'de duraklatılabilir. Araçtan gelen olaylar da her durumda başka bir yere götürür.

**Desen.** Bağlam `Mission`'dır; davranışını o anki `MissionState` nesnesine devreder. Soyut `MissionState`'in varsayılanı "izin yok"tur: `EnsureCanStart()` vb. `InvalidMissionTransitionException` fırlatır, controller bunu HTTP 409'a çevirir. Her somut durum yalnız izin verdiği işlemi geçersiz kılar (`AcceptedState.EnsureCanStart() { }`). `Next(event)` gelen olayın hangi duruma götürdüğünü söyler. Geçersizse `null` döner: olay kayda girer ama durum değişmez. Bitmiş üç durum ortak `FinishedState`'ten türer. Durum nesneleri değişmezdir ve paylaşılır (8 tekil örnek).

**Desen olmasaydı.** Her işlem metodunda 8 dallı bir `switch` olurdu. Yeni bir durum eklemek bütün metotları değiştirirdi (OCP ihlali). Kurallar tek bir yerde değil, metotlara dağılmış olurdu.

**Neden enum + switch değil?** Durum sayısı küçük, ama her durum iki karar verir (hangi istek, hangi olay). Bu kararların ilgili durumun içinde durması, "Paused'da ne yapılabilir?" sorusunu tek bir sınıfa bakarak cevaplanır kılar. Sınıf diyagramı Şekil 4.4'tedir (CD-3). Aşağıdaki durum diyagramı olayların götürdüğü durumları gösterir; `[s]` sunucu olayı, `[a]` araç olgusu demektir.

![Şekil 3.4 — State: görev durum diyagramı (CD-3 eki)](../diagrams/cd3-mission-state-machine.png){width=72%}

## Command: araca komut

**Problem.** Operatörün "yüzeye çık" isteği bir metot çağrısı olamaz. Ağ üzerinden taşınır ve araç çevrimdışıysa kuyrukta bekler. Süresi dolabilir: 30 sn sonra "yüzeye çık" anlamsız ya da tehlikeli olabilir. Aynı komut iki kez gelebilir (QoS 1). Komutun kaydı da tutulmalıdır.

**Desen.** İstek bir nesnedir:

- **Komut.** Soyut `Command` (`validate`, `execute`). Somut komutlar: `MissionAssign`, `MissionStart`, `MissionPause`, `MissionResume`, `MissionAbort`, `VehicleStop`, `VehicleSurface`, `AgentPing`.
- **Fabrika.** `CommandFactory.from_envelope` komutu zarftan üretir.
- **Çağıran (invoker).** `CommandExecutor` yürütmeden önce sırayla şunları denetler: aynı `cmdId` daha önce işlendi mi (tekrar), `expiresAt` geçti mi (süre), tür ve argümanlar geçerli mi, araç gereken arayüzü gerçekliyor mu (`isinstance(vehicle, requires)`).
- **Alıcılar (receiver).** Araç arayüzleri `MissionExecutor` ve `SafeActionExecutor`.

Sunucu tarafında aynı komutun kaydı `VehicleCommand`'dır. Durumu yalnız ileri gider: Pending → Sent → Accepted → Executed / Failed / Rejected / Expired.

`MissionCommand` ayrıca bir **Template Method**'dur: `execute` ortak denetimi yapar ("komuttaki görev araçta yüklü mü"), asıl işi soyut `run` yapar.

**Desen olmasaydı.** Komut kuyruklanamaz, süresi denetlenemez, ikinci gelişi ayırt edilemez, kaydı tutulamazdı.

**Kanıt.** Partition testinde kesinti sırasında 5 sn ömürlü bir komut verildi. Araç bağlanınca bu komut `expired` oldu ve **0 kez** yürütüldü. Aynı anda verilen uzun ömürlü komut `executed` oldu (ADR-10).

![Şekil 3.5 — Command](../diagrams/desen-command.png){width=85%}

## Repository ve Facade

**Repository problemi.** `Mission` sınıfı SQL bilmemelidir; birim testi veritabanı istememelidir.

**Repository deseni.** `IMissionRepository` (`LoadAsync`, `SaveAsync`) Application katmanındadır. Gerçeklemesi `EventSourcedMissionRepository` Infrastructure'dadır: görevi olay akışından kurar (`Mission.Rehydrate`), kaydederken yeni olayları beklenen sürümle ekler (iyimser eşzamanlılık). Aynı yapı `IVehicleRepository` ve `IRuleRepository` için EF Core ile kurulmuştur. Birim testleri bellek içi sahte repository kullanır.

**Facade problemi.** Missions modülü bir görevi araca atarken Fleet modülünden komut göndermesini ister. Ama Fleet'in tablolarını, MQTT konularını ve komut durumlarını bilmemelidir.

**Facade deseni.** `FleetControl.Contracts`'taki küçük arayüzler (1-3 metot) modülün tek kapısıdır: `ICommandDispatcher.SendAsync`, `IVehicleDirectory.FindAsync / ListAsync`, `ITelemetryQueries`, `IAuditWriter`. Arkalarında komut kaydı, denetim kaydı, MQTT yayını ve yeniden deneme vardır.

**Desen olmasaydı.** Missions, Fleet'in `FleetDbContext`'ini kullanırdı. Bunun derlenmediği ve mimari testte yakalandığı bilinçli ihlal dalları Bölüm 5'tedir.

![Şekil 3.6 — Repository + Facade](../diagrams/desen-repository-facade.png){width=90%}

## Desen sayılmayan ama kullanılan yapılar; bilerek kullanılmayanlar

**Kullanılanlar.**

- **Outbox / store-and-forward:** ajanda, Bölüm 2.
- **Idempotent Receiver:** sunucuda `(vehicle_id, seq)` ve `event_id` tekilliği; bulutta senkron alıcıları.
- **Dependency Injection:** iki tarafta da.

**Bilerek kullanılmayanlar.**

- **Singleton:** genel durum testleri zorlaştırır; DI kapsayıcısının yaşam süresi yönetimi yeterli.
- **Mediator kütüphanesi (MediatR):** ticari lisans; 60 satırlık olay yolu yeterli.
- **Decorator ve Chain of Responsibility:** karşılayacakları bir problem yok (YAGNI).
