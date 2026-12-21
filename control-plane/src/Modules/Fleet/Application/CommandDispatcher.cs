using System.Text.Json;
using FleetControl.Contracts.Fleet;
using FleetControl.Contracts.Identity;
using FleetControl.Modules.Fleet.Domain;
using FleetControl.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Fleet.Application;

/// <summary>
/// <see cref="ICommandDispatcher"/>'ın gerçeklemesi: komut önce kaydedilir (<c>pending</c>) ve denetim
/// kaydına yazılır, sonra yayınlanır (<c>sent</c>). Kayıt yayından önce olduğu için yayın sırasında
/// süreç düşse de komutun izi kalır; ajan aynı <c>cmdId</c>'yi ikinci kez yürütmez.
/// </summary>
internal sealed class CommandDispatcher(
    IVehicleRepository vehicles,
    ICommandRepository commands,
    CommandPublisher publisher,
    IAuditWriter audit,
    IClock clock,
    ILogger<CommandDispatcher> logger) : ICommandDispatcher
{
    public static readonly TimeSpan MinTtl = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaxTtl = TimeSpan.FromHours(1);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Guid> SendAsync(string vehicleId, string type, object args, TimeSpan ttl, string actor, CancellationToken ct)
    {
        if (!CommandTypes.All.Contains(type))
            throw new CommandRejectedException($"Bilinmeyen komut tipi: {type}");
        if (ttl < MinTtl || ttl > MaxTtl)
            throw new CommandRejectedException($"Geçerlilik süresi {MinTtl.TotalSeconds:0}-{MaxTtl.TotalSeconds:0} sn olmalı");
        if (await vehicles.FindAsync(vehicleId, ct) is null)
            throw new VehicleNotFoundException(vehicleId);

        var command = VehicleCommand.Issue(Guid.NewGuid(), vehicleId, type,
            JsonSerializer.Serialize(args ?? new { }, Json), actor, clock.UtcNow, ttl);
        commands.Add(command);
        await commands.SaveChangesAsync(ct);
        await audit.WriteAsync("command.send", $"vehicle:{vehicleId}",
            new { command.CmdId, type, ttlSeconds = (int)ttl.TotalSeconds }, ct);

        if (await publisher.TryPublishAsync(command, ct))
            await commands.SaveChangesAsync(ct);

        logger.LogInformation("Komut {CmdId} {Type} → {VehicleId} ({Status}, {Ttl} sn)",
            command.CmdId, type, vehicleId, command.Status.ToWire(), ttl.TotalSeconds);
        return command.CmdId;
    }
}

/// <summary>Komut isteği geçersiz (bilinmeyen tip, aralık dışı süre). Controller 400'e çevirir.</summary>
internal sealed class CommandRejectedException(string message) : Exception(message);

internal sealed class VehicleNotFoundException(string vehicleId) : Exception($"Araç bulunamadı: {vehicleId}")
{
    public string VehicleId { get; } = vehicleId;
}
