using AutoClicker.Core.Engine;

namespace AutoClicker.Core.Tests;

public class ClickSchedulerTests
{
    private const long F = 10_000_000; // 100 ns ticks

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    [InlineData(500)]
    public void Steady_schedule_has_exact_interval_without_drift(double cps)
    {
        var s = new ClickScheduler(cps, 0, F, new Random(1));
        var due = s.Start(0);
        for (var i = 0; i < 1000; i++)
        {
            due = s.ScheduleNext(due + 10, 5); // click finished shortly after its deadline
        }

        Assert.Equal(1000 * (long)Math.Round(F / cps), due);
        Assert.Equal(0, s.MissedSlots);
    }

    [Fact]
    public void Small_lateness_is_caught_up_to_keep_average_rate()
    {
        var s = new ClickScheduler(100, 0, F, new Random(1)); // 100_000 ticks interval
        s.Start(0);
        var due = s.ScheduleNext(150_000, 0); // 1.5 intervals late: within the 2-interval window
        Assert.Equal(100_000, due); // due in the past -> fires immediately, timeline kept
        Assert.Equal(0, s.MissedSlots);
    }

    [Fact]
    public void Large_stall_re_anchors_instead_of_bursting()
    {
        var s = new ClickScheduler(500, 0, F, new Random(1)); // 20_000 ticks interval
        s.Start(0);
        var now = 10_000_000L; // stalled for one second
        var due = s.ScheduleNext(now, 0);
        Assert.Equal(now, due);
        Assert.True(s.MissedSlots > 400);

        // Afterwards the regular cadence continues from "now" - no catch-up burst.
        var next = s.ScheduleNext(now + 1, 0);
        Assert.Equal(now + 20_000, next);
    }

    [Fact]
    public void Jitter_stays_within_bounds_and_preserves_mean()
    {
        var s = new ClickScheduler(100, 0.3, F, new Random(42));
        var due = s.Start(0);
        long min = long.MaxValue, max = 0;
        const int n = 20_000;
        for (var i = 0; i < n; i++)
        {
            var next = s.ScheduleNext(due, 0);
            var interval = next - due;
            min = Math.Min(min, interval);
            max = Math.Max(max, interval);
            due = next;
        }

        Assert.True(min >= 70_000 - 1, $"min {min}");
        Assert.True(max <= 130_000 + 1, $"max {max}");
        var mean = due / (double)n;
        Assert.InRange(mean, 99_000, 101_000);
        Assert.True(max - min > 40_000, "jitter should actually vary the interval");
    }

    [Fact]
    public void Throttle_stretches_interval()
    {
        var s = new ClickScheduler(100, 0, F, new Random(1));
        s.ThrottleFactor = 0.5;
        var due = s.Start(0);
        due = s.ScheduleNext(due, 0);
        Assert.Equal(200_000, due);
        Assert.Equal(50, s.EffectiveCps, 3);
    }

    [Fact]
    public void Throttle_is_clamped()
    {
        var s = new ClickScheduler(100, 0, F, new Random(1));
        s.ThrottleFactor = 0;
        Assert.Equal(0.05, s.ThrottleFactor);
        s.ThrottleFactor = double.NaN;
        Assert.Equal(1, s.ThrottleFactor);
        s.ThrottleFactor = 5;
        Assert.Equal(1, s.ThrottleFactor);
    }

    [Fact]
    public void Input_limited_is_reported_when_click_cost_exceeds_interval()
    {
        var s = new ClickScheduler(1000, 0, F, new Random(1)); // 10_000 ticks
        var due = s.Start(0);
        for (var i = 0; i < 50; i++) due = s.ScheduleNext(due + 20_000, 20_000);
        Assert.True(s.InputLimited);

        var fast = new ClickScheduler(10, 0, F, new Random(1));
        due = fast.Start(0);
        for (var i = 0; i < 50; i++) due = fast.ScheduleNext(due + 10, 10);
        Assert.False(fast.InputLimited);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Invalid_rate_is_rejected(double cps)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new ClickScheduler(cps, 0, F, new Random()));
}
