using Testcontainers.PostgreSql;

namespace FleetControl.Tests.Integration;

/// <summary>
/// Entegrasyon testleri için PostgreSQL. <c>TEST_PG_CONN</c> verilirse dış veritabanı kullanılır,
/// verilmezse Testcontainers ile geçici bir <c>postgres:17</c> konteyneri açılır (Docker gerekir).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;

    public string ConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        var external = Environment.GetEnvironmentVariable("TEST_PG_CONN");
        if (!string.IsNullOrWhiteSpace(external))
        {
            ConnectionString = external;
            return;
        }

        _container = new PostgreSqlBuilder("postgres:17").Build();
        await _container.StartAsync();
        ConnectionString = _container.GetConnectionString();
    }

    public async Task DisposeAsync()
    {
        if (_container is not null) await _container.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
