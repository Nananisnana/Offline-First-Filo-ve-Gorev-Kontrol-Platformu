using System.Reflection;
using System.Text.Json;
using FleetControl.Contracts.Alarms;
using FleetControl.Contracts.Fleet;
using FleetControl.Contracts.Missions;
using FleetControl.Contracts.Sync;
using FleetControl.Host.Composition;
using FleetControl.Host.Diagnostics;
using FleetControl.Host.Health;
using FleetControl.Host.Hosting;
using FleetControl.Host.Live;
using FleetControl.Host.Mqtt;
using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Diagnostics;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Hosting;
using FleetControl.SharedKernel.Live;
using FleetControl.SharedKernel.Time;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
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
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ICorrelationContext, HttpCorrelationContext>();

// --- Canlı itme: SignalR (Adapter: IHubContext → ILivePush) + olay yolundan panele Observer ---
builder.Services.AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
builder.Services.AddSingleton<ILivePush, SignalRLivePush>();
builder.Services.AddScoped<IEventHandler<VehiclePresenceChanged>, LiveEventForwarder>();
builder.Services.AddScoped<IEventHandler<MissionStateChanged>, LiveEventForwarder>();
builder.Services.AddScoped<IEventHandler<CommandAcknowledged>, LiveEventForwarder>();
builder.Services.AddScoped<IEventHandler<AlarmRaised>, LiveEventForwarder>();
builder.Services.AddScoped<IEventHandler<AlarmCleared>, LiveEventForwarder>();
builder.Services.AddScoped<IEventHandler<AlarmAcknowledged>, LiveEventForwarder>();
builder.Services.AddScoped<IEventHandler<SyncBatchApplied>, LiveEventForwarder>();
builder.Services.AddFleetDatabase(builder.Configuration);
var health = builder.Services.AddHealthChecks()
    .AddCheck<PostgresHealthCheck>("postgres", tags: ["ready"]);
builder.Services.AddFleetMqtt(builder.Configuration, instance, health);

// Panel tarayıcıdan farklı bir kökenden (localhost:3000) çağırır
var corsOrigins = (builder.Configuration["Cors:Origins"] ?? "http://localhost:3000,http://localhost:3001")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

// --- Modüller: her biri kendi servislerini kaydeder; controller'ları MVC'ye "application part" olarak eklenir ---
var mvc = builder.Services
    .AddControllers(o => o.Filters.Add<CloudReadOnlyFilter>())
    .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
foreach (var module in ModuleCatalog.All)
{
    module.AddServices(builder.Services, builder.Configuration);
    mvc.AddApplicationPart(module.GetType().Assembly);
}

builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    // Swagger arayüzündeki "Authorize" düğmesi: POST /api/auth/login yanıtındaki jeton yapıştırılır.
    o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "POST /api/auth/login yanıtındaki token",
    });
    o.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
    });
});

var app = builder.Build();

await ModuleInitializer.InitializeAllAsync(
    app.Services, ModuleCatalog.All, app.Services.GetRequiredService<ILogger<Program>>(), app.Lifetime.ApplicationStopping);

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
// API belgesi herkese açık (uçların kendisi değil); yetki ara katmanından önce gelmeli, yoksa varsayılan politika 401 verir.
app.UseSwagger();
app.UseSwaggerUI();
// Kimlik doğrulama ve yetki (ADR-11): JWT + üç rol. Politikalar Identity modülünde; işaretsiz uçlar en az viewer ister.
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<FleetHub>(FleetHub.Path);
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
app.MapGet("/api/system/info", (InstanceOptions inst) => Results.Ok(new
{
    mode = inst.Mode.ToString().ToLowerInvariant(),
    instanceId = inst.InstanceId,
    version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3),
    modules = ModuleCatalog.All.Select(m => m.Name),
})).AllowAnonymous();

await app.RunAsync();

/// <summary>Entegrasyon testlerinde <c>WebApplicationFactory&lt;Program&gt;</c> için.</summary>
public partial class Program;
