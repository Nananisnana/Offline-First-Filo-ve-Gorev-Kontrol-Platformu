using Microsoft.Extensions.Diagnostics.HealthChecks;
using MQTTnet;

namespace FleetControl.Host.Mqtt;

/// <summary><c>/health/ready</c>: broker bağlantısı açık mı?</summary>
internal sealed class MqttHealthCheck(IMqttClient client) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        Task.FromResult(client.IsConnected
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("MQTT broker'a bağlı değil"));
}
