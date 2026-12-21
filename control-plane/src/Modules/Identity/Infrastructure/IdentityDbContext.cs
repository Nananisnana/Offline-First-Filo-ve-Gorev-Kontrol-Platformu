using FleetControl.Modules.Identity.Application;
using FleetControl.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace FleetControl.Modules.Identity.Infrastructure;

/// <summary>Identity modülünün DbContext'i: yalnız <c>identity.users</c>.</summary>
internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    public DbSet<UserAccount> Users => Set<UserAccount>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("identity");
        modelBuilder.Entity<UserAccount>(e =>
        {
            e.ToTable("users");
            e.HasKey(u => u.UserId);
            e.Property(u => u.UserId).HasColumnName("user_id");
            e.Property(u => u.Email).HasColumnName("email");
            e.Property(u => u.PasswordHash).HasColumnName("password_hash");
            e.Property(u => u.Role).HasColumnName("role");
        });
    }
}

internal sealed class EfUserRepository(IdentityDbContext db) : IUserRepository
{
    public Task<UserAccount?> FindByEmailAsync(string email, CancellationToken ct) =>
        db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);

    public void Add(UserAccount user) => db.Users.Add(user);

    public Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
