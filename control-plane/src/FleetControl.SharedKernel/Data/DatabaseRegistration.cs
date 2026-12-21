using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FleetControl.SharedKernel.Data;

public static class DatabaseRegistration
{
    /// <summary>
    /// Tek bir <see cref="NpgsqlDataSource"/> (bağlantı havuzu) kaydeder. Her modül kendi şemasına
    /// kendi DbContext'iyle ya da ham Npgsql ile bu havuz üzerinden erişir.
    /// </summary>
    public static IServiceCollection AddFleetDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default tanımlı değil");
        services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
        return services;
    }
}
