# Sıra diyagramı — saha → bulut senkronu (ADR-07)

Bir senkron turu: her akış için imleçten sonrasını oku → buluta gönder → bulut yinelemeye dayanıklı yazar → yalnız 2xx yanıtta imleç ilerler. Bulut kapalıysa imleç yerinde kalır; aynı aralık daha sonra yeniden gönderilir ve alıcı yinelemeleri atlar.

```mermaid
sequenceDiagram
    autonumber
    participant W as SyncWorkerService<br/>(saha, 15 sn)
    participant SW as SyncWorker
    participant CUR as sync.cursors<br/>(saha)
    participant SRC as ISyncSource<br/>(ör. MissionEventsSyncStream)
    participant DBF as missions.events<br/>(saha)
    participant TR as HttpSyncTransport
    participant API as SyncController<br/>(bulut, MODE=cloud)
    participant SNK as ISyncSink<br/>(aynı sınıf, bulutta)
    participant DBC as missions.events +<br/>missions.missions (bulut)
    participant PN as SignalR → bulut paneli

    W->>SW: RunOnceAsync()
    SW->>CUR: imleçler (akış → last_seq)
    loop her akış: vehicles, telemetry, mission-events, alarm-events, rules
        SW->>SRC: ReadAsync(afterSeq, max=1000, settle=3 sn)
        SRC->>DBF: global_seq > afterSeq, kararlılık penceresinde kes
        DBF-->>SRC: olaylar (sürüm, event_id, recorded_at)
        alt gönderilecek kayıt yok
            SRC-->>SW: boş toplu → sonraki akış
        else kayıt var
            SRC-->>SW: SyncBatch(from, to, items)
            SW->>TR: SendAsync(batch)
            TR->>API: POST /api/sync/batches {instanceId, stream, fromSeq, toSeq, items}<br/>X-Api-Key
            API->>API: anahtar (401) · mod (409) · biçim, akış, ≤ 5.000 (400)
            API->>SNK: ApplyAsync(batch)
            SNK->>DBC: AppendRawAsync: ON CONFLICT (event_id) DO NOTHING<br/>+ projeksiyon aynı işlemde
            DBC-->>SNK: eklenen sayısı
            SNK-->>API: {accepted, duplicates}
            API->>API: sync.inbound (akış × saha örneği)
            API-)PN: SyncBatchApplied → ilgili sorgular tazelenir
            API-->>TR: 200 {accepted, duplicates}
            TR-->>SW: SyncResult
            SW->>CUR: last_seq = toSeq, last_error = NULL
            Note over SW: Toplu doluysa aynı akıştan devam (boşaltma)
        end
    end
    SW-->>W: tur başarılı → 15 sn bekle

    rect rgb(254, 242, 242)
        Note over W,API: Bulut kapalı (docker stop control-plane-cloud)
        W->>SW: RunOnceAsync()
        SW->>TR: SendAsync(batch)
        TR-xAPI: Connection refused
        TR-->>SW: SyncTransportException
        SW->>CUR: last_error (imleç yerinde)
        SW-->>W: tur durdu → 1, 2, 4, 8, 16, 30, 30 … sn bekle
        Note over W: Saha işini sürdürür — panel rozeti<br/>Senkron hatası · N bekliyor
    end
```

**Neden imleç yalnız 2xx'te ilerler?** Bulut topluyu yazıp yanıt yolda kaybolabilir. O zaman aynı aralık yeniden gönderilir; alıcı `event_id` / `(vehicle_id, seq)` tekilliğiyle hepsini "yineleme" sayar. En az bir kez gönderim + yinelemeye dayanıklı alıcı = etkin olarak bir kez.

**Kararlılık penceresi:** `global_seq` işlem içinde verilir, işlemler farklı sırada onaylanabilir. Son 3 sn'de başlamış işlemlerin satırları (ve onlardan sonrakiler) bu tura alınmaz; böylece imleç henüz görünmeyen küçük numaralı bir satırın önüne geçmez.
