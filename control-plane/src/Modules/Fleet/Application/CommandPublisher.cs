using FleetControl.Modules.Fleet.Domain;
using FleetControl.SharedKernel.Messaging;
using FleetControl.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Fleet.Application;

/// <summary>
/// Komutu <c>fleet/{vehicleId}/cmd</c> konusuna QoS 1 ile yayınlar. Broker kabul edince komut <c>sent</c> olur;
/// araç çevrimdışıysa mesaj aracın kalıcı oturumunda bekler. Yayın başarısızsa komut <c>pending</c> kalır
/// ve <see cref="CommandMaintenance"/> süresi dolmadan yeniden dener.
/// </summary>
internal sealed class CommandPublisher(IMqttPublisher mqtt, IClock clock, ILogger<CommandPublisher> logger)
{
    public async Task<bool> TryPublishAsync(VehicleCommand command, CancellationToken ct)
    {
        try
        {
            var payload = MqttJson.Serialize(CommandMessage.From(command));
            await mqtt.PublishAsync(MqttTopics.For(command.VehicleId, MqttTopics.Command), payload, retain: false, ct);
            command.MarkSent(clock.UtcNow);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Komut yayınlanamadı, pending kaldı: {CmdId} {Type} → {VehicleId}: {Error}",
                command.CmdId, command.Type, command.VehicleId, ex.Message);
            return false;
        }
    }
}
