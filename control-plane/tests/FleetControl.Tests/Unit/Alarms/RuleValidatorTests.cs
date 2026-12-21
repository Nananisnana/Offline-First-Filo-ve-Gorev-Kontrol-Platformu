using FleetControl.Modules.Alarms.Application;
using FleetControl.Modules.Alarms.Domain;

namespace FleetControl.Tests.Unit.Alarms;

public class RuleValidatorTests
{
    private static readonly RuleRequestValidator Create = new(requireId: true);
    private static readonly RuleRequestValidator Update = new(requireId: false);

    private static RuleRequest Valid() => new("low-battery", "battery_pct", "<", 20, 10, 300, "warning",
        [new RuleActionDto("raise_alarm"), new RuleActionDto("safe_action", "surface")]);

    private static IReadOnlyList<string> Errors(RuleRequest r, RuleRequestValidator? v = null) =>
        (v ?? Create).Validate(r).Errors.Select(e => e.PropertyName).ToList();

    [Fact]
    public void Gecerli_kural_kabul_edilir() => Errors(Valid()).ShouldBeEmpty();

    [Fact]
    public void Varsayilanlar_doldurulur()
    {
        var spec = new RuleRequest("x", "depth_m", ">", 4.5).ToSpec();

        spec.ForSeconds.ShouldBe(0);
        spec.CooldownSeconds.ShouldBe(RuleRequest.DefaultCooldownSeconds);
        spec.Severity.ShouldBe("warning");
        spec.Actions.ShouldBe([new RuleAction("raise_alarm")]);
        spec.Enabled.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Low-Battery")]
    [InlineData("-x")]
    [InlineData("a b")]
    [InlineData("")]
    public void Gecersiz_kimlik_reddedilir(string id) => Errors(Valid() with { Id = id }).ShouldContain("Id");

    [Fact]
    public void Guncellemede_kimlik_aranmaz() => Errors(Valid() with { Id = null }, Update).ShouldBeEmpty();

    [Fact]
    public void Bilinmeyen_metrik_islec_ve_onem_reddedilir()
    {
        Errors(Valid() with { Metric = "altitude" }).ShouldContain("Metric");
        Errors(Valid() with { Op = "!=" }).ShouldContain("Op");
        Errors(Valid() with { Severity = "fatal" }).ShouldContain("Severity");
        Errors(Valid() with { Metric = null, Op = null, Threshold = null }).ShouldBe(["Metric", "Op", "Threshold"]);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Esik_sonlu_olmali(double threshold) =>
        Errors(Valid() with { Threshold = threshold }).ShouldContain("Threshold");

    [Fact]
    public void Sureler_sinirli()
    {
        Errors(Valid() with { ForSeconds = -1 }).ShouldContain("ForSeconds");
        Errors(Valid() with { CooldownSeconds = RuleVocabulary.MaxSeconds + 1 }).ShouldContain("CooldownSeconds");
    }

    [Fact]
    public void Eylem_kurallari()
    {
        Errors(Valid() with { Actions = [] }).ShouldContain("Actions");
        Errors(Valid() with { Actions = [new("raise_alarm"), new("raise_alarm")] }).ShouldContain("Actions");
        Errors(Valid() with { Actions = [new("send_email")] }).ShouldContain("Actions[0].Type");
        Errors(Valid() with { Actions = [new("safe_action")] }).ShouldContain("Actions[0].Action");
        Errors(Valid() with { Actions = [new("safe_action", "explode")] }).ShouldContain("Actions[0].Action");
        Errors(Valid() with { Actions = [new("raise_alarm", "stop")] }).ShouldContain("Actions[0].Action");
    }
}
