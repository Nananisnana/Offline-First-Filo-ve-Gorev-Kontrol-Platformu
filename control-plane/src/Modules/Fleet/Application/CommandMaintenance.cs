using FleetControl.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Fleet.Application;

/// <summary>
/// Periyodik komut bakımı (<c>CommandExpiryService</c> 5 sn'de bir çağırır):
/// süresi geçmiş açık komutları <c>expired</c> yapar; yayınlanamamış olanları süresi dolmadan yeniden yayınlar.
/// </summary>
internal sealed class CommandMaintenance(
    ICommandRepository commands, CommandPublisher publisher, IClock clock, ILogger<CommandMaintenance> logger)
{
    private const int BatchSize = 500;

    /// <summary>Yeni verilmiş komutun ilk yayın denemesine karışmamak için bekleme.</summary>
    public static readonly TimeSpan RetryGrace = TimeSpan.FromSeconds(3);

    public async Task<int> ExpireDueAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var due = await commands.ListDueAsync(now, BatchSize, ct);
        var expired = due.Count(c => c.Expire(now));
        if (expired == 0) return 0;

        await commands.SaveChangesAsync(ct);
        foreach (var c in due)
            logger.LogInformation("Komut süresi doldu: {CmdId} {Type} → {VehicleId}", c.CmdId, c.Type, c.VehicleId);
        return expired;
    }

    public async Task<int> RepublishUnsentAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var unsent = await commands.ListUnsentAsync(now, now - RetryGrace, BatchSize, ct);
        var sent = 0;
        foreach (var c in unsent)
        {
            if (await publisher.TryPublishAsync(c, ct)) sent++;
            else break; // broker yoksa diğerlerini de deneme; sonraki turda
        }

        if (sent > 0) await commands.SaveChangesAsync(ct);
        return sent;
    }
}
