using FleetControl.Modules.Alarms.Domain;
using FleetControl.SharedKernel.Domain;

namespace FleetControl.Tests.Unit.Alarms;

public class AlarmTests
{
    private static readonly Guid Id = Guid.Parse("a1a1a1a1-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset T0 = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

    private static AlarmRaised Raised(DateTimeOffset at) =>
        new("veh-01", "low-battery", "warning", "battery_pct", "<", 18.4, 20, ["surface"]) { OccurredAt = at };

    private static Alarm From(params IDomainEvent[] history) => Alarm.Rehydrate(Id, history);

    [Fact]
    public void Olusma_zamani_aractaki_andir()
    {
        var alarm = From(Raised(T0));

        alarm.Exists.ShouldBeTrue();
        alarm.Status.ShouldBe(AlarmStatus.Raised);
        alarm.RaisedAt.ShouldBe(T0);
        alarm.Actions.ShouldBe(["surface"]);
    }

    [Fact]
    public void Onay_yalniz_raised_durumunda_gecerlidir()
    {
        var alarm = From(Raised(T0));
        alarm.Acknowledge("operator@fleet.local", T0.AddMinutes(1));

        alarm.Status.ShouldBe(AlarmStatus.Acknowledged);
        alarm.AcknowledgedBy.ShouldBe("operator@fleet.local");
        alarm.UncommittedEvents.Single().ShouldBeOfType<AlarmAcknowledged>();
        alarm.PersistedVersion.ShouldBe(1);

        var again = Should.Throw<InvalidAlarmTransitionException>(() => alarm.Acknowledge("x", T0));
        again.From.ShouldBe(AlarmStatus.Acknowledged);
    }

    [Fact]
    public void Temizlenmis_alarm_onaylanamaz()
    {
        var alarm = From(Raised(T0), new AlarmCleared("condition_cleared", 25) { OccurredAt = T0.AddSeconds(30) });

        alarm.Status.ShouldBe(AlarmStatus.Cleared);
        alarm.ClearedAt.ShouldBe(T0.AddSeconds(30));
        Should.Throw<InvalidAlarmTransitionException>(() => alarm.Acknowledge("operator@fleet.local", T0));
    }

    [Fact]
    public void Onaylanmis_alarm_temizlenince_onay_bilgisi_kalir()
    {
        var alarm = From(Raised(T0), new AlarmAcknowledged("op") { OccurredAt = T0.AddSeconds(5) },
            new AlarmCleared("rule_removed", null) { OccurredAt = T0.AddSeconds(9) });

        alarm.Status.ShouldBe(AlarmStatus.Cleared);
        alarm.AcknowledgedBy.ShouldBe("op");
        alarm.ClearReason.ShouldBe("rule_removed");
        alarm.Version.ShouldBe(3);
    }

    [Fact]
    public void Gecersiz_olgular_durumu_degistirmez_ama_surume_sayilir()
    {
        // Oluşmadan gelen temizleme ve ikinci oluşma olgusu kayıtta durur, durumu bozmaz (deterministik).
        var alarm = From(new AlarmCleared("condition_cleared", 1) { OccurredAt = T0 }, Raised(T0.AddSeconds(1)),
            Raised(T0.AddSeconds(2)));

        alarm.Status.ShouldBe(AlarmStatus.Raised);
        alarm.RaisedAt.ShouldBe(T0.AddSeconds(1));
        alarm.Version.ShouldBe(3);
    }

    [Fact]
    public void Olmayan_alarm_onaylanamaz()
    {
        Should.Throw<AlarmNotFoundException>(() => From().Acknowledge("op", T0));
    }
}
