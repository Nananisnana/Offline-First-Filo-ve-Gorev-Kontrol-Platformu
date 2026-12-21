using System.Text.Json;
using FleetControl.Modules.Alarms.Application;
using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Alarms.Infrastructure;

/// <summary>
/// <c>fleet/+/events</c> içinden alarm olaylarını alır (görev olayları Missions'ın), kablo biçimini alan olgusuna
/// çevirir ve <see cref="AlarmFactService"/>'e verir. <c>AlarmRaised.data</c>: alarmId, ruleId, severity, metric,
/// op, value, threshold, actions; <c>AlarmCleared.data</c>: alarmId, reason, value.
/// </summary>
internal sealed class AlarmEventsMqttHandler(IServiceScopeFactory scopes, ILogger<AlarmEventsMqttHandler> logger)
    : IMqttInboundHandler
{
    public string TopicSuffix => MqttTopics.Events;

    public async Task HandleAsync(string vehicleId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var message = VehicleEventsMessage.Parse(vehicleId, payload);
        var alarmEvents = message.Events.Where(e => AlarmEventTypes.FromVehicle.Contains(e.Type)).ToList();
        if (alarmEvents.Count == 0) return;

        await using var scope = scopes.CreateAsyncScope();
        var facts = scope.ServiceProvider.GetRequiredService<AlarmFactService>();
        foreach (var e in alarmEvents)
        {
            if (!TryMap(vehicleId, e, out var alarmId, out var fact, out var error))
            {
                logger.LogWarning("Bozuk alarm olayı atlandı: {Type} {EventId}: {Error}", e.Type, e.EventId, error);
                continue;
            }

            await facts.RecordAsync(vehicleId, e.EventId, alarmId, fact, ct);
        }
    }

    internal static bool TryMap(string vehicleId, VehicleEvent e, out Guid alarmId, out IDomainEvent fact, out string? error)
    {
        alarmId = Guid.Empty;
        fact = null!;
        error = null;
        var d = e.Data;
        if (d.ValueKind != JsonValueKind.Object || !d.TryGetProperty("alarmId", out var id) || !id.TryGetGuid(out alarmId))
        {
            error = "data.alarmId yok ya da geçersiz";
            return false;
        }

        DomainEvent? mapped = e.Type switch
        {
            nameof(AlarmRaised) when Text(d, "ruleId") is { } ruleId && Text(d, "metric") is { } metric
                                     && Number(d, "value") is { } value && Number(d, "threshold") is { } threshold
                => new AlarmRaised(vehicleId, ruleId, Text(d, "severity") ?? "warning", metric, Text(d, "op") ?? "?",
                    value, threshold, Strings(d, "actions")),
            nameof(AlarmCleared) => new AlarmCleared(Text(d, "reason") ?? "condition_cleared", Number(d, "value")),
            _ => null,
        };
        if (mapped is null)
        {
            error = "eksik alan (ruleId, metric, value, threshold)";
            return false;
        }

        fact = mapped with { OccurredAt = e.OccurredAtUtc };
        return true;
    }

    private static string? Text(JsonElement d, string name) =>
        d.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Number(JsonElement d, string name) =>
        d.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static IReadOnlyList<string> Strings(JsonElement d, string name) =>
        d.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];
}
