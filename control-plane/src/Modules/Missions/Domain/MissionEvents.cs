using FleetControl.SharedKernel.Domain;

namespace FleetControl.Modules.Missions.Domain;

// Görevin alan olayları (plan 6.3). Kaynak: S = sunucu, A = araç.

/// <summary>S: görev oluşturuldu → Draft.</summary>
internal sealed record MissionCreated(string Name, IReadOnlyList<Waypoint> Waypoints) : DomainEvent;

/// <summary>S: Draft → Assigned.</summary>
internal sealed record MissionAssigned(string VehicleId) : DomainEvent;

/// <summary>A: araç görevi yükledi. Assigned → Accepted.</summary>
internal sealed record MissionAccepted : DomainEvent;

/// <summary>A: Accepted → Running.</summary>
internal sealed record MissionStarted : DomainEvent;

/// <summary>A: Running → Running; <paramref name="Index"/> sıfırdan başlar.</summary>
internal sealed record WaypointReached(int Index) : DomainEvent;

/// <summary>A: Running → Paused.</summary>
internal sealed record MissionPaused : DomainEvent;

/// <summary>A: Paused → Running.</summary>
internal sealed record MissionResumed : DomainEvent;

/// <summary>A: son waypoint'e varıldı. Running → Completed.</summary>
internal sealed record MissionCompleted : DomainEvent;

/// <summary>A (bitmemiş her durumda) ya da S (yalnız Draft/Assigned iken) → Aborted.</summary>
internal sealed record MissionAborted(string Reason) : DomainEvent;

/// <summary>A: Assigned/Accepted/Running/Paused → Failed.</summary>
internal sealed record MissionFailed(string Reason) : DomainEvent;
