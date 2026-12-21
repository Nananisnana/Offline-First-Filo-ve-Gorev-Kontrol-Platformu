# ADR-11 — Kimlik: araç başına MQTT kimliği + JWT rolleri + denetim kaydı

- **Tür:** Mimari (güvenlik)
- **Durum:** Kabul edildi
- **Tarih:** 2026-12-21

## Bağlam

Bir araç başka bir aracın adına veri yazamamalı (yanlış araçtan gelen alarm ya da görev olgusu kayda girmemeli). Panelde izleyici yalnız bakabilmeli, görev/kural/komut/alarm onayı gibi değişiklikleri yalnız operatör ve yönetici yapabilmeli (FR-01). Her değişiklik ve her reddedilen deneme iz bırakmalı (FR-15). NFR-3: 8 negatif vaka (yanlış konu, yanlış parola, izleyicinin 5 değişiklik ucu, anahtarsız senkron) reddedilmeli ve kaydedilmeli. Kapsam tek kiracı, üç sabit kullanıcı (TD-09); kullanıcı hesabında yalnız e-posta tutulur.

## Seçenekler

| Seçenek | Özet | Sorun |
|---|---|---|
| (a) Ortak parola | Bütün araçlar ve panel tek bir broker/HTTP parolası | Bir aracın parolası sızarsa her araç adına yazılabilir; kim ne yaptı bilinmez |
| (b) Araç başına MQTT kullanıcısı + konu ACL'i; kullanıcılar için JWT ve üç rol; denetim kaydı | Broker kimliği = `vehicleId`; ACL `fleet/%u/...`; panel e-posta + parola → imzalı jeton | TLS yok (TD-02); kimlikler sabit; jeton iptal edilemez (süre dolana kadar geçerli) |
| (c) Harici kimlik sağlayıcı + istemci sertifikası | OIDC (Keycloak vb.) ve araçlarda mTLS | Yeni çalışma zamanı bileşeni, sertifika yönetimi; tek makinede demo için ölçüsüz |

## Karar

**(b)**.

- **Araçlar (broker):** her aracın kendi Mosquitto kullanıcısı var; kullanıcı adı `vehicleId`. ACL kalıbı (`deploy/mosquitto/acl`): araç yalnız `fleet/%u/telemetry|events|state|cmd-ack`'e yazar, yalnız `fleet/%u/cmd|config`'i okur. Kontrol düzlemi aracın kimliğini **konudan** alır; yükteki `vehicleId`'ye güvenmez. Ek savunma: `AlarmFactService` ve `MissionFactService` başka araca ait alarm/göreve gelen olguyu kaydetmez.
- **Kullanıcılar (REST + SignalR):** `POST /api/auth/login {email, password}` → HS256 JWT (`sub`, `email`, `role`; 8 saat; gizli anahtar `.env`'deki `JWT_SECRET`, açılışta ≥ 32 karakter denetlenir). Parola ASP.NET Core `PasswordHasher` (PBKDF2) ile saklanır; bilinmeyen e-postada da sahte doğrulama yapılır (yanıt süresi kullanıcının var olup olmadığını sızdırmaz) ve yanıt hangi alanın yanlış olduğunu söylemez. Tohum kullanıcılar (`admin@`, `operator@`, `viewer@fleet.local`) parolalarını `.env`'den alır; kodda parola yok.
- **Roller ve politikalar:** `viewer` ⊂ `operator` ⊂ `admin`. Varsayılan politika (`FallbackPolicy`) en az `viewer` ister: jetonsuz istek 401. Değişiklik uçları (`POST /api/missions/*`, `POST /api/vehicles/{id}/commands`, `POST|PUT|DELETE /api/rules`, `POST /api/alarms/{id}/ack`) `operator`, `GET /api/audit` `admin`. Anonim uçlar yalnız sağlık, sistem bilgisi ve giriş; senkron ucu kendi API anahtarıyla korunur (`X-Api-Key`, sabit zamanlı karşılaştırma). SignalR hub'ı jetonu `access_token` sorgu parametresiyle alır (WebSocket başlık taşıyamaz).
- **Denetim kaydı (`identity.audit_entries`, yalnız eklenir):** değişiklikler (`mission.*`, `command.send`, `rule.*`, `alarm.ack`) ve güvenlik olayları: `auth.login`, `auth.login_failed` (aktör denenen e-posta), `access.denied` (aktör, hedef `"POST /api/rules"`, gerekli ve sahip olunan rol; `IAuthorizationMiddlewareResultHandler` ile tek yerde), `sync.rejected`. Aktör her zaman jetondaki e-posta; panelin gönderdiği bir alan değil.
- **Panel:** jeton `localStorage`'da (TD-07); 401'de oturum silinir ve giriş sayfasına dönülür. Rol yalnız arayüzü sadeleştirir (izleyiciye değişiklik düğmeleri gösterilmez); yetki kararı her zaman sunucuda.

## Sonuçlar

- \+ Araç yalıtımı: bir aracın parolası sızarsa yalnız o araç adına yazılabilir (ölçüldü: veh-02 kimliğiyle `fleet/veh-01/telemetry`'ye yayın broker'da reddedilir, abone almaz).
- \+ Rol ayrımı tek yerde (politikalar), denetim tek yerde (sonuç işleyicisi): yeni bir değişiklik ucu yalnız `[Authorize(Policy = Operator)]` ile korunur ve reddi kendiliğinden kaydedilir.
- \+ İz: kim, ne zaman, neyi denedi; `GET /api/audit` ve panelde `/audit`.
- − TLS yok (TD-02): parola ve jeton ağda açık; yalnız tek makinedeki demo için kabul edilebilir.
- − Jeton iptal edilemez; çıkış yalnız tarayıcıdaki jetonu siler. Rol değişikliği jeton süresi dolunca etkili olur.
- − Broker ACL reddi denetim kaydına girmez (TD-17); Mosquitto'nun yanıtı (MQTT v5 PUBACK "Not authorized") ve bağlantı günlüğü izdir.
- − 401'ler (jetonsuz istek) kaydedilmez: kimliği olmayan isteği kaydetmek kaydı gürültüyle doldurur; yanlış parola ise `auth.login_failed` olarak kaydedilir.

## Ölçüm

`tools/smoke.py --security`: 8 vakanın hepsi reddedildi ve izi bulundu → `docs/measurements/security-*.json`. Entegrasyon testleri (`SecurityApiTests`) aynı vakaları Testcontainers PostgreSQL ile her derlemede doğrular; CI `e2e` işi duman testini compose yığınında çalıştırır.

## Hangi ilke / kalite iyileşir

Güvenlik (gizlilik, bütünlük, hesap verebilirlik); en az yetki; SRP (yetki ve denetim kesişen ilgi olarak tek yerde).

## Ne değişirse yeniden ele alınır

Gerçek ağ kullanımı (TLS, jeton iptali, sertifikalı araçlar) ya da çok kullanıcılı/çok kiracılı kullanım: (c).
