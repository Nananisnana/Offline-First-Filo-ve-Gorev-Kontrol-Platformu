using FleetControl.SharedKernel.Messaging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace FleetControl.Tests.Integration;

/// <summary>
/// Kontrol düzlemini bellek içi test sunucusunda, gerçek PostgreSQL ile ayağa kaldırır.
/// MQTT kapalıdır; MQTT mesajları modüllerin işleyicilerine doğrudan verilir.
/// </summary>
public sealed class FleetApiFactory(string connectionString, string mode = "field") : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("MODE", mode);
        builder.UseSetting("INSTANCE_ID", $"{mode}-test");
        builder.UseSetting("Mqtt:Enabled", "false");
    }

    /// <summary>Broker'dan gelmiş gibi bir MQTT mesajını ilgili modül işleyicilerine verir.</summary>
    public async Task DeliverMqttAsync(string vehicleId, string suffix, string json)
    {
        var payload = System.Text.Encoding.UTF8.GetBytes(json);
        foreach (var handler in Services.GetServices<IMqttInboundHandler>().Where(h => h.TopicSuffix == suffix))
            await handler.HandleAsync(vehicleId, payload, CancellationToken.None);
    }
}
