using System.Text.Json;
using FleetControl.SharedKernel.Events;

namespace FleetControl.Contracts.Sync;

/// <summary>
/// Saha tarafında bir akışın imleçten sonraki kayıtlarını okur. Her modül kendi akışı için
/// bir gerçekleme kaydeder; yeni akış eklemek Sync modülünü değiştirmez (OCP, ADR-07).
///
/// İki tür akış vardır:
/// <list type="bullet">
/// <item><b>İmleçli</b> (telemetri, olay kayıtları): <see cref="SyncBatch.ToSeq"/> son kaydın sıra numarasıdır;
/// aynı aralık ikinci kez gönderilirse alıcı yinelemeleri atlar.</item>
/// <item><b>Anlık görüntü</b> (araç listesi, kural kümesi): bütün kayıtlar gönderilir, <see cref="SyncBatch.ToSeq"/>
/// içeriğin sürümü ya da parmak izidir; değişmediyse boş toplu döner.</item>
/// </list>
/// </summary>
public interface ISyncSource
{
    string Stream { get; }

    /// <summary>İmleçten sonraki en çok <see cref="SyncReadRequest.Max"/> kayıt. Gönderecek bir şey yoksa boş toplu.</summary>
    Task<SyncBatch> ReadAsync(SyncReadRequest request, CancellationToken ct);

    /// <summary>İmleçten sonra bekleyen kayıt sayısı (durum ekranı için).</summary>
    Task<long> PendingAsync(long afterSeq, CancellationToken ct);
}

/// <param name="AfterSeq">Son başarılı gönderimin <see cref="SyncBatch.ToSeq"/> değeri (ilk seferde 0).</param>
/// <param name="Max">Bir toplunun en çok kayıt sayısı.</param>
/// <param name="SettleSeconds">
/// Kararlılık penceresi: son bu kadar saniyede başlamış işlemlerin satırları bu turda okunmaz. Kimlik sütunu
/// (<c>global_seq</c>, <c>ingest_seq</c>) işlem içinde verilir ama işlemler farklı sırada onaylanabilir; pencere,
/// henüz onaylanmamış küçük numaralı bir satırın imlecin arkasında kalmasını önler (ADR-07).
/// </param>
public sealed record SyncReadRequest(long AfterSeq, int Max, double SettleSeconds);

/// <summary>Bulut tarafında bir akışın toplu kaydını yinelemeye dayanıklı biçimde uygular.</summary>
public interface ISyncSink
{
    string Stream { get; }

    /// <exception cref="SyncPayloadException">Toplu içindeki bir kayıt beklenen biçimde değil.</exception>
    Task<SyncResult> ApplyAsync(SyncBatch batch, CancellationToken ct);
}

public sealed record SyncBatch(string Stream, long FromSeq, long ToSeq, IReadOnlyList<JsonElement> Items)
{
    public static SyncBatch Empty(string stream, long afterSeq) => new(stream, afterSeq, afterSeq, []);
}

/// <param name="Accepted">Bulutta yeni yazılan (ya da değişen) kayıt sayısı.</param>
/// <param name="Duplicates">Zaten bulunduğu için atlanan kayıt sayısı.</param>
public sealed record SyncResult(int Accepted, int Duplicates);

/// <summary>Alıcı, toplu içindeki bir kaydı çözemedi (eksik alan, yanlış tip). Uç 400 döner.</summary>
public sealed class SyncPayloadException(string message, Exception? inner = null) : Exception(message, inner);

public sealed record SyncBatchApplied(string Stream, string InstanceId, long ToSeq, int Accepted, int Duplicates)
    : IIntegrationEvent;
