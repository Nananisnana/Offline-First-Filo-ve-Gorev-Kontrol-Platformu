namespace FleetControl.Contracts.Fleet;

/// <summary>
/// Araca komut göndermenin tek yolu (Facade). Missions modülü Fleet'in tablolarını ya da
/// MQTT konularını bilmeden görev komutu gönderir.
/// </summary>
public interface ICommandDispatcher
{
    /// <returns>Oluşturulan komutun kimliği (<c>cmdId</c>).</returns>
    Task<Guid> SendAsync(string vehicleId, string type, object args, TimeSpan ttl, string actor, CancellationToken ct);
}

/// <summary>Komut tipleri (plan 6.4). Ajandaki <c>CommandFactory</c> aynı adlarla sınıf üretir.</summary>
public static class CommandTypes
{
    public const string MissionAssign = "mission.assign";
    public const string MissionStart = "mission.start";
    public const string MissionPause = "mission.pause";
    public const string MissionResume = "mission.resume";
    public const string MissionAbort = "mission.abort";
    public const string VehicleStop = "vehicle.stop";
    public const string VehicleSurface = "vehicle.surface";
    public const string AgentPing = "agent.ping";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        MissionAssign, MissionStart, MissionPause, MissionResume, MissionAbort,
        VehicleStop, VehicleSurface, AgentPing,
    };
}
