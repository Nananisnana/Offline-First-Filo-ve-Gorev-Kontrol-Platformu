using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace FleetControl.Host.Health;

/// <summary><c>/health/ready</c>: veritabanına <c>SELECT 1</c> gidebiliyor mu?</summary>
internal sealed class PostgresHealthCheck(IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await using var conn = new NpgsqlConnection(configuration.GetConnectionString("Default"));
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("SELECT 1", conn);
            await cmd.ExecuteScalarAsync(ct);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL erişilemiyor", ex);
        }
    }
}
