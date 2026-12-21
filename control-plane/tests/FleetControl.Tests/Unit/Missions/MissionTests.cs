using FleetControl.Modules.Missions.Domain;
using FleetControl.SharedKernel.Domain;

namespace FleetControl.Tests.Unit.Missions;

public class MissionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    private static readonly Waypoint[] Square =
    [
        new(10, 5, 1, 1), new(40, 5, 1.5, 1), new(40, 20, 1, 1), new(10, 20, 0.5, 1),
    ];

    private static T At<T>(T e, int seconds) where T : DomainEvent => e with { OccurredAt = T0.AddSeconds(seconds) };

    private static Mission Created() => Mission.Create(Guid.NewGuid(), "Kare tarama", Square, T0);

    private static Mission Running()
    {
        var m = Created();
        m.Assign("veh-01", T0.AddSeconds(1));
        m.ApplyFact(At(new MissionAccepted(), 2)).ShouldBeTrue();
        m.ApplyFact(At(new MissionStarted(), 3)).ShouldBeTrue();
        return m;
    }

    [Fact]
    public void Olusturma_draft_durumunda_baslar_ve_tek_olay_uretir()
    {
        var m = Created();

        m.Status.ShouldBe(MissionStatus.Draft);
        m.Exists.ShouldBeTrue();
        m.Version.ShouldBe(1);
        m.PersistedVersion.ShouldBe(0);
        m.UncommittedEvents.ShouldHaveSingleItem().ShouldBeOfType<MissionCreated>().Waypoints.Count.ShouldBe(4);
        m.CurrentWaypoint.ShouldBe(-1);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("ad", 0)]
    [InlineData("ad", 51)]
    public void Gecersiz_ad_ya_da_waypoint_sayisi_reddedilir(string name, int count) =>
        Should.Throw<MissionValidationException>(() =>
            Mission.Create(Guid.NewGuid(), name, Enumerable.Repeat(new Waypoint(1, 1, 1, 1), count).ToList(), T0));

    [Theory]
    [InlineData(-1, 5, 1, 1)]
    [InlineData(51, 5, 1, 1)]
    [InlineData(5, 26, 1, 1)]
    [InlineData(5, 5, 6, 1)]
    [InlineData(5, 5, 1, 0)]
    [InlineData(5, 5, 1, 3)]
    public void Havuz_disi_waypoint_reddedilir(double x, double y, double depth, double speed) =>
        Should.Throw<MissionValidationException>(() =>
            Mission.Create(Guid.NewGuid(), "ad", [new Waypoint(x, y, depth, speed)], T0)).Message.ShouldStartWith("Waypoint 0");

    [Fact]
    public void Tam_yasam_dongusu_ve_zaman_damgalari()
    {
        var m = Running();
        for (var i = 0; i < Square.Length; i++)
            m.ApplyFact(At(new WaypointReached(i), 10 + i)).ShouldBeTrue();
        m.ApplyFact(At(new MissionCompleted(), 20)).ShouldBeTrue();

        m.Status.ShouldBe(MissionStatus.Completed);
        m.VehicleId.ShouldBe("veh-01");
        m.CurrentWaypoint.ShouldBe(3);
        m.StartedAt.ShouldBe(T0.AddSeconds(3));
        m.FinishedAt.ShouldBe(T0.AddSeconds(20));
        m.IgnoredFacts.ShouldBe(0);
    }

    [Fact]
    public void Gecersiz_gecisli_olgu_kayda_girer_ama_durumu_degistirmez()
    {
        var m = Created();
        m.Assign("veh-01", T0);
        var version = m.Version;

        m.ApplyFact(At(new MissionStarted(), 5)).ShouldBeFalse(); // Accepted olmadan başlamış

        m.Status.ShouldBe(MissionStatus.Assigned);
        m.Version.ShouldBe(version + 1);
        m.UncommittedEvents[^1].ShouldBeOfType<MissionStarted>();
        m.IgnoredFacts.ShouldBe(1);
        m.StartedAt.ShouldBeNull();
    }

    [Fact]
    public void Aralik_disi_waypoint_olgusu_yok_sayilir()
    {
        var m = Running();
        m.ApplyFact(new WaypointReached(4)).ShouldBeFalse();
        m.ApplyFact(new WaypointReached(-1)).ShouldBeFalse();
        m.CurrentWaypoint.ShouldBe(-1);
        m.Status.ShouldBe(MissionStatus.Running);
    }

    [Fact]
    public void Ayni_olaylardan_yeniden_kurma_deterministiktir()
    {
        var original = Running();
        original.ApplyFact(At(new WaypointReached(0), 10));
        original.ApplyFact(At(new MissionResumed(), 11)); // geçersiz: Running'de resume
        original.ApplyFact(At(new MissionPaused(), 12));
        var history = original.UncommittedEvents.ToList();

        var a = Mission.Rehydrate(original.Id, history);
        var b = Mission.Rehydrate(original.Id, history);

        foreach (var m in new[] { a, b })
        {
            m.Status.ShouldBe(original.Status);
            m.Version.ShouldBe(original.Version);
            m.CurrentWaypoint.ShouldBe(original.CurrentWaypoint);
            m.IgnoredFacts.ShouldBe(1);
            m.StartedAt.ShouldBe(original.StartedAt);
            m.UncommittedEvents.ShouldBeEmpty();
        }
    }

    [Fact]
    public void Yeniden_kurmada_her_olayin_uygulanip_uygulanmadigi_bildirilir()
    {
        var m = Running();
        m.ApplyFact(new MissionResumed());
        var applied = new List<bool>();

        Mission.Rehydrate(m.Id, m.UncommittedEvents, (_, ok) => applied.Add(ok));

        applied.ShouldBe([true, true, true, true, false]);
    }

    [Fact]
    public void Olusturma_olayi_olmayan_akis_var_sayilmaz()
    {
        var m = Mission.Rehydrate(Guid.NewGuid(), [new MissionStarted()]);
        m.Exists.ShouldBeFalse();
        m.Version.ShouldBe(1);
    }

    [Fact]
    public void Draft_iken_iptal_sunucuda_kaydedilir_running_iken_araca_birakilir()
    {
        var draft = Created();
        draft.RequestAbort("vazgeçildi", T0).ShouldBe(AbortOutcome.AbortedOnServer);
        draft.Status.ShouldBe(MissionStatus.Aborted);
        draft.UncommittedEvents[^1].ShouldBeOfType<MissionAborted>().Reason.ShouldBe("vazgeçildi");

        var running = Running();
        var version = running.Version;
        running.RequestAbort("dur", T0).ShouldBe(AbortOutcome.VehicleMustAbort);
        running.Status.ShouldBe(MissionStatus.Running);
        running.Version.ShouldBe(version);
    }

    [Fact]
    public void Izinsiz_istek_olay_uretmez()
    {
        var m = Created();
        Should.Throw<InvalidMissionTransitionException>(m.RequestStart);
        m.Assign("veh-01", T0);
        Should.Throw<InvalidMissionTransitionException>(() => m.Assign("veh-02", T0));
        m.UncommittedEvents.Count.ShouldBe(2);
        m.VehicleId.ShouldBe("veh-01");
    }
}
