using FleetControl.Modules.Fleet.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetControl.Modules.Fleet.Infrastructure;

/// <summary>Fleet modülünün DbContext'i: yalnız <c>fleet</c> şemasını görür.</summary>
internal sealed class FleetDbContext(DbContextOptions<FleetDbContext> options) : DbContext(options)
{
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("fleet");
        modelBuilder.Entity<Vehicle>(e =>
        {
            e.ToTable("vehicles");
            e.HasKey(v => v.VehicleId);
            e.Ignore(v => v.IsOnline);
            e.Property(v => v.VehicleId).HasColumnName("vehicle_id");
            e.Property(v => v.Name).HasColumnName("name");
            e.Property(v => v.Adapter).HasColumnName("adapter");
            e.Property(v => v.Capabilities).HasColumnName("capabilities");
            e.Property(v => v.Status).HasColumnName("status").HasConversion(
                s => s == VehicleStatus.Online ? "online" : "offline",
                s => s == "online" ? VehicleStatus.Online : VehicleStatus.Offline);
            e.Property(v => v.LastSeenAt).HasColumnName("last_seen_at");
            e.Property(v => v.LastSeq).HasColumnName("last_seq");
            e.Property(v => v.PendingOutbox).HasColumnName("pending_outbox");
            e.Property(v => v.ConfigVersionApplied).HasColumnName("config_version_applied");
            e.Property(v => v.AgentVersion).HasColumnName("agent_version");
            e.Property(v => v.UpdatedAt).HasColumnName("updated_at");
        });
    }
}
