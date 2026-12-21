# ADR-06 — İstemci-sunucu; araç yalnız dışa bağlanır

- **Tür:** Mimari
- **Durum:** Kabul edildi
- **Tarih:** 2026-12-21

## Bağlam

Gerçek araçlar NAT ya da hücresel ağ arkasındadır; araca dışarıdan bağlantı açılamaz. Merkezi yetki ve denetim kaydı gerekir. Bir aracın başka bir aracın adına veri yazması engellenmelidir.

## Seçenekler

| Seçenek | Özet |
|---|---|
| (a) Araç istemci, broker sunucu | Araç broker'a bağlanır; komutlar da konu üzerinden gelir |
| (b) Araçta sunucu | Araç REST/SSH portu açar, sunucu araca bağlanır |
| (c) P2P | Araçlar birbirleriyle konuşur |

## Karar

**(a).** İki istemci-sunucu ilişkisi:

| İstemci | Sunucu | Protokol |
|---|---|---|
| Ajan (araç) | Mosquitto broker | MQTT 5 (yalnız dışa bağlantı; araç hiçbir port dinlemez) |
| Panel (tarayıcı) | Kontrol düzlemi | REST + SignalR (Faz 2) |

Kontrol düzlemi de broker'ın bir istemcisidir. Araç kopuşunu sunucu, broker'ın yazdığı **LWT** (last will) mesajından öğrenir: araç `keepalive=5` sn ile bağlanır; broker ~1,5 × keepalive içinde ping alamazsa `fleet/{id}/state` konusuna `online=false` yazar.

**Kimlik ve yalıtım:** her araç kendi MQTT kullanıcısıyla bağlanır (kullanıcı adı = `vehicleId`); ACL `pattern write fleet/%u/...` ile aracı kendi konularına sınırlar. Sunucu ayrıca araç kimliğini **yükten değil konudan** alır (yük sahte olabilir, konu ACL'le korunur).

## Sonuçlar

- \+ Küçük saldırı yüzeyi: araçta açık port yok; tek kimlik mekanizması (broker).
- \+ Faz 0'da denendi: `veh-02` kimliğiyle `fleet/veh-01/telemetry`'ye yazma broker tarafından "135 Not authorized" ile reddedildi.
- − Komutlar eşzamansız (istek-yanıt değil): komut durumu `pending → sent → accepted → executed` olarak izlenir (Faz 3).
- − Broker tek hata noktası; sahada tek kutu olduğu için kabul edildi.

## Hangi ilke / kalite iyileşir

Güvenlik (NFR-3), erişilebilirlik; low coupling (araç sunucunun adresini bilmez, yalnız broker'ı bilir).

## Ne değişirse yeniden ele alınır

Araçların birbirinden veri alması gereken bir senaryo (sürü davranışı) → P2P ya da broker köprüsü.
