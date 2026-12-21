namespace FleetControl.Modules.Missions.Domain;

/// <summary>Görevin bir noktası, havuz çerçevesinde (yerel metre, 50 × 25 m).</summary>
internal sealed record Waypoint(double X, double Y, double Depth, double Speed)
{
    public const double PoolWidthM = 50;
    public const double PoolLengthM = 25;
    public const double MaxDepthM = 5;
    public const double MaxSpeedMps = 2;

    /// <returns>Geçersizse açıklaması; geçerliyse null.</returns>
    public string? Validate()
    {
        if (!double.IsFinite(X) || X < 0 || X > PoolWidthM) return $"x 0-{PoolWidthM} m arasında olmalı";
        if (!double.IsFinite(Y) || Y < 0 || Y > PoolLengthM) return $"y 0-{PoolLengthM} m arasında olmalı";
        if (!double.IsFinite(Depth) || Depth < 0 || Depth > MaxDepthM) return $"derinlik 0-{MaxDepthM} m arasında olmalı";
        if (!double.IsFinite(Speed) || Speed <= 0 || Speed > MaxSpeedMps) return $"hız 0-{MaxSpeedMps} m/s arasında olmalı";
        return null;
    }
}
