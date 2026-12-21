using FleetControl.Contracts.Sync;
using Microsoft.Extensions.Logging;

namespace FleetControl.Modules.Sync.Application;

public sealed record SyncStreamOutcome(string Stream, int Batches, int Items, int Accepted, int Duplicates, long Cursor);

public sealed record SyncRunResult(IReadOnlyList<SyncStreamOutcome> Streams)
{
    public int Items => Streams.Sum(s => s.Items);
}

/// <summary>Bir akışın gönderimi başarısız oldu; tur durdu (sonraki akışlar bu turda denenmedi).</summary>
public sealed class SyncRunException(string stream, Exception inner)
    : Exception($"'{stream}' akışı gönderilemedi: {inner.Message}", inner)
{
    public string Stream { get; } = stream;
}

/// <summary>
/// Bir senkron turu (saha → bulut, ADR-07). Her akış için: imleçten sonrasını oku → gönder → bulut onaylarsa imleci
/// ilerlet. Toplu doluysa aynı akıştan devam eder (birikmiş veriyi boşaltma). Gönderim başarısızsa imleç yerinde
/// kalır ve tur durur: bulut büyük olasılıkla ulaşılamıyordur, kalan akışları denemek yalnız zaman kaybıdır.
/// Hangi akışların olduğunu bilmez; modüllerin kaydettiği <see cref="ISyncSource"/>'ları sırayla dolaşır (OCP).
/// </summary>
internal sealed class SyncWorker(
    IEnumerable<ISyncSource> sources, ISyncStateStore state, ISyncTransport transport, SyncOptions options,
    ILogger<SyncWorker> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<SyncRunResult> RunOnceAsync(CancellationToken ct)
    {
        // Arka plan servisi ile "şimdi senkronize et" aynı anda tur başlatmasın
        await _gate.WaitAsync(ct);
        try
        {
            var cursors = await state.GetCursorsAsync(ct);
            var outcomes = new List<SyncStreamOutcome>();
            foreach (var source in sources)
            {
                var cursor = cursors.TryGetValue(source.Stream, out var c) ? c.LastSeq : 0;
                outcomes.Add(await DrainAsync(source, cursor, ct));
            }

            return new SyncRunResult(outcomes);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SyncStreamOutcome> DrainAsync(ISyncSource source, long cursor, CancellationToken ct)
    {
        int batches = 0, items = 0, accepted = 0, duplicates = 0;
        try
        {
            while (batches < SyncLimits.MaxBatchesPerStreamPerRun)
            {
                var batch = await source.ReadAsync(new SyncReadRequest(cursor, options.MaxBatch, options.SettleSeconds), ct);
                if (batch.Items.Count == 0) break;

                var result = await transport.SendAsync(batch, ct);
                await state.SaveSuccessAsync(source.Stream, batch.ToSeq, ct);
                cursor = batch.ToSeq;
                batches++;
                items += batch.Items.Count;
                accepted += result.Accepted;
                duplicates += result.Duplicates;
                logger.LogInformation(
                    "Senkron toplusu gönderildi: {Stream} {FromSeq}→{ToSeq} {Count} kayıt (kabul {Accepted}, yineleme {Duplicates})",
                    source.Stream, batch.FromSeq, batch.ToSeq, batch.Items.Count, result.Accepted, result.Duplicates);

                if (batch.Items.Count < options.MaxBatch) break;
            }
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            await state.SaveErrorAsync(source.Stream, ex.Message, CancellationToken.None);
            throw new SyncRunException(source.Stream, ex);
        }

        return new SyncStreamOutcome(source.Stream, batches, items, accepted, duplicates, cursor);
    }
}
