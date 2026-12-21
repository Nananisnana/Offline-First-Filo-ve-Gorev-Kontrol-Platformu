using System.Net.Http.Json;
using System.Text.Json;
using FleetControl.Contracts.Sync;
using FleetControl.Modules.Sync.Application;
using FleetControl.SharedKernel.Hosting;

namespace FleetControl.Modules.Sync.Infrastructure;

/// <summary>
/// Topluyu bulutun <c>POST /api/sync/batches</c> ucuna yollar (Adapter: HttpClient → <see cref="ISyncTransport"/>).
/// Kimlik, kullanıcı jetonu değil saha örneğinin API anahtarıdır (<c>X-Api-Key</c>, NFR-3).
/// Yalnız 2xx yanıt "bulut topluyu yazdı" demektir; geri kalan her durum hata sayılır ve imleç ilerlemez.
/// </summary>
internal sealed class HttpSyncTransport(IHttpClientFactory httpClients, SyncOptions options, InstanceOptions instance)
    : ISyncTransport
{
    public const string ClientName = "sync";

    public async Task<SyncResult> SendAsync(SyncBatch batch, CancellationToken ct)
    {
        if (!options.Enabled || !Uri.TryCreate(options.CloudUrl, UriKind.Absolute, out var cloud))
            throw new SyncTransportException("Sync:CloudUrl tanımlı değil ya da geçersiz");

        var client = httpClients.CreateClient(ClientName);
        client.Timeout = options.RequestTimeout;
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(cloud, "api/sync/batches"))
        {
            Content = JsonContent.Create(
                new SyncBatchRequest(instance.InstanceId, batch.Stream, batch.FromSeq, batch.ToSeq, batch.Items),
                options: JsonSerializerOptions.Web),
        };
        request.Headers.Add(SyncApiKeys.Header, options.ApiKey ?? string.Empty);

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new SyncTransportException($"Bulut ulaşılamadı: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new SyncTransportException($"Bulut {options.RequestTimeout.TotalSeconds:0} sn içinde yanıt vermedi", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var title = await ProblemTitleAsync(response, ct);
                throw new SyncTransportException($"Bulut topluyu reddetti: HTTP {(int)response.StatusCode} {title}".TrimEnd());
            }

            var body = await response.Content.ReadFromJsonAsync<SyncBatchResponse>(JsonSerializerOptions.Web, ct)
                       ?? throw new SyncTransportException("Bulut yanıtı boş");
            return new SyncResult(body.Accepted, body.Duplicates);
        }
    }

    private static async Task<string> ProblemTitleAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return doc.RootElement.TryGetProperty("title", out var t) ? t.GetString() ?? string.Empty : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}
