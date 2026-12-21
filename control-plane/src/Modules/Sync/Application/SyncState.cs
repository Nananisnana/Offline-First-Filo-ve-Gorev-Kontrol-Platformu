using FleetControl.Contracts.Sync;

namespace FleetControl.Modules.Sync.Application;

/// <summary>Saha tarafında bir akışın imleci (<c>sync.cursors</c> satırı).</summary>
public sealed record SyncCursor(
    string Stream, long LastSeq, DateTimeOffset? LastSuccessAt, string? LastError, DateTimeOffset? LastErrorAt);

/// <summary>Bulut tarafında bir saha örneğinin bir akışından gelenlerin özeti (<c>sync.inbound</c> satırı).</summary>
public sealed record SyncInbound(
    string Stream, string InstanceId, long LastToSeq, DateTimeOffset LastReceivedAt, long Batches, long TotalAccepted,
    long TotalDuplicates);

/// <summary>Senkron durumunun kalıcı kısmı (Repository). Gerçeklemesi Infrastructure'da, ham Npgsql.</summary>
public interface ISyncStateStore
{
    Task<IReadOnlyDictionary<string, SyncCursor>> GetCursorsAsync(CancellationToken ct);

    /// <summary>Toplu bulutta onaylandı: imleç <paramref name="lastSeq"/>'e ilerler, akışın son hatası silinir.</summary>
    Task SaveSuccessAsync(string stream, long lastSeq, CancellationToken ct);

    /// <summary>Gönderim başarısız: imleç yerinde kalır, hata kaydedilir.</summary>
    Task SaveErrorAsync(string stream, string error, CancellationToken ct);

    Task RecordInboundAsync(string stream, string instanceId, long toSeq, SyncResult result, CancellationToken ct);

    Task<IReadOnlyList<SyncInbound>> GetInboundAsync(CancellationToken ct);
}

/// <summary>Toplunun buluta taşınması (Strategy): üretimde HTTP, testte bellek içi sunucu.</summary>
public interface ISyncTransport
{
    /// <exception cref="SyncTransportException">Bulut ulaşılamadı ya da toplunun tamamını onaylamadı.</exception>
    Task<SyncResult> SendAsync(SyncBatch batch, CancellationToken ct);
}

public sealed class SyncTransportException(string message, Exception? inner = null) : Exception(message, inner);
