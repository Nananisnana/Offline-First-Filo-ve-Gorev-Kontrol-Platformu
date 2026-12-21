using Microsoft.Extensions.Configuration;

namespace FleetControl.SharedKernel.Hosting;

/// <summary>Aynı kod sahada ve bulutta çalışır; davranış farkı yalnız bu moddan gelir.</summary>
public enum InstanceMode
{
    Field,
    Cloud,
}

/// <summary>Örnek kimliği ve çalışma modu (<c>MODE</c>, <c>INSTANCE_ID</c> ortam değişkenleri).</summary>
public sealed record InstanceOptions(InstanceMode Mode, string InstanceId)
{
    public bool IsField => Mode == InstanceMode.Field;
    public bool IsCloud => Mode == InstanceMode.Cloud;

    public static InstanceOptions From(IConfiguration configuration)
    {
        var modeText = configuration["MODE"] ?? "field";
        if (!Enum.TryParse<InstanceMode>(modeText, ignoreCase: true, out var mode))
            throw new InvalidOperationException($"Geçersiz MODE değeri: '{modeText}' (field | cloud beklenir)");
        var instanceId = configuration["INSTANCE_ID"] ?? (mode == InstanceMode.Field ? "field-01" : "cloud-01");
        return new InstanceOptions(mode, instanceId);
    }
}
