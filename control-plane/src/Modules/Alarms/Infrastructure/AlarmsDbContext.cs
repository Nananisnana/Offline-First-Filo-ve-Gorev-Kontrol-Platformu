using System.Text.Json;
using FleetControl.Modules.Alarms.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace FleetControl.Modules.Alarms.Infrastructure;

internal sealed class ConfigStateRow
{
    public int Id { get; set; }
    public int ConfigVersion { get; set; }
}

/// <summary>Alarm okuma modeli satırı. Yalnız <see cref="AlarmProjector"/> yazar; EF yalnız okur.</summary>
internal sealed class AlarmRow
{
    public Guid AlarmId { get; set; }
    public string VehicleId { get; set; } = string.Empty;
    public string RuleId { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Metric { get; set; } = string.Empty;
    public string Op { get; set; } = string.Empty;
    public double Value { get; set; }
    public double Threshold { get; set; }
    public string[] Actions { get; set; } = [];
    public string State { get; set; } = string.Empty;
    public DateTimeOffset RaisedAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public string? AcknowledgedBy { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public DateTimeOffset? ClearedAt { get; set; }
    public string? ClearReason { get; set; }
    public int Version { get; set; }
}

/// <summary>Alarms modülünün DbContext'i: yalnız <c>alarms</c> şemasını görür.</summary>
internal sealed class AlarmsDbContext(DbContextOptions<AlarmsDbContext> options) : DbContext(options)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public DbSet<AlarmRule> Rules => Set<AlarmRule>();
    public DbSet<ConfigStateRow> ConfigState => Set<ConfigStateRow>();
    public DbSet<AlarmRow> Alarms => Set<AlarmRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("alarms");
        modelBuilder.Entity<AlarmRule>(e =>
        {
            e.ToTable("rules");
            e.HasKey(r => r.RuleId);
            e.Property(r => r.RuleId).HasColumnName("rule_id");
            e.Property(r => r.Metric).HasColumnName("metric");
            e.Property(r => r.Op).HasColumnName("op");
            e.Property(r => r.Threshold).HasColumnName("threshold");
            e.Property(r => r.ForSeconds).HasColumnName("for_seconds");
            e.Property(r => r.CooldownSeconds).HasColumnName("cooldown_seconds");
            e.Property(r => r.Severity).HasColumnName("severity");
            e.Property(r => r.Enabled).HasColumnName("enabled");
            e.Property(r => r.UpdatedAt).HasColumnName("updated_at");
            e.Property(r => r.Actions).HasColumnName("actions").HasColumnType("jsonb")
                .HasConversion(
                    v => JsonSerializer.Serialize(v, Json),
                    v => JsonSerializer.Deserialize<List<RuleAction>>(v, Json) ?? new List<RuleAction>(),
                    new ValueComparer<IReadOnlyList<RuleAction>>(
                        (a, b) => a!.SequenceEqual(b!),
                        v => v.Aggregate(0, (h, x) => HashCode.Combine(h, x)),
                        v => v.ToList()));
        });
        modelBuilder.Entity<ConfigStateRow>(e =>
        {
            e.ToTable("config_state");
            e.HasKey(c => c.Id);
            e.Property(c => c.Id).HasColumnName("id");
            e.Property(c => c.ConfigVersion).HasColumnName("config_version");
        });
        modelBuilder.Entity<AlarmRow>(e =>
        {
            e.ToTable("alarms");
            e.HasKey(a => a.AlarmId);
            e.Property(a => a.AlarmId).HasColumnName("alarm_id");
            e.Property(a => a.VehicleId).HasColumnName("vehicle_id");
            e.Property(a => a.RuleId).HasColumnName("rule_id");
            e.Property(a => a.Severity).HasColumnName("severity");
            e.Property(a => a.Metric).HasColumnName("metric");
            e.Property(a => a.Op).HasColumnName("op");
            e.Property(a => a.Value).HasColumnName("value");
            e.Property(a => a.Threshold).HasColumnName("threshold");
            e.Property(a => a.Actions).HasColumnName("actions");
            e.Property(a => a.State).HasColumnName("state");
            e.Property(a => a.RaisedAt).HasColumnName("raised_at");
            e.Property(a => a.ReceivedAt).HasColumnName("received_at");
            e.Property(a => a.AcknowledgedBy).HasColumnName("acknowledged_by");
            e.Property(a => a.AcknowledgedAt).HasColumnName("acknowledged_at");
            e.Property(a => a.ClearedAt).HasColumnName("cleared_at");
            e.Property(a => a.ClearReason).HasColumnName("clear_reason");
            e.Property(a => a.Version).HasColumnName("version");
        });
    }
}
