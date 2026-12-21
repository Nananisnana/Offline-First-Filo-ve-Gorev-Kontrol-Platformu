using FleetControl.SharedKernel.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FleetControl.Tests.Unit;

public class InProcessEventBusTests
{
    private sealed record Ping(int N) : IIntegrationEvent;

    private sealed class Recorder
    {
        public List<string> Calls { get; } = [];
    }

    private sealed class FirstHandler(Recorder r) : IEventHandler<Ping>
    {
        public Task HandleAsync(Ping e, CancellationToken ct) { r.Calls.Add($"first:{e.N}"); return Task.CompletedTask; }
    }

    private sealed class FailingHandler(Recorder r) : IEventHandler<Ping>
    {
        public Task HandleAsync(Ping e, CancellationToken ct) { r.Calls.Add("failing"); throw new InvalidOperationException("bozuk"); }
    }

    private sealed class LastHandler(Recorder r) : IEventHandler<Ping>
    {
        public Task HandleAsync(Ping e, CancellationToken ct) { r.Calls.Add($"last:{e.N}"); return Task.CompletedTask; }
    }

    private static (IEventBus bus, Recorder rec) Build(params Type[] handlers)
    {
        var services = new ServiceCollection().AddLogging().AddSingleton<Recorder>();
        foreach (var h in handlers) services.AddScoped(typeof(IEventHandler<Ping>), h);
        services.AddSingleton<IEventBus, InProcessEventBus>();
        var sp = services.BuildServiceProvider();
        return (sp.GetRequiredService<IEventBus>(), sp.GetRequiredService<Recorder>());
    }

    [Fact]
    public async Task Isleyicileri_kayit_sirasiyla_cagirir()
    {
        var (bus, rec) = Build(typeof(FirstHandler), typeof(LastHandler));
        await bus.PublishAsync(new Ping(1));
        rec.Calls.ShouldBe(["first:1", "last:1"]);
    }

    [Fact]
    public async Task Bir_isleyicinin_hatasi_yutulur_ve_digerleri_calismaya_devam_eder()
    {
        var (bus, rec) = Build(typeof(FirstHandler), typeof(FailingHandler), typeof(LastHandler));
        await Should.NotThrowAsync(() => bus.PublishAsync(new Ping(2)));
        rec.Calls.ShouldBe(["first:2", "failing", "last:2"]);
    }

    [Fact]
    public async Task Isleyici_yoksa_sessizce_biter()
    {
        var (bus, rec) = Build();
        await bus.PublishAsync(new Ping(3));
        rec.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Iptal_istenmisse_iptal_hatasi_yutulmaz()
    {
        var (bus, _) = Build(typeof(CancellingHandler));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => bus.PublishAsync(new Ping(4), cts.Token));
    }

    private sealed class CancellingHandler : IEventHandler<Ping>
    {
        public Task HandleAsync(Ping e, CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    }
}
