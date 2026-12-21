using FleetControl.Modules.Fleet.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetControl.Modules.Fleet.Infrastructure;

/// <summary>Fleet modülünün DbContext'i: yalnız <c>fleet</c> şemasını görür.</summary>
internal sealed class FleetDbContext(DbContextOptions<FleetDbContext> options) : DbContext(options)
{
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<VehicleCommand> Commands => Set<VehicleCommand>();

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
        modelBuilder.Entity<VehicleCommand>(e =>
        {
            e.ToTable("commands");
            e.HasKey(c => c.CmdId);
            e.Ignore(c => c.IsOpen);
            e.Ignore(c => c.IsFinal);
            e.Property(c => c.CmdId).HasColumnName("cmd_id");
            e.Property(c => c.VehicleId).HasColumnName("vehicle_id");
            e.Property(c => c.Type).HasColumnName("type");
            e.Property(c => c.ArgsJson).HasColumnName("args").HasColumnType("jsonb");
            e.Property(c => c.IssuedBy).HasColumnName("issued_by");
            e.Property(c => c.IssuedAt).HasColumnName("issued_at");
            e.Property(c => c.ExpiresAt).HasColumnName("expires_at");
            e.Property(c => c.Status).HasColumnName("status").HasConversion(
                s => s.ToString().ToLowerInvariant(),
                s => Enum.Parse<CommandStatus>(s, true));
            e.Property(c => c.AckDetail).HasColumnName("ack_detail");
            e.Property(c => c.UpdatedAt).HasColumnName("updated_at");
        });
    }
}
