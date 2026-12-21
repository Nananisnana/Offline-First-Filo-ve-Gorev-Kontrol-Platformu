using FleetControl.Contracts.Telemetry;
using Microsoft.AspNetCore.Mvc;

namespace FleetControl.Modules.Telemetry.Controllers;

/// <summary>MVC Controller: HTTP isteğini karşılar, işi Facade'a devreder, JSON döner (View panelde).</summary>
[ApiController]
[Route("api/vehicles/{vehicleId}/telemetry")]
public sealed class TelemetryController(ITelemetryQueries queries) : ControllerBase
{
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan MaxWindow = TimeSpan.FromHours(24);

    /// <summary>Zaman penceresi; <paramref name="bucket"/> saniye verilirse kovalara ortalanır.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TelemetryPoint>>> Window(
        string vehicleId, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to,
        [FromQuery] int? bucket, CancellationToken ct)
    {
        var end = to ?? DateTimeOffset.UtcNow;
        var start = from ?? end - DefaultWindow;
        if (start >= end)
            return Problem(statusCode: 400, title: "Geçersiz pencere", detail: "from, to'dan önce olmalı");
        if (end - start > MaxWindow)
            return Problem(statusCode: 400, title: "Pencere çok geniş", detail: $"En çok {MaxWindow.TotalHours} saat");
        if (bucket is <= 0)
            return Problem(statusCode: 400, title: "Geçersiz kova", detail: "bucket saniye cinsinden pozitif olmalı");

        var bucketSpan = bucket is { } b ? TimeSpan.FromSeconds(b) : (TimeSpan?)null;
        return Ok(await queries.WindowAsync(vehicleId, start, end, bucketSpan, ct));
    }

    [HttpGet("latest")]
    public async Task<ActionResult<TelemetryPoint>> Latest(string vehicleId, CancellationToken ct) =>
        await queries.LatestAsync(vehicleId, ct) is { } point
            ? Ok(point)
            : Problem(statusCode: 404, title: "Telemetri yok", detail: $"{vehicleId} için örnek bulunamadı");
}
