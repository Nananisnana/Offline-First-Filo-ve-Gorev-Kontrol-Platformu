using System.Text.Json;
using FleetControl.SharedKernel.Domain;
using FleetControl.SharedKernel.EventStore;

namespace FleetControl.Tests.Unit;

public class EventTypeRegistryTests
{
    private sealed record Moved(int Index, string Note) : DomainEvent;

    private sealed record Stopped : DomainEvent;

    private static readonly EventTypeRegistry Registry = new EventTypeRegistry().Register<Moved>().Register<Stopped>("Halted");

    [Fact]
    public void Gidis_donus_tipi_alanlari_ve_zamani_korur()
    {
        var at = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        var e = new Moved(3, "x") { OccurredAt = at };

        var json = Registry.Serialize(e);
        json.ShouldBe("""{"index":3,"note":"x"}"""); // zaman gövdede değil, ayrı sütunda
        var back = Registry.Deserialize(Registry.NameOf(e), JsonDocument.Parse(json).RootElement, at);

        back.ShouldBe(e);
        back.OccurredAt.ShouldBe(at);
    }

    [Fact]
    public void Kayitli_ad_sinif_adindan_bagimsizdir()
    {
        Registry.NameOf(new Stopped()).ShouldBe("Halted");
        Registry.IsKnown("Stopped").ShouldBeFalse();
    }

    [Fact]
    public void Bilinmeyen_tip_ve_cift_kayit_hata_verir()
    {
        Should.Throw<UnknownEventTypeException>(() =>
            Registry.Deserialize("Yok", JsonDocument.Parse("{}").RootElement, DateTimeOffset.UnixEpoch));
        Should.Throw<InvalidOperationException>(() => new EventTypeRegistry().Register<Moved>().Register<Moved>("Baska"));
    }
}
