using FleetControl.SharedKernel.Events;

namespace FleetControl.Contracts.Fleet;

public sealed record VehicleRegistered(string VehicleId, string Name, string Adapter, IReadOnlyList<string> Capabilities)
    : IIntegrationEvent;

public sealed record VehiclePresenceChanged(string VehicleId, bool Online, DateTimeOffset At, string? Reason)
    : IIntegrationEvent;

public sealed record CommandAcknowledged(
    Guid CmdId, string VehicleId, string Type, string Status, string? Detail, DateTimeOffset At)
    : IIntegrationEvent;
