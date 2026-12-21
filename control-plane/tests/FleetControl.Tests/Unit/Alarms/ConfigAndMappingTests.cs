using System.Text;
using System.Text.Json;
using FleetControl.Modules.Alarms.Application;
using FleetControl.Modules.Alarms.Domain;
using FleetControl.Modules.Alarms.Infrastructure;
using FleetControl.SharedKernel.Messaging;

namespace FleetControl.Tests.Unit.Alarms;

public class ConfigAndMappingTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

    private static AlarmRule Rule(string id, bool enabled = true) => AlarmRule.Create(id,
        new RuleSpec("battery_pct", "<", 20, 10, 300, "warning", [new RuleAction("raise_alarm")], enabled), T0);

    [Fact]
    public void Config_mesaji_yalniz_etkin_kurallari_sirali_tasir()
    {
        var message = ConfigMessage.From(5, [Rule("b"), Rule("off", enabled: false), Rule("a")]);

        message.V.ShouldBe(1);
        message.ConfigVersion.ShouldBe(5);
        message.Rules.Select(r => r.Id).ShouldBe(["a", "b"]);
        message.SampleIntervalS.ShouldBeNull();

        var json = Encoding.UTF8.GetString(MqttJson.Serialize(message));
        json.ShouldContain("\"forSeconds\":10");
        json.ShouldContain("\"cooldownSeconds\":300");
        json.ShouldContain("\"configVersion\":5");
    }

    private static VehicleEvent Event(string type, string data) =>
        new(Guid.NewGuid(), 1, type, 1766916000000, JsonDocument.Parse(data).RootElement);

    [Fact]
    public void Alarm_olayi_alan_olgusuna_cevrilir_zaman_aractan_gelir()
    {
        var alarmId = Guid.NewGuid();
        var ok = AlarmEventsMqttHandler.TryMap("veh-01", Event("AlarmRaised", $$"""
            {"alarmId":"{{alarmId}}","ruleId":"low-battery","severity":"critical","metric":"battery_pct","op":"<",
             "value":18.4,"threshold":20,"actions":["surface"]}
            """), out var id, out var fact, out _);

        ok.ShouldBeTrue();
        id.ShouldBe(alarmId);
        var raised = fact.ShouldBeOfType<AlarmRaised>();
        raised.VehicleId.ShouldBe("veh-01");
        raised.Severity.ShouldBe("critical");
        raised.Value.ShouldBe(18.4);
        raised.Actions.ShouldBe(["surface"]);
        raised.OccurredAt.ShouldBe(DateTimeOffset.FromUnixTimeMilliseconds(1766916000000));
    }

    [Fact]
    public void Temizleme_olayi_nedeni_tasir_deger_bos_olabilir()
    {
        AlarmEventsMqttHandler.TryMap("veh-01", Event("AlarmCleared",
            $$"""{"alarmId":"{{Guid.NewGuid()}}","reason":"rule_removed","value":null}"""), out _, out var fact, out _)
            .ShouldBeTrue();
        var cleared = fact.ShouldBeOfType<AlarmCleared>();
        cleared.Reason.ShouldBe("rule_removed");
        cleared.Value.ShouldBeNull();
    }

    [Theory]
    [InlineData("AlarmRaised", """{"ruleId":"x"}""")]
    [InlineData("AlarmRaised", """{"alarmId":"bozuk"}""")]
    [InlineData("AlarmRaised", """{"alarmId":"6f1b5a8e-0000-4000-8000-000000000001","ruleId":"x"}""")]
    [InlineData("AlarmCleared", """[]""")]
    public void Eksik_ya_da_bozuk_alarm_olayi_reddedilir(string type, string data)
    {
        AlarmEventsMqttHandler.TryMap("veh-01", Event(type, data), out _, out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNullOrEmpty();
    }
}
