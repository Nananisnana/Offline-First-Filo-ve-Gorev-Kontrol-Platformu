using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Live;
using FleetControl.SharedKernel.Time;

namespace FleetControl.Tests.Fakes;

internal sealed class RecordingEventBus : IEventBus
{
    public List<IIntegrationEvent> Published { get; } = [];

    public Task PublishAsync<T>(T @event, CancellationToken ct = default) where T : IIntegrationEvent
    {
        Published.Add(@event);
        return Task.CompletedTask;
    }

    public IEnumerable<T> OfType<T>() => Published.OfType<T>();
}

internal sealed class RecordingLivePush : ILivePush
{
    public List<(string Target, string Name, object Payload)> Pushed { get; } = [];
    public bool Fail { get; set; }

    public Task ToFleetAsync(string name, object payload, CancellationToken ct = default) => Record("fleet", name, payload);

    public Task ToVehicleAsync(string vehicleId, string name, object payload, CancellationToken ct = default) =>
        Record($"vehicle:{vehicleId}", name, payload);

    private Task Record(string target, string name, object payload)
    {
        if (Fail) throw new InvalidOperationException("canlı itme bozuk");
        Pushed.Add((target, name, payload));
        return Task.CompletedTask;
    }
}

internal sealed class FakeClock(DateTimeOffset start) : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = start;

    public void Advance(TimeSpan by) => UtcNow += by;
}
