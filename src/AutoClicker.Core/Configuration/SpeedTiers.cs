namespace AutoClicker.Core.Configuration;

public enum SpeedTier
{
    Beginner,
    Normal,
    Fast,
    Extreme,
    Ultra,
    Insane,
    Maximum,
    Custom,
}

/// <param name="MinCps">Lower bound of the tier (inclusive).</param>
/// <param name="MaxCps">Upper bound of the tier (inclusive).</param>
/// <param name="DefaultCps">Value used when the tier is selected for the first time.</param>
public sealed record SpeedTierInfo(SpeedTier Tier, double MinCps, double MaxCps, double DefaultCps)
{
    public double Clamp(double cps) => Math.Clamp(cps, MinCps, MaxCps);
}

public static class SpeedTiers
{
    /// <summary>Absolute safety cap of the engine. Intervals below 1 ms are not schedulable reliably on Windows.</summary>
    public const double HardMaxCps = 1000;

    /// <summary>Slowest supported rate: one click per hour.</summary>
    public const double HardMinCps = 1.0 / 3600;

    public static readonly IReadOnlyList<SpeedTierInfo> All =
    [
        new(SpeedTier.Beginner, 1, 5, 3),
        new(SpeedTier.Normal, 5, 15, 10),
        new(SpeedTier.Fast, 15, 30, 20),
        new(SpeedTier.Extreme, 30, 60, 45),
        new(SpeedTier.Ultra, 60, 100, 80),
        new(SpeedTier.Insane, 100, 250, 150),
        new(SpeedTier.Maximum, 250, 500, 350),
        new(SpeedTier.Custom, HardMinCps, HardMaxCps, 25),
    ];

    public static SpeedTierInfo Get(SpeedTier tier) => All[(int)tier];
}
