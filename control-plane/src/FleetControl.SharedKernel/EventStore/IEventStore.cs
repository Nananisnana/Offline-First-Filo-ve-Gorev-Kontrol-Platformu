using Npgsql;

namespace FleetControl.SharedKernel.EventStore;

/// <summary>
/// Ekleme-yalnız olay kaydı (ADR-04). Her modül kendi şemasında kendi kaydını tutar
/// (<c>missions.events</c>, <c>alarms.events</c>).
/// </summary>
public interface IEventStore
{
    /// <summary>
    /// Sunucu kaynaklı olaylar: akışın sürümü <paramref name="expectedVersion"/> değilse
    /// <see cref="ConcurrencyException"/>. Yeni akış için beklenen sürüm 0.
    /// </summary>
    Task<IReadOnlyList<StoredEvent>> AppendAsync(
        Guid streamId, int expectedVersion, IReadOnlyList<NewEvent> events, CancellationToken ct = default);

    /// <summary>
    /// Araçtan gelen olgu: sürüm denetimi yok, akışın sonuna eklenir. Aynı <c>event_id</c> ikinci kez
    /// gelirse hiçbir şey yapılmaz (yinelemeye dayanıklı alıcı).
    /// </summary>
    Task<FactAppendResult> AppendFactAsync(Guid streamId, NewEvent fact, CancellationToken ct = default);

    /// <summary>Başka bir örnekten gelen olayları kendi sürümleriyle ekler (senkron, Faz 6). Eklenen sayısını döner.</summary>
    Task<int> AppendRawAsync(IReadOnlyList<StoredEvent> events, CancellationToken ct = default);

    Task<IReadOnlyList<StoredEvent>> ReadStreamAsync(Guid streamId, CancellationToken ct = default);

    /// <summary>Bütün akışlar, <c>global_seq</c> sırasıyla (senkron imleci).</summary>
    Task<IReadOnlyList<StoredEvent>> ReadAllAsync(long afterGlobalSeq, int max, CancellationToken ct = default);

    /// <summary>
    /// Senkron okuması: <see cref="ReadAllAsync"/> gibi, ama son <paramref name="settleSeconds"/> saniyede başlamış
    /// işlemlerin olayları ve onlardan sonraki olaylar bu turda dönmez (kararlılık penceresi, ADR-07).
    /// </summary>
    Task<IReadOnlyList<StoredEvent>> ReadSettledAsync(
        long afterGlobalSeq, int max, double settleSeconds, CancellationToken ct = default);

    /// <summary><paramref name="afterGlobalSeq"/>'ten sonraki olay sayısı (senkron durum ekranı).</summary>
    Task<long> CountAfterAsync(long afterGlobalSeq, CancellationToken ct = default);
}

/// <summary>
/// Okuma modelini, olayın eklendiği veritabanı işleminin içinde güncelleyen projeksiyon.
/// İşlem geri alınırsa okuma modeli de geri alınır: kayıt ile okuma modeli hiçbir an ayrışmaz.
/// </summary>
public interface IStreamProjector
{
    Task ProjectAsync(ProjectionContext context, CancellationToken ct);
}

/// <param name="Stream">Akışın eklemeden sonraki tamamı (sürüm sırasıyla).</param>
/// <param name="Appended">Bu işlemde eklenenler.</param>
public sealed record ProjectionContext(
    NpgsqlConnection Connection,
    NpgsqlTransaction Transaction,
    Guid StreamId,
    IReadOnlyList<StoredEvent> Stream,
    IReadOnlyList<StoredEvent> Appended);
