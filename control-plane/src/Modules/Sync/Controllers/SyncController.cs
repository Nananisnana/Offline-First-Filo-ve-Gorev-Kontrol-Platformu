using System.Text.Json;
using FleetControl.Contracts.Identity;
using FleetControl.Contracts.Sync;
using FleetControl.Modules.Sync.Application;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FleetControl.Modules.Sync.Controllers;

/// <summary>
/// Senkron uçları (ADR-07).
/// <list type="bullet">
/// <item><c>POST batches</c>: saha → bulut toplu veri. Sıra: anahtar yok/yanlış → 401 (denetim kaydı), saha örneği → 409,
/// biçim hatası → 400, bilinmeyen akış → 400, aksi halde akışın alıcısı uygular → 200 {accepted, duplicates}.</item>
/// <item><c>GET status</c>: sahada imleçler ve bekleyenler, bulutta hangi örnekten en son ne geldiği.</item>
/// <item><c>POST run</c>: sahada bir turu hemen başlatır (operatör).</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/sync")]
public sealed class SyncController(
    SyncApiKeys keys, InstanceOptions instance, IAuditWriter audit, ISyncStateStore state, IEventBus bus,
    IEnumerable<ISyncSink> sinks, IEnumerable<ISyncSource> sources, SyncOptions options, SyncStatus status,
    SyncTrigger trigger) : ControllerBase
{
    [HttpPost("batches")]
    [AllowAnonymous]
    [AllowOnCloud]
    [RequestSizeLimit(16 * 1024 * 1024)]
    public async Task<IActionResult> Batches([FromBody] JsonElement body, CancellationToken ct)
    {
        if (!keys.IsValid(Request.Headers[SyncApiKeys.Header]))
        {
            await audit.WriteAsAsync("sync-client", "sync.rejected", "POST /api/sync/batches",
                new { remote = HttpContext.Connection.RemoteIpAddress?.ToString() }, ct);
            return Problem(statusCode: 401, title: "Geçerli senkron API anahtarı gerekli",
                detail: $"{SyncApiKeys.Header} başlığı eksik ya da yanlış");
        }

        if (!instance.IsCloud)
            return Problem(statusCode: 409, title: "Bu örnek senkron verisi kabul etmez", detail: "Yalnız MODE=cloud");

        SyncBatchRequest? request;
        try
        {
            request = body.Deserialize<SyncBatchRequest>(JsonSerializerOptions.Web);
        }
        catch (JsonException ex)
        {
            return Problem(statusCode: 400, title: "Toplu çözülemedi", detail: ex.Message);
        }

        if (request is null || string.IsNullOrWhiteSpace(request.InstanceId) || request.InstanceId.Length > 64
            || string.IsNullOrWhiteSpace(request.Stream) || request.Items is null)
            return Problem(statusCode: 400, title: "instanceId (en çok 64 karakter), stream ve items zorunlu");
        if (request.Items.Count > SyncLimits.MaxItemsPerBatch)
            return Problem(statusCode: 400, title: $"Bir toplu en çok {SyncLimits.MaxItemsPerBatch} kayıt içerebilir");

        var sink = sinks.FirstOrDefault(s => s.Stream == request.Stream);
        if (sink is null)
            return Problem(statusCode: 400, title: $"Bilinmeyen akış: {request.Stream}");

        SyncResult result;
        try
        {
            result = await sink.ApplyAsync(
                new SyncBatch(request.Stream, request.FromSeq, request.ToSeq, request.Items), ct);
        }
        catch (SyncPayloadException ex)
        {
            return Problem(statusCode: 400, title: "Toplu içinde geçersiz kayıt", detail: ex.Message);
        }

        await state.RecordInboundAsync(request.Stream, request.InstanceId, request.ToSeq, result, ct);
        await bus.PublishAsync(new SyncBatchApplied(
            request.Stream, request.InstanceId, request.ToSeq, result.Accepted, result.Duplicates), ct);
        return Ok(new SyncBatchResponse(result.Accepted, result.Duplicates));
    }

    /// <summary>Senkron durumu (giriş yapmış herkes). Panel üst çubuğundaki rozet bunu yoklar.</summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        if (instance.IsCloud)
        {
            var inbound = await state.GetInboundAsync(ct);
            return Ok(new
            {
                mode = "cloud",
                instanceId = instance.InstanceId,
                lastReceivedAt = inbound.Count == 0 ? (DateTimeOffset?)null : inbound.Max(i => i.LastReceivedAt),
                inbound,
            });
        }

        var cursors = await state.GetCursorsAsync(ct);
        var streams = new List<object>();
        long pendingTotal = 0;
        foreach (var source in sources)
        {
            var cursor = cursors.GetValueOrDefault(source.Stream);
            var pending = await source.PendingAsync(cursor?.LastSeq ?? 0, ct);
            pendingTotal += pending;
            streams.Add(new
            {
                stream = source.Stream,
                cursor = cursor?.LastSeq ?? 0,
                pending,
                lastSuccessAt = cursor?.LastSuccessAt,
                lastError = cursor?.LastError,
                lastErrorAt = cursor?.LastErrorAt,
            });
        }

        var run = status.Current;
        return Ok(new
        {
            mode = "field",
            instanceId = instance.InstanceId,
            enabled = options.Enabled,
            cloudUrl = options.CloudUrl,
            intervalSeconds = options.Interval.TotalSeconds,
            run.LastRunAt,
            run.LastSuccessAt,
            run.LastError,
            run.ConsecutiveFailures,
            run.NextAttemptAt,
            pendingTotal,
            streams,
        });
    }

    /// <summary>Saha örneğinde bir senkron turunu hemen başlatır (bekleme süresini kısaltır).</summary>
    [HttpPost("run")]
    [Authorize(Policy = Policies.Operator)]
    public IActionResult Run()
    {
        if (instance.IsCloud || !options.Enabled)
            return Problem(statusCode: 409, title: "Senkron bu örnekte kapalı", detail: "Yalnız MODE=field ve Sync:CloudUrl dolu");

        trigger.Request();
        return Accepted();
    }
}
