# ADR-09 — Kural motoru: bildirimsel JSON kurallar, araçta değerlendirme

- **Tür:** Mimari + tasarım
- **Durum:** Kabul edildi
- **Tarih:** 2026-12-21

## Bağlam

Eşik kurallarını operatör panelden tanımlar, sunucu doğrular (FR-09). Kurallar araçta çalışmalı: bağlantı kesikken de batarya düşerse alarm üretilmeli ve gerekirse güvenli eylem yapılmalı (FR-10). Alarm, bağlantı dönünce **oluştuğu anın zaman damgasıyla** panelde görünmeli (FR-11). Kural değişikliği araca yeni yazılım yüklemeden ulaşmalı; araç çevrimdışıyken yapılan değişikliği bağlanınca almalı.

## Seçenekler

| Seçenek | Özet | Sorun |
|---|---|---|
| (a) Bildirimsel JSON | `metric op threshold` + `forSeconds` + `cooldownSeconds` + `severity` + eylem listesi | İfade gücü sınırlı: "iki ölçümün birlikte" ya da "değişim hızı" yazılamaz |
| (b) Araca Python kodu yükleme | Kural bir fonksiyon; sunucu kodu gönderir, ajan `exec` eder | Uzaktan kod yürütme kapısı; doğrulanamaz; hatalı kural ajanı çökertebilir |
| (c) Gömülü betik dili | Lua/CEL gibi bir dil, kum havuzunda | Yeni bağımlılık ve dil; sunucuda doğrulama ancak derleme düzeyinde; savunulacak kapsamı büyütür |
| (d) Kuralları sunucuda değerlendirme | Ajan yalnız veri gönderir, alarmı sunucu üretir | Bağlantı kesikken kural çalışmaz: FR-10 karşılanmaz |

## Karar

**(a)**, kurallar araçta değerlendirilir.

- **Kural dili (sözcükler iki tarafta aynı):** ölçüm `battery_pct | depth_m | heading_deg | speed_mps | pos_x | pos_y | temp_c`; işleç `< <= > >= ==`; önem `info | warning | critical`; eylemler `raise_alarm` ve `safe_action: stop | surface`; süreler 0–86400 sn. Ajanda pydantic (`models.Rule`, `RuleAction` doğrulayıcısı: `action` yalnız `safe_action`'da), sunucuda FluentValidation (`RuleRequestValidator`). İki tanımın ayrışmasını `MessageSchemaTests` yakalar: sunucunun ürettiği `config` mesajı ajandan dışa aktarılan `config.schema.json`'a karşı doğrulanır (TD-08'in güvencesi).
- **Değerlendirme (`rules/engine.py`, saf fonksiyon):** `evaluate(rule, state, sample)` → yeni durum + olaylar + güvenli eylemler. Zaman, örneğin kendi `ts`'idir; duvar saati kullanılmaz. Bu yüzden test edilebilir ve aynı örnek dizisi her zaman aynı sonucu verir. Koşul `forSeconds` boyunca kesintisiz doğruysa ve son tetiklemeden bu yana `cooldownSeconds` geçtiyse kural tetiklenir; koşul kalkınca duyurulmuş alarm için `AlarmCleared{reason: condition_cleared}` üretilir.
- **Yazım (`rules/runner.py`):** olaylar (`AlarmRaised`, `AlarmCleared`) ve kural durumu anlık görüntüsü outbox'a **tek işlemde** yazılır (`Outbox.add_events(..., kv={"rule_states": ...})`). Olay `occurredAt`'ı araçta koşulun gerçekleştiği andır; outbox bağlantı dönünce gönderir (ADR-05). Ajan yeniden başlarsa durum `kv`'den geri yüklenir: açık alarm unutulmaz, aynı koşul için ikinci alarm üretilmez.
- **Dağıtım (`ConfigSync`):** sunucu kural kümesini sürüm numarasıyla `fleet/{id}/config` konusuna **kalıcı (retained), QoS 1** yayınlar. Çevrimdışı araç bağlanınca son sürümü alır; aynı sürüm yeniden gelirse yok sayılır. Ajan kümeyi uygular, `config` ve kural durumunu `kv`'ye yazar ve `state.configVersionApplied` ile bildirir; panel `/rules` sayfası araç başına "sürüm uygulandı" gösterir. Kaldırılan bir kuralın açık alarmı araçta `AlarmCleared{reason: rule_removed}` ile kapanır.
- **Sunucu tarafı:** `alarms.rules` (CRUD), `alarms.config_state` (sürüm). Kaydetme, sürüm artırma ve okuma tek veritabanı işleminde; denetim kaydı `rule.create|update|delete`; ardından `ConfigPublisherService` (BackgroundService + kanal) bütün araçlara yayınlar, hata olursa 5 sn sonra yeniden dener. Yeni kaydolan araç (`VehicleRegistered`) kendi `config`'ini alır.
- **Alarm kaydı:** alarm olayları ADR-04'teki gibi olay kaydına (`alarms.events`) yazılır; `alarms.alarms` okuma modeli aynı işlemde güncellenir. `raised_at` araçtaki an, `received_at` sunucuya ulaşma anıdır; panel ikisini ve farkı gösterir.

## Sonuçlar

- \+ Güvenli: araca kod gitmez; kural yalnız veri. Hatalı kural iki tarafta da doğrulamadan geçmez (400 alan adıyla; ajanda geçersiz `config` yok sayılır, eski küme sürer).
- \+ Bağlantıdan bağımsız: kural her örnekte yerel değerlendirilir; alarm outbox'ta bekler, kaybolmaz.
- \+ Dağıtımsız değişir: kalıcı `config` mesajı + sürüm; araç çevrimdışıyken yapılan değişikliği bağlanınca alır.
- \+ Saf değerlendirme fonksiyonu: 20'den fazla birim testi süre, bekleme, temizlenme ve yeniden başlatma durumlarını saatsiz dolaşır.
- − İfade gücü sınırlı (tek ölçüm, tek eşik). Bileşik koşullar ve değişim hızı yazılamaz.
- − Sözcükler iki dilde iki kez tanımlı (TD-08); sözleşme testi ayrışmayı yakalar ama önlemez.
- − Ajan kural kümesini toptan değiştirir: sürüm atlanırsa (sunucu veritabanı sıfırlanırsa) ajan uyarı verir ve yeni kümeyi uygular.

## Hangi ilke / kalite iyileşir

KISS, güvenlik, test edilebilirlik; erişilebilirlik (FR-10: kural kesintide de çalışır). SRP: değerlendirme (`engine`), yazım (`runner`), dağıtım (`ConfigSync`) ayrı.

## Ne değişirse yeniden ele alınır

Kural isteklerinin önemli bölümü bu biçime sığmazsa (bileşik koşul, değişim hızı): önce `all/any` ile bileşik koşul eklemek; o da yetmezse (c).
