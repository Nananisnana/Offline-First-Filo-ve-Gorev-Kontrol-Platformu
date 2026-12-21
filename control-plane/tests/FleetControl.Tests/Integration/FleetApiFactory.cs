using System.Net.Http.Headers;
using FleetControl.Contracts.Identity;
using FleetControl.Modules.Identity.Application;
using FleetControl.Modules.Identity.Domain;
using FleetControl.SharedKernel.Messaging;
using FleetControl.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Tests.Integration;

/// <summary>
/// Kontrol düzlemini bellek içi test sunucusunda, gerçek PostgreSQL ile ayağa kaldırır.
/// MQTT kapalıdır; gelen MQTT mesajları modüllerin işleyicilerine doğrudan verilir, giden yayınlar
/// <see cref="Mqtt"/>'de toplanır.
/// <see cref="WebApplicationFactory{TEntryPoint}.CreateClient()"/> varsayılan olarak operatör jetonu taşır (değişiklik
/// uçlarını sınayan eski testler için); rol testleri <see cref="CreateClientAs"/> ve <see cref="CreateAnonymousClient"/> kullanır.
/// </summary>
/// <param name="settings">Ek yapılandırma (ör. senkron testinde <c>Sync:CloudUrl</c>).</param>
/// <param name="testServices">Ek servis değişiklikleri (ör. senkron istemcisini bulut test sunucusuna bağlamak).</param>
public sealed class FleetApiFactory(
    string connectionString, string mode = "field", IReadOnlyDictionary<string, string>? settings = null,
    Action<IServiceCollection>? testServices = null) : WebApplicationFactory<Program>
{
    public const string JwtSecret = "test-secret-that-is-at-least-32-characters";
    public const string AdminPassword = "admin-test-pw";
    public const string OperatorPassword = "operator-test-pw";
    public const string ViewerPassword = "viewer-test-pw";
    public const string SyncKey = "sync-test-key";

    internal RecordingMqttPublisher Mqtt { get; } = new();

    private string? _clientRole = Roles.Operator;

    /// <summary>Verilen rolde, giriş yapmış gibi jeton taşıyan istemci (jeton doğrudan üretilir).</summary>
    public HttpClient CreateClientAs(string role, string? email = null)
    {
        var client = CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenFor(role, email));
        return client;
    }

    public HttpClient CreateAnonymousClient()
    {
        _clientRole = null;
        try
        {
            return CreateClient();
        }
        finally
        {
            _clientRole = Roles.Operator;
        }
    }

    public string TokenFor(string role, string? email = null) =>
        Services.GetRequiredService<ITokenIssuer>()
            .Issue(UserAccount.Create(Guid.NewGuid(), email ?? $"{role}@fleet.local", role)).Token;

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        if (_clientRole is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenFor(_clientRole));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("MODE", mode);
        builder.UseSetting("INSTANCE_ID", $"{mode}-test");
        builder.UseSetting("Mqtt:Enabled", "false");
        builder.UseSetting("Jwt:Secret", JwtSecret);
        builder.UseSetting("Seed:AdminPassword", AdminPassword);
        builder.UseSetting("Seed:OperatorPassword", OperatorPassword);
        builder.UseSetting("Seed:ViewerPassword", ViewerPassword);
        builder.UseSetting("Sync:ApiKeys", SyncKey);
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            builder.UseSetting(key, value);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IMqttPublisher>(Mqtt);
            testServices?.Invoke(services);
        });
    }

    /// <summary>Broker'dan gelmiş gibi bir MQTT mesajını ilgili modül işleyicilerine verir.</summary>
    public async Task DeliverMqttAsync(string vehicleId, string suffix, string json)
    {
        var payload = System.Text.Encoding.UTF8.GetBytes(json);
        foreach (var handler in Services.GetServices<IMqttInboundHandler>().Where(h => h.TopicSuffix == suffix))
            await handler.HandleAsync(vehicleId, payload, CancellationToken.None);
    }
}
