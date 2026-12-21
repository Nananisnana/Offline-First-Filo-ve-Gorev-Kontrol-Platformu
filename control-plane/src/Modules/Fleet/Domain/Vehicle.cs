namespace FleetControl.Modules.Fleet.Domain;

internal enum VehicleStatus
{
    Offline,
    Online,
}

/// <summary>Aracın kendi bildirdiği durum özeti (<c>state</c> mesajının alan karşılığı).</summary>
internal sealed record VehicleStateReport(
    bool Online,
    string? Reason,
    string? AgentVersion,
    string? Adapter,
    IReadOnlyList<string> Capabilities,
    long LastSeq,
    int PendingOutbox,
    int ConfigVersion);

/// <summary>Filodaki bir araç. Çerçeve bağımlılığı yoktur (mimari test A2).</summary>
internal sealed class Vehicle
{
    public string VehicleId { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Adapter { get; private set; } = "unknown";
    public List<string> Capabilities { get; private set; } = [];
    public VehicleStatus Status { get; private set; } = VehicleStatus.Offline;
    public DateTimeOffset? LastSeenAt { get; private set; }
    public long LastSeq { get; private set; }
    public int PendingOutbox { get; private set; }
    public int ConfigVersionApplied { get; private set; }
    public string? AgentVersion { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private Vehicle() { } // EF Core

    public static Vehicle Register(string vehicleId, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vehicleId);
        return new Vehicle { VehicleId = vehicleId, Name = vehicleId, UpdatedAt = at };
    }

    public bool IsOnline => Status == VehicleStatus.Online;

    public bool Supports(string capability) => Capabilities.Contains(capability, StringComparer.Ordinal);

    /// <summary>
    /// Durum mesajını uygular. Çevrimdışı mesajı (LWT) yalnız durumu değiştirir; araç meta verisini
    /// (adaptör, yetenekler, sayaçlar) boş değerlerle ezmez.
    /// </summary>
    /// <returns>Çevrimiçi/çevrimdışı durumu değiştiyse <c>true</c>.</returns>
    public bool ApplyState(VehicleStateReport report, DateTimeOffset at)
    {
        if (!report.Online)
            return MarkOffline(at);

        if (!string.IsNullOrWhiteSpace(report.Adapter)) Adapter = report.Adapter;
        if (report.Capabilities.Count > 0) Capabilities = [.. report.Capabilities];
        AgentVersion = report.AgentVersion ?? AgentVersion;
        LastSeq = Math.Max(LastSeq, report.LastSeq);
        PendingOutbox = Math.Max(0, report.PendingOutbox);
        ConfigVersionApplied = report.ConfigVersion;
        Seen(at);
        return MarkOnline(at);
    }

    public bool MarkOnline(DateTimeOffset at)
    {
        UpdatedAt = at;
        if (Status == VehicleStatus.Online) return false;
        Status = VehicleStatus.Online;
        return true;
    }

    public bool MarkOffline(DateTimeOffset at)
    {
        UpdatedAt = at;
        if (Status == VehicleStatus.Offline) return false;
        Status = VehicleStatus.Offline;
        return true;
    }

    public void Seen(DateTimeOffset at)
    {
        if (LastSeenAt is null || at > LastSeenAt) LastSeenAt = at;
    }
}
