namespace FleetControl.SharedKernel.Events;

/// <summary>Observer deseninde "konu": olayı bütün kayıtlı gözlemcilere iletir.</summary>
public interface IEventBus
{
    Task PublishAsync<T>(T @event, CancellationToken ct = default) where T : IIntegrationEvent;
}

/// <summary>Observer deseninde "gözlemci". Bir modül, başka bir modülün olayını bu arayüzle dinler.</summary>
public interface IEventHandler<in T> where T : IIntegrationEvent
{
    Task HandleAsync(T @event, CancellationToken ct);
}
