namespace FleetControl.Modules.Fleet.Domain;

internal enum CommandStatus
{
    Pending,   // kaydedildi, henüz broker'a yayınlanmadı
    Sent,      // broker kabul etti (araç çevrimdışıysa kalıcı oturumda bekler)
    Accepted,  // araç denetimlerden geçirdi, yürütüyor
    Executed,
    Failed,
    Rejected,  // araç gereken arayüzü gerçeklemiyor (unsupported)
    Expired,   // geçerlilik süresi doldu: araçta yürütülmedi
}

/// <summary>
/// Araca gönderilen tek bir komut (Command deseninin sunucudaki kaydı). Durum yalnız ileri gider;
/// araçtan gelen onaylar yinelenebilir ve sırası karışabilir, bu yüzden geri giden onay yok sayılır.
/// </summary>
internal sealed class VehicleCommand
{
    /// <summary>Süreyi sunucu doldurduysa ayrıntıya yazılan değer (araç onayı bunu düzeltebilir).</summary>
    public const string ServerExpiryDetail = "no_ack_before_expiry";

    public Guid CmdId { get; private set; }
    public string VehicleId { get; private set; } = string.Empty;
    public string Type { get; private set; } = string.Empty;
    public string ArgsJson { get; private set; } = "{}";
    public string IssuedBy { get; private set; } = string.Empty;
    public DateTimeOffset IssuedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public CommandStatus Status { get; private set; }
    public string? AckDetail { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private VehicleCommand() { } // EF Core

    public static VehicleCommand Issue(
        Guid cmdId, string vehicleId, string type, string argsJson, string issuedBy, DateTimeOffset now, TimeSpan ttl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vehicleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(issuedBy);
        if (ttl <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(ttl), "Geçerlilik süresi pozitif olmalı");

        return new VehicleCommand
        {
            CmdId = cmdId,
            VehicleId = vehicleId,
            Type = type,
            ArgsJson = string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson,
            IssuedBy = issuedBy,
            IssuedAt = now,
            ExpiresAt = now + ttl,
            Status = CommandStatus.Pending,
            UpdatedAt = now,
        };
    }

    public bool IsOpen => Status is CommandStatus.Pending or CommandStatus.Sent;

    public bool IsFinal => Status is CommandStatus.Executed or CommandStatus.Failed
        or CommandStatus.Rejected or CommandStatus.Expired;

    public bool IsExpiredAt(DateTimeOffset now) => now > ExpiresAt;

    public void MarkSent(DateTimeOffset at)
    {
        if (Status != CommandStatus.Pending) return;
        Status = CommandStatus.Sent;
        UpdatedAt = at;
    }

    /// <summary>Araçtan gelen onayı uygular.</summary>
    /// <returns>Durum değiştiyse <c>true</c>; yinelenen ya da geride kalan onayda <c>false</c>.</returns>
    public bool ApplyAck(CommandStatus reported, string? detail, DateTimeOffset at)
    {
        if (reported is CommandStatus.Pending or CommandStatus.Sent)
            throw new ArgumentException($"Araç '{reported}' onayı gönderemez", nameof(reported));

        if (IsFinal)
        {
            // Sunucunun doldurduğu süre yalnız "araçtan zamanında haber gelmedi" demektir.
            // Araç aslında süre içinde almışsa (geç gelen onay) aracın söylediği esastır.
            var serverExpired = Status == CommandStatus.Expired && AckDetail == ServerExpiryDetail;
            if (!serverExpired || reported == CommandStatus.Expired) return false;
        }
        else if (reported == CommandStatus.Accepted && Status == CommandStatus.Accepted)
        {
            return false;
        }

        Status = reported;
        AckDetail = detail;
        UpdatedAt = at;
        return true;
    }

    /// <summary>Süresi geçmiş ve araçtan hiç onay gelmemiş komutu kapatır.</summary>
    public bool Expire(DateTimeOffset now)
    {
        if (!IsOpen || !IsExpiredAt(now)) return false;
        Status = CommandStatus.Expired;
        AckDetail = ServerExpiryDetail;
        UpdatedAt = now;
        return true;
    }
}
