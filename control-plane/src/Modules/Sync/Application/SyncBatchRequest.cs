using System.Text.Json;

namespace FleetControl.Modules.Sync.Application;

/// <summary><c>POST /api/sync/batches</c> gövdesi (saha → bulut).</summary>
public sealed record SyncBatchRequest(string InstanceId, string Stream, long FromSeq, long ToSeq, IReadOnlyList<JsonElement> Items);

/// <summary><c>POST /api/sync/batches</c> yanıtı.</summary>
public sealed record SyncBatchResponse(int Accepted, int Duplicates);
