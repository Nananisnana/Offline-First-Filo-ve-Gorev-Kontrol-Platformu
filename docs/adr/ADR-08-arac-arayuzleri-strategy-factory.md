# ADR-08 — Araç arayüzleri: üç küçük arayüz + Strategy + Factory

- **Tür:** Tasarım
- **Durum:** Kabul edildi (arayüzler Faz 0'da, kullanımları Faz 1 ve Faz 3'te, ikinci gerçekleme Faz 5'te)
- **Tarih:** 2026-12-21

## Bağlam

Donanım yok; araç türü değişebilmeli (simülasyon, kayıttan oynatma, ileride gerçek araç). Her araç her işi yapamaz: kayıttan oynatma görev yürütemez, bazı araçlarda yüzeye çıkma yoktur. Ajan çekirdeği (örnekleyici, komut yürütücü) araç türünü bilmemeli.

## Seçenekler

| Seçenek | Özet | Sorun |
|---|---|---|
| (a) Tek büyük `VehicleAdapter` arayüzü | Desteklenmeyen metot istisna fırlatır | LSP ihlali (alt tür sözleşmeyi bozuyor); ISP ihlali (kayıttan oynatma görev metotlarına bağımlı) |
| (b) Üç küçük arayüz; yetenek `isinstance` ile; adaptör registry'den üretilir | `TelemetrySource`, `MissionExecutor`, `SafeActionExecutor` | Üç arayüz ve yetenek denetimi |
| (c) Çekirdekte tür dallanması | `if adapter_type == "sim": …` | Yeni tür çekirdeği değiştirir (OCP ihlali) |

## Karar

**(b)**.

- `fleet_agent/ports.py`: `TelemetrySource` (`start`, `stop`, `read_sample`), `MissionExecutor` (`load_mission`, `start_mission`, `pause_mission`, `resume_mission`, `abort_mission`, `mission_summary`; olaylar `events` kuyruğunda), `SafeActionExecutor` (`safe_action(STOP | SURFACE)`). Hepsi soyut sınıf; çekirdek yalnız bunları görür (import-linter P1: çekirdek somut adaptörleri içe aktaramaz; tek istisna `adapters.registry`).
- **Yetenek = gerçeklenen arayüz:** `capabilities_of(adapter)` `isinstance` ile `["telemetry", "mission", "safe_action"]` listesini çıkarır; ajan bunu `state` mesajında bildirir, sunucu atamada denetler (`mission` yeteneği yoksa 409).
- **Strategy:** `AgentRuntime` hangi adaptörün çalıştığını bilmez; `Sampler` bir `TelemetrySource` alır. Davranış adaptör nesnesiyle değişir.
- **Factory:** `AdapterRegistry` adaptörü yapılandırmadaki addan üretir (`ADAPTER=sim`). Yeni tür = yeni sınıf + registry'de bir satır.
- **Faz 3'teki kullanım:** her `Command` sınıfı ihtiyaç duyduğu arayüzü `requires` ile bildirir (`MissionStartCommand.requires = MissionExecutor`). `CommandExecutor` `isinstance(vehicle, command.requires)` değilse yürütmeden `rejected "unsupported"` onaylar. Görev komutu kayıttan oynatma adaptörüne giderse istisna değil, anlamlı bir red olur.
- **Sözleşme testleri arayüz başına** (`tests/adapters/test_contract.py`): her adaptör yalnız gerçeklediği arayüzlerin takımından geçer (LSP'nin testi). Faz 3'te `MissionExecutor` takımı (`test_mission_executor_gorev_yuklenir_baslar_waypoint_olaylari_sirayla_gelir`) ve `SafeActionExecutor` takımı eklendi; geçersiz geçişin `MissionError` vermesi simülatörün kendi testlerinde (`tests/adapters/test_sim_mission.py`).

## Sonuçlar

- \+ LSP ve ISP korunur: hiçbir adaptör "desteklemiyorum" istisnası fırlatmaz.
- \+ OCP: `ReplayAdapter` (Faz 5) çekirdekte değişiklik gerektirmeyecek (ölçülecek: `git diff --stat`).
- \+ Panel hangi aracın neyi yapabildiğini aynı bilgiden görür (görev ataması yalnız `mission` yetenekli araçlara).
- − Üç arayüz ve yetenek denetimi; komut sınıflarında `requires` alanı.
- − `isinstance` dinamik denetim: yanlış `requires` derleme zamanında değil testte yakalanır (mypy strict + sözleşme testi).

## Hangi ilke / kalite iyileşir

OCP, LSP, ISP, DIP; değiştirilebilirlik.

## Ne değişirse yeniden ele alınır

Gerçek donanımın bu üç arayüze sığmayan bir davranışı (ör. kamera akışı) → dördüncü küçük arayüz.

## Doğrulama (Faz 5, 21 Aralık 2026)

İkinci gerçekleme `ReplayAdapter` tek commit'te eklendi (`d5c4cb5`). Değişen dosyalar: `adapters/replay.py`, `adapters/registry.py` (bir satır), `sim/recordings/`, `docker-compose.yml` (profil `replay`) ve testler. Çekirdekte, sunucuda ve panelde 0 dosya (NFR-2). Sözleşme testleri değişmeden `replay` için de koştu. Yalnız `TelemetrySource`'u gerçeklediği için yetenek listesi `["telemetry"]`; görev ataması sunucuda 409, acil komut araçta `rejected/unsupported` (duman testinde ölçüldü). Kanıt: [`docs/measurements/faz5-replay-diff-stat.png`](../measurements/faz5-replay-diff-stat.png).
