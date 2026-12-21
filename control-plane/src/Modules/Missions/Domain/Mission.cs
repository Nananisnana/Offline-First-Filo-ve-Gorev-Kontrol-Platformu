using FleetControl.SharedKernel.Domain;

namespace FleetControl.Modules.Missions.Domain;

internal enum AbortOutcome
{
    /// <summary>Araç görevi yürütmüyordu: iptal sunucuda kaydedildi (<see cref="MissionAborted"/>).</summary>
    AbortedOnServer,

    /// <summary>Araç yürütüyor: iptali araç yapar ve <see cref="MissionAborted"/> olgusunu bildirir.</summary>
    VehicleMustAbort,
}

/// <summary>
/// Olay kayıtlı görev (aggregate). Durumu yalnız olaylardan kurulur; davranışı o anki
/// <see cref="MissionState"/> nesnesine devreder (State deseni).
///
/// İki tür değişiklik vardır:
/// <list type="bullet">
/// <item>Operatör istekleri (<see cref="Assign"/>, <c>Request…</c>): duruma göre denetlenir, izin yoksa 409.</item>
/// <item>Araçtan gelen olgular (<see cref="ApplyFact"/>): her zaman kayda girer; geçerli durumdan geçersiz bir
/// geçiş gösteriyorsa durum değişmez. Aynı kural yeniden kurmada da uygulandığı için sonuç deterministiktir.</item>
/// </list>
/// </summary>
internal sealed class Mission : AggregateRoot
{
    public const int MaxNameLength = 100;
    public const int MaxWaypoints = 50;

    private readonly List<Waypoint> _waypoints = [];

    public Guid Id { get; }
    public bool Exists { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? VehicleId { get; private set; }
    public IReadOnlyList<Waypoint> Waypoints => _waypoints;
    public int CurrentWaypoint { get; private set; } = -1;
    public MissionState State { get; private set; } = MissionState.Draft;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    /// <summary>Kayıtta olup durumu değiştirmeyen (geçersiz geçişli) olgu sayısı.</summary>
    public int IgnoredFacts { get; private set; }

    public MissionStatus Status => State.Status;
    public bool IsFinished => State.IsFinished;

    private Mission(Guid id) => Id = id;

    public static Mission Create(Guid id, string name, IReadOnlyList<Waypoint> waypoints, DateTimeOffset at)
    {
        if (id == Guid.Empty) throw new MissionValidationException("Görev kimliği boş olamaz");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength)
            throw new MissionValidationException($"Ad 1-{MaxNameLength} karakter olmalı");
        if (waypoints is null || waypoints.Count is 0 or > MaxWaypoints)
            throw new MissionValidationException($"Görevde 1-{MaxWaypoints} waypoint olmalı");
        for (var i = 0; i < waypoints.Count; i++)
        {
            if (waypoints[i].Validate() is { } error)
                throw new MissionValidationException($"Waypoint {i}: {error}");
        }

        var mission = new Mission(id);
        mission.Raise(new MissionCreated(name.Trim(), [.. waypoints]) { OccurredAt = at });
        return mission;
    }

    /// <summary>Kayıttaki olaylardan yeniden kurar. Akışta <see cref="MissionCreated"/> yoksa <see cref="Exists"/> false.</summary>
    /// <param name="onApplied">Her olaydan sonra çağrılır: olay durum makinesine uydu mu (zaman çizelgesi, uyarı logu).</param>
    public static Mission Rehydrate(Guid id, IEnumerable<IDomainEvent> history, Action<IDomainEvent, bool>? onApplied = null)
    {
        var mission = new Mission(id);
        if (onApplied is null)
        {
            mission.LoadFromHistory(history);
            return mission;
        }

        foreach (var e in history)
        {
            var ignoredBefore = mission.IgnoredFacts;
            mission.LoadFromHistory([e]);
            onApplied(e, mission.IgnoredFacts == ignoredBefore);
        }

        return mission;
    }

    public void Assign(string vehicleId, DateTimeOffset at)
    {
        State.EnsureCanAssign();
        if (string.IsNullOrWhiteSpace(vehicleId)) throw new MissionValidationException("Araç kimliği boş olamaz");
        Raise(new MissionAssigned(vehicleId) { OccurredAt = at });
    }

    // Başlat/duraklat/sürdür olay üretmez: araca komut gider, durum aracın bildirdiği olguyla değişir.
    public void RequestStart() => State.EnsureCanStart();
    public void RequestPause() => State.EnsureCanPause();
    public void RequestResume() => State.EnsureCanResume();

    public AbortOutcome RequestAbort(string reason, DateTimeOffset at)
    {
        State.EnsureCanAbort();
        if (!State.ServerMayAbort) return AbortOutcome.VehicleMustAbort;
        Raise(new MissionAborted(string.IsNullOrWhiteSpace(reason) ? "operator" : reason) { OccurredAt = at });
        return AbortOutcome.AbortedOnServer;
    }

    /// <summary>Araçtan gelen olguyu kaydeder.</summary>
    /// <returns>Durum makinesine uyduysa <c>true</c>; geçersiz geçişse <c>false</c> (olgu yine de kayıtta).</returns>
    public bool ApplyFact(IDomainEvent fact)
    {
        var accepted = Exists && Transition(fact) is not null;
        Raise(fact);
        return accepted;
    }

    protected override void Apply(IDomainEvent e)
    {
        if (e is MissionCreated created)
        {
            if (Exists) { IgnoredFacts++; return; }
            Exists = true;
            Name = created.Name;
            _waypoints.AddRange(created.Waypoints);
            CreatedAt = created.OccurredAt;
            State = MissionState.Draft;
            return;
        }

        var next = Exists ? Transition(e) : null;
        if (next is null)
        {
            IgnoredFacts++;
            return;
        }

        switch (e)
        {
            case MissionAssigned assigned:
                VehicleId = assigned.VehicleId;
                break;
            case MissionStarted:
                StartedAt ??= e.OccurredAt;
                break;
            case WaypointReached reached:
                CurrentWaypoint = Math.Max(CurrentWaypoint, reached.Index);
                break;
            case MissionCompleted:
                CurrentWaypoint = _waypoints.Count - 1;
                break;
        }

        if (next.IsFinished) FinishedAt = e.OccurredAt;
        State = next;
    }

    /// <summary>Durum nesnesinin kararı + görev verisine bağlı denetimler (waypoint sırası aralıkta mı).</summary>
    private MissionState? Transition(IDomainEvent e)
    {
        if (e is WaypointReached { Index: var i } && (i < 0 || i >= _waypoints.Count)) return null;
        return State.Next(e);
    }
}

/// <summary>Görev verisi geçersiz (HTTP 400).</summary>
internal sealed class MissionValidationException(string message) : Exception(message);
