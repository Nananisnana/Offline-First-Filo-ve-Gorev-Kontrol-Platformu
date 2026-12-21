using System.Text;
using System.Text.Json;
using FleetControl.Modules.Alarms.Application;
using FleetControl.Modules.Alarms.Domain;
using FleetControl.Modules.Fleet.Application;
using FleetControl.Modules.Fleet.Domain;
using FleetControl.Modules.Telemetry.Application;
using FleetControl.SharedKernel.Messaging;
using NJsonSchema;

namespace FleetControl.Tests.Contract;

/// <summary>
/// Sözleşme testi (plan 10, DRY): MQTT mesaj şemalarının tek kaynağı ajandaki pydantic modelleridir;
/// <c>python -m fleet_agent.schemas.export</c> onları <c>docs/schemas/*.schema.json</c> olarak yazar.
/// Burada .NET'in serileştirdiği mesajlar bu şemalarla doğrulanır. Sunucunun okuduğu mesajlar için de
/// .NET kaydının serileştirilmiş hali doğrulanır: bir alan adı iki dilde ayrışırsa zorunlu alan eksik çıkar.
/// </summary>
public class MessageSchemaTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Server_command_message_matches_cmd_schema()
    {
        var command = VehicleCommand.Issue(Guid.NewGuid(), "auv-01", "mission.assign",
            """{"missionId":"6f1c","name":"tur","waypoints":[{"x":1,"y":2,"depth":1,"speed":0.5}]}""",
            "operator@example.com", T0, TimeSpan.FromSeconds(60));

        await AssertValidAsync("cmd", MqttJson.Serialize(CommandMessage.From(command)));
    }

    [Fact]
    public async Task Command_with_empty_args_matches_cmd_schema()
    {
        var command = VehicleCommand.Issue(Guid.NewGuid(), "auv-01", "agent.ping", "{}", "anonymous", T0,
            TimeSpan.FromSeconds(5));

        await AssertValidAsync("cmd", MqttJson.Serialize(CommandMessage.From(command)));
    }

    [Fact]
    public async Task Server_view_of_cmd_ack_matches_agent_schema()
    {
        var ack = new CommandAckMessage(1, Guid.NewGuid(), "auv-01", "executed", T0.ToUnixTimeMilliseconds(), null);
        await AssertValidAsync("cmd-ack", MqttJson.Serialize(ack));
    }

    [Fact]
    public async Task Server_view_of_state_matches_agent_schema()
    {
        var state = new StateMessage(1, "auv-01", true, null, "0.3.0", "sim", ["telemetry", "mission"], 42, 0, 0);
        await AssertValidAsync("state", MqttJson.Serialize(state));
    }

    [Fact]
    public async Task Server_view_of_telemetry_matches_agent_schema()
    {
        var message = new TelemetryMessage(1, "auv-01", T0.ToUnixTimeMilliseconds(),
            [new SampleDto(1, T0.ToUnixTimeMilliseconds(), new MetricsDto(99.5, 1.2, 90, 0.4, 10, 5, 18.5))]);
        await AssertValidAsync("telemetry", MqttJson.Serialize(message));
    }

    [Fact]
    public async Task Server_view_of_events_matches_agent_schema()
    {
        using var data = JsonDocument.Parse("""{"missionId":"6f1c","index":0}""");
        var message = new VehicleEventsMessage(1, "auv-01",
            [new VehicleEvent(Guid.NewGuid(), 7, "WaypointReached", T0.ToUnixTimeMilliseconds(), data.RootElement.Clone())]);
        await AssertValidAsync("events", MqttJson.Serialize(message));
    }

    [Fact]
    public async Task Server_config_message_matches_config_schema()
    {
        var rules = new[]
        {
            AlarmRule.Create("low-battery", new RuleSpec("battery_pct", "<", 20, 10, 300, "warning",
                [new RuleAction("raise_alarm"), new RuleAction("safe_action", "surface")], true), T0),
            AlarmRule.Create("too-deep", new RuleSpec("depth_m", ">=", 4.5, 0, 60, "critical",
                [new RuleAction("safe_action", "stop")], true), T0),
        };
        await AssertValidAsync("config", MqttJson.Serialize(ConfigMessage.From(7, rules)));
    }

    [Fact]
    public async Task Config_schema_rejects_a_rule_with_an_unknown_metric()
    {
        var rule = AlarmRule.Create("x", new RuleSpec("altitude", "<", 1, 0, 0, "info", [new RuleAction("raise_alarm")], true), T0);
        var errors = await ValidateAsync("config", Encoding.UTF8.GetString(MqttJson.Serialize(ConfigMessage.From(1, [rule]))));
        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Validator_rejects_a_message_with_a_missing_required_field()
    {
        // Testin kendisinin denetimi: şema gerçekten uygulanıyor mu
        var errors = await ValidateAsync("cmd", """{"v":1,"cmdId":"x","type":"agent.ping","issuedAt":1,"issuedBy":"a"}""");
        errors.ShouldContain(e => e.Contains("expiresAt"));
    }

    [Fact]
    public async Task Validator_rejects_an_unknown_ack_status()
    {
        var errors = await ValidateAsync("cmd-ack", """{"v":1,"cmdId":"x","vehicleId":"auv-01","status":"done","at":1}""");
        errors.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Validator_rejects_an_unsupported_schema_version()
    {
        var errors = await ValidateAsync("state", """{"v":2,"vehicleId":"auv-01","online":false}""");
        errors.ShouldNotBeEmpty();
    }

    private static async Task AssertValidAsync(string topic, byte[] payload)
    {
        var errors = await ValidateAsync(topic, Encoding.UTF8.GetString(payload));
        errors.ShouldBeEmpty($"{topic} mesajı şemaya uymuyor: {Encoding.UTF8.GetString(payload)}");
    }

    private static async Task<IReadOnlyList<string>> ValidateAsync(string topic, string json)
    {
        var schema = await JsonSchema.FromFileAsync(SchemaPath(topic));
        return schema.Validate(json).Select(e => $"{e.Path}: {e.Kind}").ToList();
    }

    /// <summary>Depo kökündeki <c>docs/schemas</c> klasörünü test çıktısının üst klasörlerinde arar.</summary>
    private static string SchemaPath(string topic)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "schemas", $"{topic}.schema.json");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException($"docs/schemas/{topic}.schema.json bulunamadı (python -m fleet_agent.schemas.export)");
    }
}
