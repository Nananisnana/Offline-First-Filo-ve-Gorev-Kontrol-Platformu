# Sıra diyagramı — komut ve onay (ADR-10)

Operatör → API → `fleet/{id}/cmd` → ajanda tekrar / süre / tür / yetenek denetimi → onaylar. Görev komutları (`mission.*`) aynı yoldan gider; tek fark komutu `MissionService`'in üretmesi.

```mermaid
sequenceDiagram
    autonumber
    actor OP as Operatör (panel)
    participant API as VehicleCommandsController<br/>/ MissionsController
    participant DS as CommandDispatcher
    participant DB as fleet.commands +<br/>identity.audit_entries
    participant BR as Mosquitto<br/>(kalıcı oturum, QoS 1)
    participant UP as Uplink (ajan)
    participant EX as CommandExecutor
    participant OB as Outbox<br/>(processed_commands)
    participant VH as SimAdapter<br/>(MissionExecutor / SafeActionExecutor)
    participant AK as CommandAckService
    participant PN as SignalR → panel

    OP->>API: POST /api/vehicles/veh-01/commands {type, ttlSeconds}
    API->>DS: SendAsync(vehicle, type, args, ttl)
    DS->>DS: tür listede mi, 1 sn ≤ ttl ≤ 1 sa, araç var mı
    DS->>DB: INSERT status=pending, expires_at = now + ttl
    DS->>DB: audit "command.send"
    DS->>BR: PUBLISH fleet/veh-01/cmd {cmdId, type, issuedAt, expiresAt, args}
    DS->>DB: status=sent
    API-->>OP: 202 {cmdId}

    alt araç çevrimdışı
        Note over BR: Mesaj aracın kalıcı oturumunda bekler<br/>(clean_start=false, oturum süresi 7 gün)
    end
    BR->>UP: cmd (bağlantı varsa hemen, yoksa bağlanınca)
    UP->>EX: handle(envelope)

    EX->>OB: processed_command(cmdId)?
    alt aynı cmdId daha önce işlendi (yeniden teslim)
        EX->>OB: ack duplicate (detail = önceki sonuç)
    else now > expiresAt
        EX->>OB: ack expired "late_by_Xs" (yürütülmez)
    else bilinmeyen tür / geçersiz argüman
        EX->>OB: ack rejected "unknown_type" | "invalid_args: …"
    else adaptör gereken arayüzü gerçeklemiyor (isinstance)
        EX->>OB: ack rejected "unsupported"
    else
        EX->>OB: record accepted (processed_commands + outbox, tek işlem)
        EX->>VH: command.execute(vehicle)
        alt başarılı
            EX->>OB: record executed (detail)
        else MissionError / CommandFailedError
            EX->>OB: record failed (detail)
        end
    end
    Note over OB,UP: Onaylar outbox'tan önce olaylarla birlikte boşaltılır (ADR-05)
    UP->>BR: PUBLISH fleet/veh-01/cmd-ack {cmdId, vehicleId, status, at, detail}
    BR->>AK: cmd-ack (konu aracı = gövde aracı denetimi)
    AK->>DB: VehicleCommand.ApplyAck: durum yalnız ileri gider
    AK->>PN: CommandAcknowledged → vehicle:veh-01 grubu

    par her 5 sn (CommandExpiryService)
        DS->>DB: süresi dolan pending/sent → expired "no_ack_before_expiry"
        DS->>BR: 3 sn'den eski pending (broker'a ulaşılamamış) → yeniden PUBLISH
    end
```

## Okuma notları

- **En çok bir kez yürütme:** `accepted` kaydı yürütmeden **önce** ve `processed_commands` ile aynı işlemde yazılır. Ajan yürütme sırasında çökerse komut yeniden geldiğinde `duplicate (accepted)` olur; yeniden yürütülmez. Bedeli: o komut sonuçsuz kalabilir (sunucu süre dolunca `expired` yazar).
- **Sunucu süre dolumu ile araç onayının yarışı:** sunucu `expired` yazdıktan sonra araçtan `accepted/executed/failed` gelirse araç kazanır (araç gerçekte yürütmüştür); başka hiçbir son durum değişmez.
- **Kesinti testi:** `tools/partition_test.py`, araç çevrimdışıyken 5 sn ve 330 sn'lik iki `agent.ping` gönderir: kısa olan `expired` olur ve yürütülmez (`expired_commands_executed = 0`), uzun olan bağlanınca yürütülür.
