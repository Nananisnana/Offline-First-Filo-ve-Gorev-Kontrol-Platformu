using System.Reflection;
using DbUp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FleetControl.SharedKernel.Data;

/// <summary>
/// DbUp sarmalayıcısı. Bir modülün derlemesine gömülü <c>Migrations/*.sql</c> dosyalarını
/// ad sırasıyla, modülün kendi şemasında uygular. Uygulanan betikler şemadaki
/// <c>schema_versions</c> tablosuna yazılır; ikinci çalıştırmada aynı betik tekrar uygulanmaz.
/// </summary>
public static class SqlMigrator
{
    public static async Task MigrateAsync(
        string connectionString, string schema, Assembly assembly, ILogger logger, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        // Şema adı koddan gelir, kullanıcıdan değil; yine de yalnız güvenli karakterlere izin verilir.
        if (!schema.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_'))
            throw new ArgumentException($"Geçersiz şema adı: {schema}", nameof(schema));

        await using (var conn = new NpgsqlConnection(connectionString))
        {
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand($"CREATE SCHEMA IF NOT EXISTS {schema}", conn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var upgrader = DeployChanges.To
            .PostgresqlDatabase(connectionString, schema)
            .WithScriptsEmbeddedInAssembly(assembly, name => name.Contains(".Migrations.", StringComparison.Ordinal)
                                                             && name.EndsWith(".sql", StringComparison.Ordinal))
            .JournalToPostgresqlTable(schema, "schema_versions")
            .WithTransactionPerScript()
            .LogToNowhere()
            .Build();

        var result = await Task.Run(upgrader.PerformUpgrade, ct);
        if (!result.Successful)
            throw new InvalidOperationException($"'{schema}' şeması migration'ı başarısız: {result.ErrorScript?.Name}", result.Error);

        foreach (var script in result.Scripts)
            logger.LogInformation("Migration uygulandı: {Schema} {Script}", schema, script.Name);
    }
}

/// <summary>Modüllerin <c>InitializeAsync</c> içinde tek satırla migration çalıştırması için yardımcı.</summary>
public static class ModuleMigrations
{
    public static Task RunAsync(IServiceProvider services, string schema, Assembly moduleAssembly, CancellationToken ct)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var loggerFactory = services.GetRequiredService<ILoggerFactory>();
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default tanımlı değil");
        return SqlMigrator.MigrateAsync(connectionString, schema, moduleAssembly,
            loggerFactory.CreateLogger("FleetControl.Migrations"), ct);
    }
}
