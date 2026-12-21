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

internal sealed class RecordingMqttPublisher : FleetControl.SharedKernel.Messaging.IMqttPublisher
{
    private readonly object _gate = new();
    private readonly List<(string Topic, string Payload, bool Retain)> _published = [];

    /// <summary>true iken yayın broker yokmuş gibi hata verir.</summary>
    public bool Offline { get; set; }

    public IReadOnlyList<(string Topic, string Payload, bool Retain)> Published
    {
        get { lock (_gate) return [.. _published]; }
    }

    public Task PublishAsync(string topic, ReadOnlyMemory<byte> payload, bool retain, CancellationToken ct = default)
    {
        if (Offline) throw new InvalidOperationException("broker yok");
        lock (_gate) _published.Add((topic, System.Text.Encoding.UTF8.GetString(payload.Span), retain));
        return Task.CompletedTask;
    }
}
