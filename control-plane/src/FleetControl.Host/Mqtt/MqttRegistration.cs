using FleetControl.SharedKernel.Hosting;
using FleetControl.SharedKernel.Messaging;
using MQTTnet;

namespace FleetControl.Host.Mqtt;

internal static class MqttRegistration
{
    /// <summary>Saha modunda MQTT açık; bulut modunda araçlarla konuşulmaz (veri senkronla gelir).</summary>
    public static IServiceCollection AddFleetMqtt(
        this IServiceCollection services, IConfiguration configuration, InstanceOptions instance, IHealthChecksBuilder health)
    {
        var section = configuration.GetSection(MqttOptions.Section);
        services.Configure<MqttOptions>(section);
        var enabled = instance.IsField && section.GetValue(nameof(MqttOptions.Enabled), true);

        if (!enabled)
        {
            services.AddSingleton<IMqttPublisher, DisabledMqttPublisher>();
            return services;
        }

        services.AddSingleton(_ => new MqttClientFactory().CreateMqttClient());
        services.AddSingleton<IMqttPublisher, MqttPublisher>();
        services.AddHostedService<MqttIngestService>();
        health.AddCheck<MqttHealthCheck>("mqtt", tags: ["ready"]);
        return services;
    }
}
