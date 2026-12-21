using FleetControl.Modules.Fleet.Domain;

namespace FleetControl.Modules.Fleet.Application;

/// <summary><c>fleet/{vehicleId}/state</c> mesajı (şema v1). LWT yalnız <c>online=false</c> taşır.</summary>
internal sealed record StateMessage(
    int V,
    string VehicleId,
    bool Online,
    string? Reason,
    string? AgentVersion,
    string? Adapter,
    IReadOnlyList<string>? Capabilities,
    long LastSeq,
    int PendingOutbox,
    int ConfigVersion)
{
    public VehicleStateReport ToReport() =>
        new(Online, Reason, AgentVersion, Adapter, Capabilities ?? [], LastSeq, PendingOutbox, ConfigVersion);
}
