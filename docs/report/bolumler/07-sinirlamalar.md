# Sınırlamalar ve gelecek çalışma

## "Sıfır kayıp" iddiasının kapsamı

Ajan, gönderdiği mesajın onayını broker'dan alır, kontrol düzleminden değil. Bu yüzden iddia şudur: *araç ile broker arasındaki bağlantı kesintisinde ve ajan sürecinin çökmesinde* veri kaybı sıfırdır.

İki durum bu iddianın dışında kalır:

- **Broker'ın ani kapanması.** Kontrol düzlemi kapalıyken mesajlar broker'daki kalıcı oturum kuyruğunda bekler. Bu kuyruk sınırlıdır ve broker ani kapanırsa son mesajlar kaybolabilir (TD-05).
- **Outbox tavanının dolması.** Bu durumda en eski telemetri silinir. Ama silme sessiz değildir: `DataDropped` olayı aralığı bildirir ve panel bunu gri bant olarak gösterir.

## Bilinen sınırlamalar (seçme)

Bütün liste (TD-01..TD-28) `docs/defense-notes.md`'de, fazına göredir. Rapor için önemli olanlar:

| ID | Sınırlama | Ne olursa giderilir |
|---|---|---|
| TD-02 | MQTT ve HTTP TLS'siz | İlk gerçek ağ kullanımı |
| TD-03 | Süreç içi olaylar kalıcı değil; işleyici hatası olayı kaçırabilir | Sunucuda outbox tablosu |
| TD-04 | Komut süresi saat eşzamanlılığı varsayar | Alım anına göre göreli süre |
| TD-05 | Broker kuyruğu sınırlı; broker ani kapanırsa son mesajlar kaybolabilir | Sunucunun "şu `seq`'e kadar yazdım" bildirmesi |
| TD-06 | Senkron tek yönlü; bulut salt okunur | Bulutta düzenleme ihtiyacı → çift yönlü, çakışma günlüğü |
| TD-12 | Yeniden bağlanma ajanın üstel beklemesine bağlı (en çok 60 sn) | Ağ arayüzü olaylarını dinlemek |
| TD-13 | Ajandaki yüklü görev bellekte; ajan görev sırasında yeniden başlarsa görevi unutur | Görev tanımını outbox'ın `kv` tablosuna yazmak |
| TD-15 | `global_seq` onay sırasıyla aynı değil | **Giderildi** (Faz 6): senkron okumada kararlılık penceresi |
| TD-19 | JWT iptal edilemez (8 saat) | Kısa ömürlü jeton + yenileme jetonu |
| TD-26 | Komutlar, denetim kaydı ve kullanıcılar buluta aktarılmaz | İki imleçli akış daha (Sync modülü değişmez) |
| TD-27 | `rules` akışı "son yazan kazanır"; tek saha istasyonu varsayımı | Kuralları saha örneği başına tutmak |
| TD-28 | Bulutta "çevrimiçi" bilgisi son senkron anındaki hal | Son alım zamanıyla soldurmak |

## Gelecek çalışma

- **Gerçek araç.** Bir MAVLink adaptörü: yaptığı işe göre bir, iki ya da üç arayüzü gerçekleyen yeni bir sınıf ve registry'de bir satır. `ReplayAdapter` commit'i bunun provasıdır.
- **Gerçek ağ.** TLS, araç sertifikaları ve kısa ömürlü jetonlar.
- **Çok istasyon.** Saha örneği başına kural sahipliği ve buluttan sahaya yönetim (yön değişikliği, yeni ADR).
- **Uzun saklama.** Telemetri hacmi sorgu süresini bozarsa zaman bölümlemeli tablolar ya da TimescaleDB.
