using FleetControl.Modules.Alarms.Application;
using FleetControl.Modules.Alarms.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FleetControl.Modules.Alarms.Infrastructure;

internal sealed class EfRuleRepository(AlarmsDbContext db) : IRuleRepository
{
    public async Task<IReadOnlyList<AlarmRule>> ListAsync(CancellationToken ct) =>
        await db.Rules.OrderBy(r => r.RuleId).ToListAsync(ct);

    public Task<AlarmRule?> FindAsync(string ruleId, CancellationToken ct) =>
        db.Rules.FirstOrDefaultAsync(r => r.RuleId == ruleId, ct);

    public Task<int> GetConfigVersionAsync(CancellationToken ct) =>
        db.ConfigState.AsNoTracking().Select(c => c.ConfigVersion).SingleAsync(ct);

    public void Add(AlarmRule rule) => db.Rules.Add(rule);

    public void Remove(AlarmRule rule) => db.Rules.Remove(rule);

    /// <summary>
    /// Kural değişikliği ve sürüm artışı tek işlemde. <c>UPDATE ... SET v = v + 1</c> satırı kilitler: eşzamanlı
    /// iki değişiklik aynı sürümü alamaz.
    /// </summary>
    public async Task<int> SaveAndBumpVersionAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            var id = db.ChangeTracker.Entries<AlarmRule>().FirstOrDefault(e => e.State == EntityState.Added)?.Entity.RuleId;
            throw new RuleAlreadyExistsException(id ?? "?");
        }

        await db.Database.ExecuteSqlRawAsync("UPDATE alarms.config_state SET config_version = config_version + 1 WHERE id = 1", ct);
        var version = await GetConfigVersionAsync(ct);
        await tx.CommitAsync(ct);
        return version;
    }
}
