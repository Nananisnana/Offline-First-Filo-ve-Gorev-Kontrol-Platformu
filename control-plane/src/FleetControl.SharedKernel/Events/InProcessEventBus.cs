using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FleetControl.SharedKernel.Events;

/// <summary>
/// Süreç içi, sıralı olay yolu. İşleyicileri DI kapsayıcısından alır ve sırayla çağırır.
/// Bir işleyicinin hatası loglanır ve yutulur: bir dinleyicinin arızası yayınlayanı
/// ya da diğer dinleyicileri durdurmaz. Olaylar kalıcı değildir (bilinen sınırlama TD-03).
/// MediatR yerine bilinçli olarak bu kadar küçük tutuldu (KISS, ADR-12).
/// </summary>
public sealed class InProcessEventBus(IServiceScopeFactory scopes, ILogger<InProcessEventBus> logger) : IEventBus
{
    public async Task PublishAsync<T>(T @event, CancellationToken ct = default) where T : IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(@event);

        // Her yayın kendi kapsamında: arka plan servislerinden (singleton) yayınlanan olayların
        // işleyicileri de scoped servisleri (DbContext) güvenle kullanabilir.
        await using var scope = scopes.CreateAsyncScope();
        var handlers = scope.ServiceProvider.GetServices<IEventHandler<T>>();

        foreach (var handler in handlers)
        {
            try
            {
                await handler.HandleAsync(@event, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Olay işleyicisi {Handler} {Event} olayında hata verdi",
                    handler.GetType().Name, typeof(T).Name);
            }
        }
    }
}
