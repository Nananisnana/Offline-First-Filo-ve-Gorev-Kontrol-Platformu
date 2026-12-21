using FleetControl.SharedKernel.Diagnostics;

namespace FleetControl.Host.Diagnostics;

/// <summary>
/// <see cref="CorrelationIdMiddleware"/>'in isteğe verdiği kimliği modüllere açar.
/// HTTP dışında (MQTT işleyicileri, arka plan servisleri) değer yoktur.
/// </summary>
internal sealed class HttpCorrelationContext(IHttpContextAccessor accessor) : ICorrelationContext
{
    public string? CorrelationId => accessor.HttpContext?.TraceIdentifier;
}
