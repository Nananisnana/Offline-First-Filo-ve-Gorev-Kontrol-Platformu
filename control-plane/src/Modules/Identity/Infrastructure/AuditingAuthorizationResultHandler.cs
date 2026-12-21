using System.Security.Claims;
using FleetControl.Contracts.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Identity.Infrastructure;

/// <summary>
/// Yetkisi olmayan istek (403) denetim kaydına <c>access.denied</c> olarak yazılır (NFR-3: "reddedilir; denetim kaydı
/// yazılır"). Kimliksiz istek (401) yazılmaz: jetonu süresi dolmuş her panel sekmesi kaydı doldurmasın.
/// Yanıtın kendisi çerçevenin varsayılan işleyicisine bırakılır.
/// </summary>
internal sealed class AuditingAuthorizationResultHandler(ILogger<AuditingAuthorizationResultHandler> logger)
    : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(
        RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden)
        {
            var role = context.User.FindFirstValue(IdentityClaims.Role);
            var required = policy.Requirements.OfType<RolesAuthorizationRequirement>()
                .SelectMany(r => r.AllowedRoles).Distinct().ToArray();
            var target = $"{context.Request.Method} {context.Request.Path}";
            logger.LogWarning("Yetkisiz istek reddedildi (403): {Target} rol {Role}", target, role);
            try
            {
                var audit = context.RequestServices.GetRequiredService<IAuditWriter>();
                await audit.WriteAsync("access.denied", target, new { role, required }, context.RequestAborted);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Reddedilen istek denetim kaydına yazılamadı: {Target}", target);
            }
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
