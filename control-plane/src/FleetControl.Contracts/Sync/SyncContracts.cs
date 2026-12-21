using System.Text.Json;
using FleetControl.SharedKernel.Events;

namespace FleetControl.Contracts.Sync;

/// <summary>
/// Saha tarafında bir akışın imleçten sonraki kayıtlarını okur. Her modül kendi akışı için
/// bir gerçekleme kaydeder; yeni akış eklemek Sync modülünü değiştirmez (OCP).
/// </summary>
public interface ISyncSource
{
    string Stream { get; }
    Task<SyncBatch> ReadAsync(long afterSeq, int max, CancellationToken ct);
}

/// <summary>Bulut tarafında bir akışın toplu kaydını yinelemeye dayanıklı biçimde uygular.</summary>
public interface ISyncSink
{
    string Stream { get; }
    Task<SyncResult> ApplyAsync(SyncBatch batch, CancellationToken ct);
}

public sealed record SyncBatch(string Stream, long FromSeq, long ToSeq, IReadOnlyList<JsonElement> Items);

public sealed record SyncResult(int Accepted, int Duplicates);

public sealed record SyncBatchApplied(string Stream, string InstanceId, long ToSeq, int Accepted, int Duplicates)
    : IIntegrationEvent;
