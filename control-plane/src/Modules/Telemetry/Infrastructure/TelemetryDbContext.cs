using Microsoft.EntityFrameworkCore;

namespace FleetControl.Modules.Telemetry.Infrastructure;

/// <summary>Telemetry modülünün okuma tarafı. Yalnız <c>telemetry</c> şemasını görür.</summary>
internal sealed class TelemetryDbContext(DbContextOptions<TelemetryDbContext> options) : DbContext(options)
{
    public DbSet<SampleEntity> Samples => Set<SampleEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("telemetry");
        modelBuilder.Entity<SampleEntity>(e =>
        {
            e.ToTable("samples");
            e.HasKey(x => new { x.VehicleId, x.Seq });
            e.Property(x => x.VehicleId).HasColumnName("vehicle_id");
            e.Property(x => x.Seq).HasColumnName("seq");
            e.Property(x => x.Time).HasColumnName("time");
            e.Property(x => x.IngestSeq).HasColumnName("ingest_seq").ValueGeneratedOnAdd();
            e.Property(x => x.BatteryPct).HasColumnName("battery_pct");
            e.Property(x => x.DepthM).HasColumnName("depth_m");
            e.Property(x => x.HeadingDeg).HasColumnName("heading_deg");
            e.Property(x => x.SpeedMps).HasColumnName("speed_mps");
            e.Property(x => x.PosX).HasColumnName("pos_x");
            e.Property(x => x.PosY).HasColumnName("pos_y");
            e.Property(x => x.TempC).HasColumnName("temp_c");
        });
    }
}

internal sealed class SampleEntity
{
    public string VehicleId { get; set; } = string.Empty;
    public long Seq { get; set; }
    public DateTimeOffset Time { get; set; }
    public long IngestSeq { get; set; }
    public float? BatteryPct { get; set; }
    public float? DepthM { get; set; }
    public float? HeadingDeg { get; set; }
    public float? SpeedMps { get; set; }
    public float? PosX { get; set; }
    public float? PosY { get; set; }
    public float? TempC { get; set; }
}
