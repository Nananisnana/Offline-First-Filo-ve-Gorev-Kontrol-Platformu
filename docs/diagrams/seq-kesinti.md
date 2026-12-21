# Sıra diyagramı — kesinti ve boşaltma

Bağlantı kopar → outbox büyür → (Faz 4: yerel alarm) → LWT → yeniden bağlanma → önce olaylar, sonra telemetri. Ölçüm: `tools/partition_test.py`.

```mermaid
sequenceDiagram
    autonumber
    participant SM as Sampler
    participant OB as Outbox (SQLite)
    participant UP as Uplink + Drainer
    participant BR as Mosquitto
    participant FL as Fleet modülü
    participant LV as LiveEventForwarder → SignalR
    participant PN as Panel

    Note over UP,BR: docker network disconnect fleet-net agent-sim-01
    UP-xBR: PINGREQ / PUBLISH yanıtsız
    loop kesinti boyunca
        SM->>OB: add_sample() (ağdan bağımsız, diske)
    end
    Note over UP: keepalive aşımı → oturum biter,<br/>yoldaki satırlar onaysız kalır
    BR->>BR: 1,5 × keepalive (7,5 sn) sessizlik → istemci düştü
    BR->>FL: LWT: fleet/veh-01/state {online:false, reason:"lwt"} (retained)
    FL->>FL: Vehicle.ApplyState → offline
    FL->>LV: VehiclePresenceChanged(online=false)
    LV-->>PN: fleet grubuna → rozet "çevrimdışı", grafikte gri bant açılır
    loop üstel bekleme 1→2→4…→60 sn
        UP-xBR: CONNECT (ad çözülemiyor)
    end
    Note over UP,BR: docker network connect fleet-net agent-sim-01
    UP->>BR: CONNECT clean_start=false, LWT
    UP->>BR: state {online:true, pendingOutbox:N} (retained)
    BR->>FL: state → online
    FL->>LV: VehiclePresenceChanged(online=true)
    LV-->>PN: rozet "çevrimiçi", bant kapanır
    par en çok 4 onaysız mesaj
        UP->>BR: events (varsa, önce)
        UP->>BR: telemetry ×200 (birikmiş, eski zaman damgalı)
    end
    BR-->>UP: PUBACK'ler → mark_acked
    Note over UP: bekleyen ≤ 5 → outbox_drained (süre, satır)<br/>+ state {pendingOutbox:0}
    Note over PN: pencere 10 sn'de bir yeniden çekilir:<br/>bandın içi eski zaman damgalı verilerle dolar
```
