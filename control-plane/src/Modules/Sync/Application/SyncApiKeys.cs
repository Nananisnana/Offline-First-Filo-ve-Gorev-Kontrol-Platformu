using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace FleetControl.Modules.Sync.Application;

/// <summary>
/// Bulut örneğinin kabul ettiği senkron API anahtarları (<c>Sync__ApiKeys</c>, virgülle ayrılmış). Senkron ucu
/// kullanıcı jetonu değil, saha örneğinin anahtarıyla çağrılır. Karşılaştırma sabit sürelidir.
/// </summary>
public sealed class SyncApiKeys(IConfiguration configuration)
{
    public const string Header = "X-Api-Key";

    private readonly byte[][] _keys = (configuration["Sync:ApiKeys"] ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(k => Encoding.UTF8.GetBytes(k))
        .ToArray();

    public bool IsValid(string? key)
    {
        if (string.IsNullOrEmpty(key)) return false;
        var candidate = Encoding.UTF8.GetBytes(key);
        var valid = false;
        foreach (var k in _keys)
            valid |= CryptographicOperations.FixedTimeEquals(k, candidate);
        return valid;
    }
}
