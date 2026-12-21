namespace FleetControl.SharedKernel.Time;

/// <summary>Saat soyutlaması: zamana bağlı iş kuralları (komut süresi, çevrimdışı tespiti) deterministik test edilir.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
