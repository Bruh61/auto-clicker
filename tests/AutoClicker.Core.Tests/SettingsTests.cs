using AutoClicker.Core.Configuration;
using AutoClicker.Core.Engine;

namespace AutoClicker.Core.Tests;

public class SettingsTests
{
    [Fact]
    public void Tier_table_matches_specification()
    {
        (SpeedTier, double, double)[] expected =
        [
            (SpeedTier.Beginner, 1, 5), (SpeedTier.Normal, 5, 15), (SpeedTier.Fast, 15, 30), (SpeedTier.Extreme, 30, 60),
            (SpeedTier.Ultra, 60, 100), (SpeedTier.Insane, 100, 250), (SpeedTier.Maximum, 250, 500),
        ];
        foreach (var (tier, min, max) in expected)
        {
            var info = SpeedTiers.Get(tier);
            Assert.Equal(min, info.MinCps);
            Assert.Equal(max, info.MaxCps);
            Assert.InRange(info.DefaultCps, min, max);
        }
    }

    [Fact]
    public void Tier_value_is_clamped_to_tier_range()
    {
        var s = new ClickSettings { Tier = SpeedTier.Fast, TierCps = 500 };
        Assert.Equal(30, s.ResolveTargetCps());
        s.TierCps = 1;
        Assert.Equal(15, s.ResolveTargetCps());
    }

    [Fact]
    public void Max_cps_caps_every_tier()
    {
        var s = new ClickSettings { Tier = SpeedTier.Maximum, TierCps = 500, MaxCps = 120 };
        Assert.Equal(120, s.ResolveTargetCps());
    }

    [Fact]
    public void Custom_interval_in_microseconds_resolves_to_cps()
    {
        var s = new ClickSettings { Tier = SpeedTier.Custom, CustomMode = IntervalMode.Interval, CustomIntervalMicroseconds = 2_500, MaxCps = 1000 };
        Assert.Equal(400, s.ResolveTargetCps(), 6);
    }

    [Fact]
    public void Hard_cap_applies_to_custom_values()
    {
        var s = new ClickSettings { Tier = SpeedTier.Custom, CustomCps = 1e9, MaxCps = 1e9 };
        Assert.Equal(SpeedTiers.HardMaxCps, s.ResolveTargetCps());
    }

    [Fact]
    public void Normalize_repairs_invalid_values()
    {
        var s = new ClickSettings
        {
            Tier = (SpeedTier)99,
            TierCps = double.NaN,
            MaxCps = -5,
            JitterPercent = 300,
            HoldDurationMs = -1,
            ClickLimit = 0,
            CustomIntervalMicroseconds = 5,
            StartDelaySeconds = double.PositiveInfinity,
        };
        s.Normalize();
        Assert.Equal(SpeedTier.Normal, s.Tier);
        Assert.Equal(10, s.TierCps);
        Assert.Equal(1, s.MaxCps);
        Assert.Equal(50, s.JitterPercent);
        Assert.Equal(0, s.HoldDurationMs);
        Assert.Equal(1, s.ClickLimit);
        Assert.Equal(1000, s.CustomIntervalMicroseconds);
        Assert.Equal(0, s.StartDelaySeconds);
    }

    [Fact]
    public void Run_options_reflect_settings()
    {
        var click = new ClickSettings
        {
            Tier = SpeedTier.Ultra, TierCps = 80, RandomizeInterval = true, JitterPercent = 20, HoldDurationMs = 3,
            ClickLimitEnabled = true, ClickLimit = 77, TimeLimitEnabled = false, StartDelaySeconds = 2,
        };
        var perf = new PerformanceSettings { Precision = PrecisionMode.Precise, CpuThresholdPercent = 80 };
        var o = EngineRunOptions.From(click, perf);
        Assert.Equal(80, o.TargetCps);
        Assert.Equal(0.2, o.JitterFraction, 6);
        Assert.Equal(TimeSpan.FromMilliseconds(3), o.HoldDuration);
        Assert.Equal(77, o.ClickLimit);
        Assert.Equal(TimeSpan.Zero, o.TimeLimit);
        Assert.Equal(TimeSpan.FromSeconds(2), o.StartDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(1), o.SpinThreshold);
        Assert.Equal(0.8, o.CpuThreshold, 6);
        Assert.Equal(TimeSpan.Zero, EngineRunOptions.From(click, perf, ignoreStartDelay: true).StartDelay);
    }

    [Fact]
    public void Scaled_client_point_follows_window_size()
    {
        var t = new TargetSettings { ClientX = 100, ClientY = 50, ReferenceWidth = 400, ReferenceHeight = 200, ScaleWithWindowSize = true };
        Assert.Equal(new Abstractions.PixelPoint(200, 100), t.ResolveClientPoint(800, 400));
        t.ScaleWithWindowSize = false;
        Assert.Equal(new Abstractions.PixelPoint(100, 50), t.ResolveClientPoint(800, 400));
    }
}
