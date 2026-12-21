using Microsoft.EntityFrameworkCore;

namespace FleetControl.Modules.Missions.Infrastructure;

/// <summary>Okuma modeli satırı. Yalnız <see cref="MissionProjector"/> yazar; EF yalnız okur.</summary>
internal sealed class MissionRow
{
    public Guid MissionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? VehicleId { get; set; }
    public string State { get; set; } = string.Empty;
    public string Waypoints { get; set; } = "[]";
    public int CurrentWaypoint { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int Version { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Missions modülünün DbContext'i: yalnız <c>missions</c> şemasının okuma modelini görür.</summary>
internal sealed class MissionsDbContext(DbContextOptions<MissionsDbContext> options) : DbContext(options)
{
    public DbSet<MissionRow> Missions => Set<MissionRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("missions");
        modelBuilder.Entity<MissionRow>(e =>
        {
            e.ToTable("missions");
            e.HasKey(m => m.MissionId);
            e.Property(m => m.MissionId).HasColumnName("mission_id");
            e.Property(m => m.Name).HasColumnName("name");
            e.Property(m => m.VehicleId).HasColumnName("vehicle_id");
            e.Property(m => m.State).HasColumnName("state");
            e.Property(m => m.Waypoints).HasColumnName("waypoints").HasColumnType("jsonb");
            e.Property(m => m.CurrentWaypoint).HasColumnName("current_waypoint");
            e.Property(m => m.CreatedBy).HasColumnName("created_by");
            e.Property(m => m.CreatedAt).HasColumnName("created_at");
            e.Property(m => m.StartedAt).HasColumnName("started_at");
            e.Property(m => m.FinishedAt).HasColumnName("finished_at");
            e.Property(m => m.Version).HasColumnName("version");
            e.Property(m => m.UpdatedAt).HasColumnName("updated_at");
        });
    }
}
