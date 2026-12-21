using FleetControl.Modules.Fleet.Application;
using FleetControl.Modules.Fleet.Domain;

namespace FleetControl.Tests.Unit.Fleet;

public class VehicleCommandTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    private static VehicleCommand Sent(int ttlSeconds = 60)
    {
        var c = VehicleCommand.Issue(Guid.NewGuid(), "veh-01", "vehicle.stop", "{}", "operator", T0, TimeSpan.FromSeconds(ttlSeconds));
        c.MarkSent(T0);
        return c;
    }

    [Fact]
    public void Yeni_komut_pending_yayinlaninca_sent()
    {
        var c = VehicleCommand.Issue(Guid.NewGuid(), "veh-01", "agent.ping", "", "op", T0, TimeSpan.FromSeconds(30));
        c.Status.ShouldBe(CommandStatus.Pending);
        c.ArgsJson.ShouldBe("{}");
        c.ExpiresAt.ShouldBe(T0.AddSeconds(30));

        c.MarkSent(T0.AddSeconds(1));
        c.Status.ShouldBe(CommandStatus.Sent);
        c.IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void Onaylar_ileri_gider_yinelenen_ve_geride_kalan_yok_sayilir()
    {
        var c = Sent();
        c.ApplyAck(CommandStatus.Accepted, null, T0.AddSeconds(1)).ShouldBeTrue();
        c.ApplyAck(CommandStatus.Accepted, null, T0.AddSeconds(1)).ShouldBeFalse(); // broker tekrar teslimi
        c.ApplyAck(CommandStatus.Executed, null, T0.AddSeconds(2)).ShouldBeTrue();
        c.ApplyAck(CommandStatus.Accepted, null, T0.AddSeconds(3)).ShouldBeFalse(); // sırası karışmış
        c.ApplyAck(CommandStatus.Failed, "x", T0.AddSeconds(4)).ShouldBeFalse();

        c.Status.ShouldBe(CommandStatus.Executed);
        c.IsFinal.ShouldBeTrue();
    }

    [Fact]
    public void Executed_accepted_dan_once_gelirse_de_sonuc_executed()
    {
        var c = Sent();
        c.ApplyAck(CommandStatus.Executed, null, T0).ShouldBeTrue();
        c.ApplyAck(CommandStatus.Accepted, null, T0).ShouldBeFalse();
        c.Status.ShouldBe(CommandStatus.Executed);
    }

    [Fact]
    public void Arac_pending_ya_da_sent_bildiremez() =>
        Should.Throw<ArgumentException>(() => Sent().ApplyAck(CommandStatus.Sent, null, T0));

    [Fact]
    public void Sure_dolmadan_expire_etmez_dolunca_eder()
    {
        var c = Sent(ttlSeconds: 10);
        c.Expire(T0.AddSeconds(10)).ShouldBeFalse();
        c.Expire(T0.AddSeconds(11)).ShouldBeTrue();
        c.Status.ShouldBe(CommandStatus.Expired);
        c.AckDetail.ShouldBe(VehicleCommand.ServerExpiryDetail);
        c.Expire(T0.AddSeconds(12)).ShouldBeFalse();
    }

    [Fact]
    public void Kabul_edilmis_komut_sure_dolsa_da_expire_olmaz()
    {
        var c = Sent(ttlSeconds: 10);
        c.ApplyAck(CommandStatus.Accepted, null, T0.AddSeconds(5));
        c.Expire(T0.AddSeconds(20)).ShouldBeFalse();
        c.Status.ShouldBe(CommandStatus.Accepted);
    }

    [Fact]
    public void Gec_gelen_arac_onayi_sunucunun_doldurdugu_sureyi_duzeltir()
    {
        var c = Sent(ttlSeconds: 10);
        c.Expire(T0.AddSeconds(11));

        c.ApplyAck(CommandStatus.Executed, null, T0.AddSeconds(12)).ShouldBeTrue();
        c.Status.ShouldBe(CommandStatus.Executed);
    }

    [Fact]
    public void Aracin_bildirdigi_expired_kesindir()
    {
        var c = Sent(ttlSeconds: 10);
        c.ApplyAck(CommandStatus.Expired, null, T0.AddSeconds(30)).ShouldBeTrue();
        c.ApplyAck(CommandStatus.Executed, null, T0.AddSeconds(31)).ShouldBeFalse();
        c.Status.ShouldBe(CommandStatus.Expired);
    }

    [Theory]
    [InlineData("accepted", true, "Accepted")]
    [InlineData("executed", true, "Executed")]
    [InlineData("rejected", true, "Rejected")]
    [InlineData("expired", true, "Expired")]
    [InlineData("duplicate", false, "Pending")]
    [InlineData("bilinmeyen", false, "Pending")]
    public void Kablo_durumlari_cevrilir(string wire, bool ok, string expected)
    {
        var ack = new CommandAckMessage(1, Guid.NewGuid(), "veh-01", wire, 0, null);
        ack.TryGetStatus(out var status).ShouldBe(ok);
        status.ShouldBe(Enum.Parse<CommandStatus>(expected));
    }
}
