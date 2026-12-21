using FleetControl.Modules.Missions.Domain;
using FleetControl.SharedKernel.Domain;

namespace FleetControl.Tests.Unit.Missions;

/// <summary>State deseni: her durumda izinli ve izinsiz operatör istekleri, olay geçişleri (plan 6.3).</summary>
public class MissionStateTests
{
    // Her durumda izin verilen operatör istekleri. Tablo plandaki kuralların birebir kopyası.
    private static readonly (MissionStatus, string)[] AllowedOperations =
    [
        (MissionStatus.Draft, "assign"), (MissionStatus.Draft, "abort"),
        (MissionStatus.Assigned, "abort"),
        (MissionStatus.Accepted, "start"), (MissionStatus.Accepted, "abort"),
        (MissionStatus.Running, "pause"), (MissionStatus.Running, "abort"),
        (MissionStatus.Paused, "resume"), (MissionStatus.Paused, "abort"),
    ];

    private static readonly string[] Operations = ["assign", "start", "pause", "resume", "abort"];

    private static MissionState StateOf(MissionStatus s) => s switch
    {
        MissionStatus.Draft => MissionState.Draft,
        MissionStatus.Assigned => MissionState.Assigned,
        MissionStatus.Accepted => MissionState.Accepted,
        MissionStatus.Running => MissionState.Running,
        MissionStatus.Paused => MissionState.Paused,
        MissionStatus.Completed => MissionState.Completed,
        MissionStatus.Aborted => MissionState.Aborted,
        MissionStatus.Failed => MissionState.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    private static void Ensure(MissionState state, string operation)
    {
        switch (operation)
        {
            case "assign": state.EnsureCanAssign(); break;
            case "start": state.EnsureCanStart(); break;
            case "pause": state.EnsureCanPause(); break;
            case "resume": state.EnsureCanResume(); break;
            case "abort": state.EnsureCanAbort(); break;
            default: throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }

    [Fact]
    public void Her_durum_ve_islem_cifti_tabloya_uyar()
    {
        var allowed = AllowedOperations.ToHashSet();
        foreach (var status in Enum.GetValues<MissionStatus>())
        {
            foreach (var op in Operations)
            {
                var state = StateOf(status);
                if (allowed.Contains((status, op)))
                {
                    Should.NotThrow(() => Ensure(state, op), $"{status}/{op} izinli olmalı");
                }
                else
                {
                    var ex = Should.Throw<InvalidMissionTransitionException>(() => Ensure(state, op), $"{status}/{op}");
                    ex.From.ShouldBe(status);
                    ex.Operation.ShouldBe(op);
                }
            }
        }
    }

    [Theory]
    [InlineData("Draft", true)]
    [InlineData("Assigned", true)]
    [InlineData("Accepted", false)]
    [InlineData("Running", false)]
    [InlineData("Paused", false)]
    public void Iptal_arac_yurutmuyorsa_sunucuda_kaydedilir(string status, bool serverMayAbort) =>
        StateOf(Enum.Parse<MissionStatus>(status)).ServerMayAbort.ShouldBe(serverMayAbort);

    public static TheoryData<string, string, string?> Transitions => new()
    {
        { "Draft", nameof(MissionAssigned), "Assigned" },
        { "Draft", nameof(MissionAborted), "Aborted" },
        { "Draft", nameof(MissionFailed), null },
        { "Draft", nameof(MissionStarted), null },
        { "Assigned", nameof(MissionAccepted), "Accepted" },
        { "Assigned", nameof(MissionStarted), null },
        { "Assigned", nameof(MissionFailed), "Failed" },
        { "Accepted", nameof(MissionStarted), "Running" },
        { "Accepted", nameof(MissionAborted), "Aborted" },
        { "Running", nameof(WaypointReached), "Running" },
        { "Running", nameof(MissionPaused), "Paused" },
        { "Running", nameof(MissionCompleted), "Completed" },
        { "Running", nameof(MissionFailed), "Failed" },
        { "Running", nameof(MissionResumed), null },
        { "Paused", nameof(MissionResumed), "Running" },
        { "Paused", nameof(MissionCompleted), null },
        { "Paused", nameof(MissionAborted), "Aborted" },
        { "Completed", nameof(MissionAborted), null },
        { "Aborted", nameof(MissionStarted), null },
        { "Failed", nameof(MissionResumed), null },
    };

    [Theory]
    [MemberData(nameof(Transitions))]
    public void Olay_gecisleri(string from, string eventType, string? expected)
    {
        IDomainEvent e = eventType switch
        {
            nameof(MissionAssigned) => new MissionAssigned("veh-01"),
            nameof(MissionAccepted) => new MissionAccepted(),
            nameof(MissionStarted) => new MissionStarted(),
            nameof(WaypointReached) => new WaypointReached(0),
            nameof(MissionPaused) => new MissionPaused(),
            nameof(MissionResumed) => new MissionResumed(),
            nameof(MissionCompleted) => new MissionCompleted(),
            nameof(MissionAborted) => new MissionAborted("x"),
            nameof(MissionFailed) => new MissionFailed("x"),
            _ => throw new ArgumentOutOfRangeException(nameof(eventType)),
        };

        var next = StateOf(Enum.Parse<MissionStatus>(from)).Next(e);
        if (expected is null) next.ShouldBeNull();
        else next.ShouldNotBeNull().Status.ShouldBe(Enum.Parse<MissionStatus>(expected));
    }

    [Fact]
    public void Biten_durumlar_bitmis_olarak_isaretlidir()
    {
        Enum.GetValues<MissionStatus>().Where(s => StateOf(s).IsFinished)
            .ShouldBe([MissionStatus.Completed, MissionStatus.Aborted, MissionStatus.Failed], ignoreOrder: true);
    }
}
