using FleetControl.SharedKernel.Domain;

namespace FleetControl.Modules.Missions.Domain;

internal enum MissionStatus
{
    Draft,
    Assigned,
    Accepted,
    Running,
    Paused,
    Completed,
    Aborted,
    Failed,
}

/// <summary>
/// State deseni: görevin her durumu bir sınıftır ve iki şeye karar verir:
/// <list type="number">
/// <item>Operatör isteği bu durumda yapılabilir mi (<c>EnsureCan…</c>; izin yoksa
/// <see cref="InvalidMissionTransitionException"/> → HTTP 409).</item>
/// <item>Gelen olay hangi duruma götürür (<see cref="Next"/>; geçersizse <c>null</c>: olay saklanır ama durum değişmez).</item>
/// </list>
/// Varsayılanlar "izin yok"tur; her durum yalnız kendi izin verdiğini geçersiz kılar. Böylece kurallar
/// tek bir büyük <c>switch</c>'te değil, ilgili durumun içinde durur (OCP: yeni durum = yeni sınıf).
/// Durum nesneleri değişmezdir ve paylaşılır.
/// </summary>
internal abstract class MissionState
{
    public static readonly MissionState Draft = new DraftState();
    public static readonly MissionState Assigned = new AssignedState();
    public static readonly MissionState Accepted = new AcceptedState();
    public static readonly MissionState Running = new RunningState();
    public static readonly MissionState Paused = new PausedState();
    public static readonly MissionState Completed = new CompletedState();
    public static readonly MissionState Aborted = new AbortedState();
    public static readonly MissionState Failed = new FailedState();

    public abstract MissionStatus Status { get; }

    public virtual bool IsFinished => false;

    /// <summary>Araç görevi henüz yürütmüyorsa iptal sunucuda hemen kaydedilir; yürütüyorsa araca komut gider.</summary>
    public virtual bool ServerMayAbort => false;

    public virtual void EnsureCanAssign() => throw Denied("assign");
    public virtual void EnsureCanStart() => throw Denied("start");
    public virtual void EnsureCanPause() => throw Denied("pause");
    public virtual void EnsureCanResume() => throw Denied("resume");

    public virtual void EnsureCanAbort()
    {
        if (IsFinished) throw Denied("abort");
    }

    /// <summary>Olayın götürdüğü durum; bu durumda geçersizse <c>null</c>.</summary>
    public abstract MissionState? Next(IDomainEvent e);

    public override string ToString() => Status.ToString();

    protected InvalidMissionTransitionException Denied(string operation) => new(Status, operation);

    /// <summary>Bitmemiş durumlarda araç iptal ya da hata bildirebilir.</summary>
    protected static MissionState? Terminal(IDomainEvent e, bool failAllowed = true) => e switch
    {
        MissionAborted => Aborted,
        MissionFailed when failAllowed => Failed,
        _ => null,
    };
}

internal sealed class DraftState : MissionState
{
    public override MissionStatus Status => MissionStatus.Draft;
    public override bool ServerMayAbort => true;
    public override void EnsureCanAssign() { }

    public override MissionState? Next(IDomainEvent e) => e switch
    {
        MissionAssigned => Assigned,
        _ => Terminal(e, failAllowed: false),
    };
}

internal sealed class AssignedState : MissionState
{
    public override MissionStatus Status => MissionStatus.Assigned;
    public override bool ServerMayAbort => true;

    public override MissionState? Next(IDomainEvent e) => e switch
    {
        MissionAccepted => Accepted,
        _ => Terminal(e),
    };
}

internal sealed class AcceptedState : MissionState
{
    public override MissionStatus Status => MissionStatus.Accepted;
    public override void EnsureCanStart() { }

    public override MissionState? Next(IDomainEvent e) => e switch
    {
        MissionStarted => Running,
        _ => Terminal(e),
    };
}

internal sealed class RunningState : MissionState
{
    public override MissionStatus Status => MissionStatus.Running;
    public override void EnsureCanPause() { }

    public override MissionState? Next(IDomainEvent e) => e switch
    {
        WaypointReached => Running,
        MissionPaused => Paused,
        MissionCompleted => Completed,
        _ => Terminal(e),
    };
}

internal sealed class PausedState : MissionState
{
    public override MissionStatus Status => MissionStatus.Paused;
    public override void EnsureCanResume() { }

    public override MissionState? Next(IDomainEvent e) => e switch
    {
        MissionResumed => Running,
        _ => Terminal(e),
    };
}

internal abstract class FinishedState : MissionState
{
    public override bool IsFinished => true;
    public override MissionState? Next(IDomainEvent e) => null;
}

internal sealed class CompletedState : FinishedState
{
    public override MissionStatus Status => MissionStatus.Completed;
}

internal sealed class AbortedState : FinishedState
{
    public override MissionStatus Status => MissionStatus.Aborted;
}

internal sealed class FailedState : FinishedState
{
    public override MissionStatus Status => MissionStatus.Failed;
}

/// <summary>Operatör isteği görevin şu anki durumunda yapılamaz (HTTP 409).</summary>
internal sealed class InvalidMissionTransitionException(MissionStatus from, string operation)
    : Exception($"'{operation}' işlemi {from} durumundaki görevde yapılamaz")
{
    public MissionStatus From { get; } = from;
    public string Operation { get; } = operation;
}
