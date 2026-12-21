using System.Reflection;
using System.Text.Json;
using FleetControl.Host.Composition;
using FleetControl.Host.Diagnostics;
using FleetControl.Host.Health;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Hosting;
using FleetControl.SharedKernel.Time;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Serilog;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);

// --- Loglama: Serilog JSON, her satırda correlationId (istekte) ve vehicleId (MQTT işlerken) ---
builder.Services.AddSerilog((services, lc) => lc
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(new RenderedCompactJsonFormatter()));

// --- Paylaşılan teknik servisler ---
var instance = InstanceOptions.From(builder.Configuration);
builder.Services.AddSingleton(instance);
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<IEventBus, InProcessEventBus>();

// --- Modüller: her biri kendi servislerini kaydeder; controller'ları MVC'ye "application part" olarak eklenir ---
var mvc = builder.Services
    .AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
foreach (var module in ModuleCatalog.All)
{
    module.AddServices(builder.Services, builder.Configuration);
    mvc.AddApplicationPart(module.GetType().Assembly);
}

builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks()
    .AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"]);

var app = builder.Build();

await ModuleInitializer.InitializeAllAsync(
    app.Services, ModuleCatalog.All, app.Services.GetRequiredService<ILogger<Program>>(), app.Lifetime.ApplicationStopping);

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSwagger();
app.UseSwaggerUI();

app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") });
app.MapGet("/api/system/info", (InstanceOptions inst) => Results.Ok(new
{
    mode = inst.Mode.ToString().ToLowerInvariant(),
    instanceId = inst.InstanceId,
    version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3),
    modules = ModuleCatalog.All.Select(m => m.Name),
}));

await app.RunAsync();

/// <summary>Entegrasyon testlerinde <c>WebApplicationFactory&lt;Program&gt;</c> için.</summary>
public partial class Program;
