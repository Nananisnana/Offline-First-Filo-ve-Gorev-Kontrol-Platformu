using System.Text.Json;
using FleetControl.Contracts.Identity;
using FleetControl.Modules.Sync.Application;
using FleetControl.SharedKernel.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FleetControl.Modules.Sync.Controllers;

/// <summary>
/// Saha → bulut toplu veri ucu. Faz 4'te yalnız kimlik denetimi var (NFR-3: anahtarsız senkron reddedilir);
/// toplu verinin uygulanması Faz 6'da (ADR-07). Sıra: anahtar yok/yanlış → 401 (denetim kaydı), saha örneği → 409.
/// </summary>
[ApiController]
[Route("api/sync")]
public sealed class SyncController(SyncApiKeys keys, InstanceOptions instance, IAuditWriter audit) : ControllerBase
{
    [HttpPost("batches")]
    [AllowAnonymous]
    public async Task<IActionResult> Batches([FromBody] JsonElement batch, CancellationToken ct)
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

        return Problem(statusCode: 501, title: "Toplu veri uygulaması Faz 6'da");
    }
}
