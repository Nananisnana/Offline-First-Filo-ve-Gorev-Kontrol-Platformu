namespace FleetControl.Modules.Sync.Application;

/// <summary>Son senkron turlarının bellek içi özeti (durum ucu ve panel rozeti için). Kalıcı kısım <see cref="ISyncStateStore"/>.</summary>
public sealed class SyncStatus
{
    private readonly Lock _lock = new();
    private Snapshot _current = new(null, null, null, 0, null, 0);

    public sealed record Snapshot(
        DateTimeOffset? LastRunAt, DateTimeOffset? LastSuccessAt, string? LastError, int ConsecutiveFailures,
        DateTimeOffset? NextAttemptAt, int LastRunItems);

    public Snapshot Current
    {
        get { lock (_lock) return _current; }
    }

    public void Succeeded(DateTimeOffset at, int items)
    {
        lock (_lock) _current = _current with { LastRunAt = at, LastSuccessAt = at, LastError = null, ConsecutiveFailures = 0, LastRunItems = items };
    }

    public int Failed(DateTimeOffset at, string error)
    {
        lock (_lock)
        {
            _current = _current with { LastRunAt = at, LastError = error, ConsecutiveFailures = _current.ConsecutiveFailures + 1, LastRunItems = 0 };
            return _current.ConsecutiveFailures;
        }
    }

    public void Scheduled(DateTimeOffset next)
    {
        lock (_lock) _current = _current with { NextAttemptAt = next };
    }
}

/// <summary>"Şimdi senkronize et": arka plan servisinin beklemesini erken bitirir.</summary>
public sealed class SyncTrigger
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Request()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Zaten bekleyen bir istek var; ikincisi aynı turu tetikler.
        }
    }

    /// <returns>Erken tetiklendiyse true.</returns>
    public Task<bool> WaitAsync(TimeSpan delay, CancellationToken ct) => _signal.WaitAsync(delay, ct);
}
