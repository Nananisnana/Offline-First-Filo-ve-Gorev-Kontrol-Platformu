using FleetControl.Contracts.Identity;
using FleetControl.Modules.Identity.Application;
using FleetControl.Modules.Identity.Domain;
using FleetControl.Modules.Identity.Infrastructure;
using FleetControl.SharedKernel.Data;
using FleetControl.SharedKernel.Modules;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace FleetControl.Modules.Identity;

/// <summary>
/// Identity modülü (şema `identity`): Kullanıcılar (tohum veri), giriş, JWT, roller, denetim kaydı (ADR-11).
/// Kimlik doğrulama ve yetki politikaları burada tanımlanır; diğer modüller yalnız <see cref="Policies"/> adlarını
/// ve <see cref="ICurrentUser"/>/<see cref="IAuditWriter"/> arayüzlerini bilir.
/// </summary>
public sealed class IdentityModule : IModule
{
    /// <summary>SignalR tarayıcıda başlık gönderemez; jeton bu yolda <c>access_token</c> sorgu parametresiyle gelir.</summary>
    public const string HubPathPrefix = "/hubs";

    public string Name => "identity";

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        services.AddScoped<IAuditWriter, PostgresAuditWriter>();
        services.AddScoped<IAuditQueries, AuditQueries>();

        services.AddDbContext<IdentityDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddScoped<IUserRepository, EfUserRepository>();
        services.AddSingleton<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
        services.AddSingleton<ITokenIssuer, JwtTokenIssuer>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<UserSeeder>();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.Section))
            .Validate(o => o.Secret.Length >= JwtOptions.MinSecretLength,
                $"Jwt__Secret en az {JwtOptions.MinSecretLength} karakter olmalı (.env: JWT_SECRET)")
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                var o = jwt.Value;
                bearer.MapInboundClaims = false; // claim adları jetondaki gibi kalsın: sub, email, role
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = o.Issuer,
                    ValidAudience = o.Audience,
                    IssuerSigningKey = o.SigningKey(),
                    NameClaimType = IdentityClaims.Email,
                    RoleClaimType = IdentityClaims.Role,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
                bearer.Events = new JwtBearerEvents
                {
                    OnMessageReceived = ctx =>
                    {
                        if (ctx.HttpContext.Request.Path.StartsWithSegments(HubPathPrefix)
                            && ctx.Request.Query["access_token"] is { Count: > 0 } token)
                            ctx.Token = token;
                        return Task.CompletedTask;
                    },
                };
            });

        services.AddAuthorization(o =>
        {
            o.AddPolicy(Policies.Viewer, p => p.RequireRole(Roles.Viewer, Roles.Operator, Roles.Admin));
            o.AddPolicy(Policies.Operator, p => p.RequireRole(Roles.Operator, Roles.Admin));
            o.AddPolicy(Policies.Admin, p => p.RequireRole(Roles.Admin));
            // [Authorize]/[AllowAnonymous] taşımayan her uç (bütün okuma uçları, SignalR hub'ı) en az viewer ister.
            o.FallbackPolicy = o.GetPolicy(Policies.Viewer);
        });
        services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationMiddlewareResultHandler,
            AuditingAuthorizationResultHandler>();
    }

    public async Task InitializeAsync(IServiceProvider services, CancellationToken ct)
    {
        await ModuleMigrations.RunAsync(services, Name, typeof(IdentityModule).Assembly, ct);
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<UserSeeder>().SeedAsync(ct);
    }
}
