namespace FleetControl.SharedKernel.Domain;

/// <summary>
/// Olay kayıtlı aggregate'lerin tabanı. Durum yalnız olaylarla değişir:
/// <list type="bullet">
/// <item><see cref="Raise"/>: yeni olayı uygular ve kaydedilmeyi bekleyenlere ekler.</item>
/// <item><see cref="LoadFromHistory"/>: kayıttaki olayları sırayla uygulayarak durumu yeniden kurar.</item>
/// </list>
/// Aynı olay dizisi her zaman aynı durumu verir (deterministik yeniden kurma; anlık görüntü yok).
/// </summary>
public abstract class AggregateRoot
{
    private readonly List<IDomainEvent> _uncommitted = [];

    /// <summary>Uygulanan son olayın sürümü (ilk olay 1). Yeni akış için 0.</summary>
    public int Version { get; private set; }

    /// <summary>Kayıttan okunduğu andaki sürüm: <c>AppendAsync</c>'in beklenen sürümü.</summary>
    public int PersistedVersion => Version - _uncommitted.Count;

    public IReadOnlyList<IDomainEvent> UncommittedEvents => _uncommitted;

    /// <summary>Olayın durumu nasıl değiştirdiği. Geçersiz bir olgu durumu değiştirmeden geçilir.</summary>
    protected abstract void Apply(IDomainEvent e);

    protected void Raise(IDomainEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Apply(e);
        Version++;
        _uncommitted.Add(e);
    }

    public void LoadFromHistory(IEnumerable<IDomainEvent> history)
    {
        if (_uncommitted.Count > 0)
            throw new InvalidOperationException("Kaydedilmemiş olayı olan aggregate yeniden kurulamaz");
        foreach (var e in history)
        {
            Apply(e);
            Version++;
        }
    }

    public void MarkCommitted() => _uncommitted.Clear();
}
