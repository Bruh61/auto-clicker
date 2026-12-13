using AutoClicker.Core.Engine;

namespace AutoClicker.Core.Tests;

public class CpsMeterTests
{
    private const long F = 1000; // ms ticks

    [Fact]
    public void Measures_rate_over_window()
    {
        var m = new CpsMeter(TimeSpan.FromSeconds(1), F);
        for (var t = 0; t <= 3000; t += 100)
        {
            m.Add(t, t / 10); // 100 clicks per second
        }

        Assert.Equal(100, m.Current, 1);
        Assert.Equal(100, m.Peak, 1);
    }

    [Fact]
    public void Resets_when_counter_restarts()
    {
        var m = new CpsMeter(TimeSpan.FromSeconds(1), F);
        m.Add(0, 0);
        m.Add(1000, 500);
        Assert.Equal(500, m.Current, 1);
        m.Add(1100, 0);
        Assert.Equal(0, m.Current);
        Assert.Equal(0, m.Peak);
    }

    [Fact]
    public void Reports_zero_when_idle()
    {
        var m = new CpsMeter(TimeSpan.FromSeconds(1), F);
        m.Add(0, 100);
        m.Add(500, 200);
        for (var t = 600; t <= 3000; t += 100) m.Add(t, 200);
        Assert.Equal(0, m.Current);
    }
}
