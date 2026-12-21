using FleetControl.Contracts.Alarms;
using FleetControl.Contracts.Fleet;
using FleetControl.Contracts.Missions;
using FleetControl.Contracts.Sync;
using FleetControl.SharedKernel.Events;
using FleetControl.SharedKernel.Live;

namespace FleetControl.Host.Live;

/// <summary>
/// Observer: olay yolundaki modül olaylarını dinler ve panele iter. Yayınlayan modül paneli tanımaz;
/// yeni bir canlı mesaj eklemek için burada bir işleyici eklemek yeterlidir.
/// </summary>
internal sealed class LiveEventForwarder(ILivePush live)
    : IEventHandler<VehiclePresenceChanged>, IEventHandler<MissionStateChanged>, IEventHandler<CommandAcknowledged>,
      IEventHandler<AlarmRaised>, IEventHandler<AlarmCleared>, IEventHandler<AlarmAcknowledged>,
      IEventHandler<SyncBatchApplied>
{
    public Task HandleAsync(VehiclePresenceChanged e, CancellationToken ct) =>
        live.ToFleetAsync(LiveMessages.VehiclePresenceChanged, e, ct);

    /// <summary>Görev listesi ve filo kartları herkeste güncellensin: bütün panellere.</summary>
    public Task HandleAsync(MissionStateChanged e, CancellationToken ct) =>
        live.ToFleetAsync(LiveMessages.MissionStateChanged, e, ct);

    /// <summary>Komut geçmişi yalnız o aracın sayfasında görünür: araç grubuna.</summary>
    public Task HandleAsync(CommandAcknowledged e, CancellationToken ct) =>
        live.ToVehicleAsync(e.VehicleId, LiveMessages.CommandAcknowledged, e, ct);

    /// <summary>Alarm listesi ve üst çubuktaki sayaç her panelde güncellensin: bütün panellere.</summary>
    public Task HandleAsync(AlarmRaised e, CancellationToken ct) => live.ToFleetAsync(LiveMessages.AlarmRaised, e, ct);

    public Task HandleAsync(AlarmCleared e, CancellationToken ct) => live.ToFleetAsync(LiveMessages.AlarmCleared, e, ct);

    public Task HandleAsync(AlarmAcknowledged e, CancellationToken ct) =>
        live.ToFleetAsync(LiveMessages.AlarmAcknowledged, e, ct);

    /// <summary>Bulut: sahadan yeni veri geldi; panel ilgili sorguları yeniler (bulutta MQTT yok, tek canlı sinyal bu).</summary>
    public Task HandleAsync(SyncBatchApplied e, CancellationToken ct) => live.ToFleetAsync(LiveMessages.SyncBatchApplied, e, ct);
}
