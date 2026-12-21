using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FleetControl.Tests.Integration;

/// <summary>Kontrol düzlemini bellek içi test sunucusunda, gerçek PostgreSQL ile ayağa kaldırır.</summary>
public sealed class FleetApiFactory(string connectionString, string mode = "field") : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("MODE", mode);
        builder.UseSetting("INSTANCE_ID", $"{mode}-test");
    }
}
