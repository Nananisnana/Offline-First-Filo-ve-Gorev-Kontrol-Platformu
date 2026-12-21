using FleetControl.Contracts.Fleet;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Messaging;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Fleet.Application;

/// <summary>
/// Araçtan gelen onayı komut kaydına uygular ve durum değiştiyse <see cref="CommandAcknowledged"/> duyurur.
/// Yinelenen onay (broker tekrar teslimi ya da ajanın <c>duplicate</c> yanıtı) durumu değiştirmez.
/// </summary>
internal sealed class CommandAckService(ICommandRepository commands, IEventBus bus, ILogger<CommandAckService> logger)
{
    public async Task HandleAsync(string vehicleId, CommandAckMessage ack, CancellationToken ct)
    {
        var command = await commands.FindAsync(ack.CmdId, ct);
        if (command is null || command.VehicleId != vehicleId)
        {
            // Araç yalnız kendi komutunu onaylayabilir (konu ACL'i aracın kimliğini doğrular)
            logger.LogWarning("Bilinmeyen ya da başka araca ait komut onayı yok sayıldı: {CmdId} ({Status})",
                ack.CmdId, ack.Status);
            return;
        }

        if (!ack.TryGetStatus(out var status))
        {
            logger.LogInformation("Komut {CmdId} onayı: {Status} ({Detail}); durum {Current} kaldı",
                ack.CmdId, ack.Status, ack.Detail, command.Status.ToWire());
            return;
        }

        var at = MqttJson.FromEpochMs(ack.At);
        if (!command.ApplyAck(status, ack.Detail, at))
            return;

        await commands.SaveChangesAsync(ct);
        logger.LogInformation("Komut {CmdId} {Type}: {Status} {Detail}", command.CmdId, command.Type, ack.Status, ack.Detail);
        await bus.PublishAsync(new CommandAcknowledged(
            command.CmdId, vehicleId, command.Type, command.Status.ToWire(), command.AckDetail, at), ct);
    }
}
