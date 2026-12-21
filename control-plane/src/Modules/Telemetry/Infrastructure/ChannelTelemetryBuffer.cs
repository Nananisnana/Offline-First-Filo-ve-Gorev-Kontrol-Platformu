using System.Threading.Channels;
using FleetControl.Modules.Telemetry.Application;
using FleetControl.Modules.Telemetry.Domain;

namespace FleetControl.Modules.Telemetry.Infrastructure;

/// <summary>
/// Sınırlı kanal (50.000 satır). Dolunca yazan taraf (MQTT işleyicisi) bekler; bu da PUBACK'i
/// geciktirir ve mesajlar broker'daki kalıcı oturum kuyruğunda birikir.
/// </summary>
internal sealed class ChannelTelemetryBuffer : ITelemetryBuffer
{
    public const int Capacity = 50_000;

    private readonly Channel<TelemetryRow> _channel = Channel.CreateBounded<TelemetryRow>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });

    public ChannelReader<TelemetryRow> Reader => _channel.Reader;

    public ValueTask EnqueueAsync(TelemetryRow row, CancellationToken ct) => _channel.Writer.WriteAsync(row, ct);
}
