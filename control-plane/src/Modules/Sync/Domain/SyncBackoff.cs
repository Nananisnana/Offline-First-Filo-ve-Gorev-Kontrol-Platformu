namespace FleetControl.Modules.Sync.Domain;

/// <summary>
/// Hata sonrası bekleme: 1, 2, 4, 8, 16 sn, sonra üst sınırda (30 sn) kalır. Bulut uzun süre kapalıysa saha
/// onu saniyede bir yoklamaz; açıldığında en geç üst sınır kadar sonra fark eder (NFR-4: yakınsama ≤ 60 sn).
/// </summary>
internal static class SyncBackoff
{
    public static TimeSpan Delay(int consecutiveFailures, TimeSpan max)
    {
        if (consecutiveFailures <= 0) return TimeSpan.Zero;
        var seconds = Math.Pow(2, Math.Min(consecutiveFailures - 1, 30));
        return TimeSpan.FromSeconds(Math.Min(seconds, max.TotalSeconds));
    }
}
