using FleetControl.Modules.Fleet.Domain;

namespace FleetControl.Tests.Unit.Fleet;

public class VehicleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    private static VehicleStateReport Online(long lastSeq = 10) =>
        new(true, null, "0.1.0", "sim", ["telemetry", "mission"], lastSeq, 3, 7);

    private static readonly VehicleStateReport Lwt = new(false, "lwt", null, null, [], 0, 0, 0);

    [Fact]
    public void Yeni_kaydedilen_arac_cevrimdisidir_ve_adi_kimligidir()
    {
        var v = Vehicle.Register("veh-01", T0);
        v.Status.ShouldBe(VehicleStatus.Offline);
        v.Name.ShouldBe("veh-01");
    }

    [Fact]
    public void Cevrimici_durum_mesaji_durumu_degistirir_ve_meta_veriyi_gunceller()
    {
        var v = Vehicle.Register("veh-01", T0);
        v.ApplyState(Online(), T0).ShouldBeTrue();
        v.IsOnline.ShouldBeTrue();
        v.Adapter.ShouldBe("sim");
        v.Supports("mission").ShouldBeTrue();
        v.Supports("safe_action").ShouldBeFalse();
        v.PendingOutbox.ShouldBe(3);
        v.LastSeenAt.ShouldBe(T0);
    }

    [Fact]
    public void Ayni_durum_ikinci_kez_gelirse_degisim_bildirilmez()
    {
        var v = Vehicle.Register("veh-01", T0);
        v.ApplyState(Online(), T0);
        v.ApplyState(Online(), T0.AddSeconds(10)).ShouldBeFalse();
    }

    [Fact]
    public void Lwt_yalniz_durumu_cevrimdisi_yapar_meta_veriyi_ezmez()
    {
        var v = Vehicle.Register("veh-01", T0);
        v.ApplyState(Online(lastSeq: 42), T0);
        v.ApplyState(Lwt, T0.AddSeconds(5)).ShouldBeTrue();
        v.IsOnline.ShouldBeFalse();
        v.Adapter.ShouldBe("sim");
        v.Capabilities.ShouldBe(["telemetry", "mission"]);
        v.LastSeq.ShouldBe(42);
    }

    [Fact]
    public void Son_gorulme_zamani_geri_gitmez()
    {
        var v = Vehicle.Register("veh-01", T0);
        v.Seen(T0.AddSeconds(10));
        v.Seen(T0.AddSeconds(5));
        v.LastSeenAt.ShouldBe(T0.AddSeconds(10));
    }
}
