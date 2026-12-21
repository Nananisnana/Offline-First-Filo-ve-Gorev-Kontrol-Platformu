using FleetControl.Modules.Telemetry.Domain;

namespace FleetControl.Modules.Telemetry.Application;

/// <summary>MQTT işleyicisi ile toplu yazıcı arasındaki sınırlı tampon (dolunca bekletir: geri basınç).</summary>
internal interface ITelemetryBuffer
{
    ValueTask EnqueueAsync(TelemetryRow row, CancellationToken ct);
}

/// <summary>Toplu, yinelemeye dayanıklı yazım (Repository). Dönen değer: gerçekten eklenen satır sayısı.</summary>
internal interface ITelemetryStore
{
    Task<int> InsertAsync(IReadOnlyList<TelemetryRow> rows, CancellationToken ct);
}
