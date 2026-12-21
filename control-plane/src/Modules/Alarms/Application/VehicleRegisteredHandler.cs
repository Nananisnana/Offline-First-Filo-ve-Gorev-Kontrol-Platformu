using FleetControl.Contracts.Fleet;
using FleetControl.SharedKernel.Events;

namespace FleetControl.Modules.Alarms.Application;

/// <summary>Yeni kaydolan araç kural kümesini hemen alsın (Observer: Fleet, Alarms'ı tanımaz).</summary>
internal sealed class VehicleRegisteredHandler(IConfigPublishQueue publisher) : IEventHandler<VehicleRegistered>
{
    public Task HandleAsync(VehicleRegistered e, CancellationToken ct)
    {
        publisher.Request(e.VehicleId);
        return Task.CompletedTask;
    }
}
