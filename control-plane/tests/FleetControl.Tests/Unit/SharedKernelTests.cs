using FleetControl.SharedKernel.Hosting;
using FleetControl.SharedKernel.Messaging;
using Microsoft.Extensions.Configuration;

namespace FleetControl.Tests.Unit;

public class MqttTopicsTests
{
    [Theory]
    [InlineData("fleet/veh-01/telemetry", "veh-01", "telemetry")]
    [InlineData("fleet/rep-01/cmd-ack", "rep-01", "cmd-ack")]
    public void Gecerli_konu_ayrisir(string topic, string vehicle, string suffix)
    {
        MqttTopics.TryParse(topic, out var v, out var s).ShouldBeTrue();
        v.ShouldBe(vehicle);
        s.ShouldBe(suffix);
    }

    [Theory]
    [InlineData("fleet/veh-01")]
    [InlineData("other/veh-01/telemetry")]
    [InlineData("fleet//telemetry")]
    [InlineData("fleet/veh-01/telemetry/extra")]
    public void Gecersiz_konu_reddedilir(string topic) =>
        MqttTopics.TryParse(topic, out _, out _).ShouldBeFalse();

    [Fact]
    public void Konu_uretilir() => MqttTopics.For("veh-02", MqttTopics.Config).ShouldBe("fleet/veh-02/config");
}

public class InstanceOptionsTests
{
    private static IConfiguration Config(params (string k, string v)[] pairs) =>
        new ConfigurationBuilder().AddInMemoryCollection(pairs.ToDictionary(p => p.k, p => (string?)p.v)).Build();

    [Fact]
    public void Varsayilan_saha_modudur()
    {
        var o = InstanceOptions.From(Config());
        o.Mode.ShouldBe(InstanceMode.Field);
        o.InstanceId.ShouldBe("field-01");
    }

    [Fact]
    public void Bulut_modu_buyuk_kucuk_harf_duyarsiz_okunur()
    {
        var o = InstanceOptions.From(Config(("MODE", "CLOUD"), ("INSTANCE_ID", "c-9")));
        o.IsCloud.ShouldBeTrue();
        o.InstanceId.ShouldBe("c-9");
    }

    [Fact]
    public void Gecersiz_mod_acilista_hata_verir() =>
        Should.Throw<InvalidOperationException>(() => InstanceOptions.From(Config(("MODE", "edge"))));
}
