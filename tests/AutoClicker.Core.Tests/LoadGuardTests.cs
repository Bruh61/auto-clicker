using AutoClicker.Core.Engine;

namespace AutoClicker.Core.Tests;

public class LoadGuardTests
{
    [Fact]
    public void Throttles_under_load_and_recovers()
    {
        var g = new LoadGuard(0.9);
        g.Update(0.5);
        Assert.Equal(1, g.ThrottleFactor);

        g.Update(0.95);
        Assert.True(g.ThrottleFactor < 1);
        var low = g.ThrottleFactor;

        for (var i = 0; i < 30; i++) g.Update(0.3);
        Assert.True(g.ThrottleFactor > low);
        Assert.Equal(1, g.ThrottleFactor);
    }

    [Fact]
    public void Hysteresis_keeps_throttle_between_thresholds()
    {
        var g = new LoadGuard(0.9);
        g.Update(0.99);
        var t = g.ThrottleFactor;
        g.Update(0.85); // below threshold but within the 10 % hysteresis band
        Assert.Equal(t, g.ThrottleFactor);
    }

    [Fact]
    public void Requests_pause_when_overloaded_at_minimum_and_clears_it()
    {
        var g = new LoadGuard(0.9, overloadSamplesBeforePause: 3);
        for (var i = 0; i < 20 && !g.PauseRequested; i++) g.Update(1.0);
        Assert.True(g.PauseRequested);
        Assert.Equal(LoadGuard.MinThrottle, g.ThrottleFactor, 6);

        g.Update(0.2);
        Assert.False(g.PauseRequested);
    }

    [Fact]
    public void Ignores_invalid_samples()
    {
        var g = new LoadGuard(0.9);
        g.Update(double.NaN);
        Assert.Equal(1, g.ThrottleFactor);
    }
}
