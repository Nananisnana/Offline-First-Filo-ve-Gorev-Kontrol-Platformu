using Serilog.Context;

namespace FleetControl.Host.Diagnostics;

/// <summary>
/// Her isteğe bir <c>correlationId</c> verir (istemci <c>X-Correlation-Id</c> gönderdiyse onu kullanır),
/// yanıt başlığına yazar ve isteğin bütün log satırlarına ekler.
/// </summary>
internal sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers.TryGetValue(HeaderName, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.ToString()
            : context.TraceIdentifier;
        context.TraceIdentifier = correlationId;
        context.Response.Headers[HeaderName] = correlationId;
        using (LogContext.PushProperty("correlationId", correlationId))
        {
            await next(context);
        }
    }
}
