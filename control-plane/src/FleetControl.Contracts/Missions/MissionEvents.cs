using FleetControl.SharedKernel.Events;

namespace FleetControl.Contracts.Missions;

public sealed record MissionStateChanged(
    Guid MissionId, string? VehicleId, string State, int CurrentWaypoint, int Version)
    : IIntegrationEvent;
