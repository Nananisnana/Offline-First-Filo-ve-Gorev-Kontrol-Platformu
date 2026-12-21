using FleetControl.SharedKernel.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FleetControl.Host.Hosting;

/// <summary>
/// MODE=cloud örneği salt okunurdur (ADR-07): veri yalnız sahadan senkronla gelir, bulutta değiştirilmez.
/// GET/HEAD/OPTIONS dışındaki istekler 409 alır; <see cref="AllowOnCloudAttribute"/> ile işaretli uçlar (giriş,
/// senkron toplusu) istisnadır. Kimlik doğrulama ve yetki bu filtreden önce çalışır: jetonsuz istek yine 401 alır.
/// Kural tek yerde: modüllerin controller'ları moddan habersizdir.
/// </summary>
internal sealed class CloudReadOnlyFilter(InstanceOptions instance) : IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (!instance.IsCloud) return;
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)) return;
        if (context.ActionDescriptor.EndpointMetadata.OfType<AllowOnCloudAttribute>().Any()) return;

        context.Result = new ObjectResult(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Bulut örneği salt okunur",
            Detail = "Değişiklikler saha örneğinde yapılır ve senkronla buluta gelir (MODE=cloud).",
        })
        { StatusCode = StatusCodes.Status409Conflict };
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
