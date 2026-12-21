# Sıra diyagramı — telemetri yolu (sıcak yol)

Adaptör → outbox → MQTT → kanal → toplu yazım → SignalR → panel. Telemetri sunucuda olay yoluna girmez; olay yoluna tur başına, araç başına tek özet (`TelemetryStored`) girer.

```mermaid
sequenceDiagram
    autonumber
    participant SA as SimAdapter<br/>(TelemetrySource)
    participant SM as Sampler
    participant OB as Outbox<br/>(SQLite)
    participant DR as Drainer / Uplink
    participant BR as Mosquitto
    participant IN as MqttIngestService
    participant CH as Telemetry kanalı<br/>(sınırlı, 50.000)
    participant WR as TelemetryWriterService
    participant DB as PostgreSQL<br/>telemetry.samples
    participant LP as ILivePush<br/>(SignalRLivePush)
    participant BUS as IEventBus
    participant PN as Panel

    loop her sample_interval_s (5 Hz)
        SM->>SA: read_sample()
        SA-->>SM: TelemetrySample(ts, m)
        SM->>OB: add_sample() → seq = telemetry_seq + 1 (aynı işlemde)
        OB-->>DR: changed (uyandır)
    end
    DR->>OB: next_batch() — önce olaylar, sonra ≤200 telemetri
    DR->>BR: PUBLISH fleet/veh-01/telemetry (QoS 1)
    BR-->>DR: PUBACK
    DR->>OB: mark_acked(batch)
    BR->>IN: fleet/veh-01/telemetry (kalıcı oturum)
    IN->>CH: TelemetryRow'lar (konu aracı = gövde aracı denetimi)
    WR->>CH: 250 ms ya da 1.000 satır
    WR->>DB: INSERT … unnest … ON CONFLICT (vehicle_id, seq) DO NOTHING
    WR->>LP: ToVehicleAsync("VehicleTick", son örnek)
    LP-->>PN: vehicle:veh-01 grubuna VehicleTick
    WR->>BUS: TelemetryStored(veh-01, n, lastSeq)
    BUS-->>BUS: Fleet.TelemetryStoredHandler → last_seen_at
```
