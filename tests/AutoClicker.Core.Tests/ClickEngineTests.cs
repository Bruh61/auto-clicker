using System.Diagnostics;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Engine;

namespace AutoClicker.Core.Tests;

/// <summary>Real-time tests of the engine thread. Tolerances are generous because CI machines are noisy.</summary>
public class ClickEngineTests
{
    private static ClickEngine NewEngine(ILoadSource? load = null) => new(new SleepSpinWaiterFactory(), load);

    private static EngineRunOptions Options(double cps, Func<EngineRunOptions, EngineRunOptions>? configure = null)
    {
        var o = new EngineRunOptions
        {
            TargetCps = cps,
            LoadProtectionEnabled = false,
            WatchdogInterval = TimeSpan.FromMilliseconds(30),
        };
        return configure is null ? o : configure(o);
    }

    private static async Task<EngineSnapshot> WaitForIdle(ClickEngine engine, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (engine.IsActive)
        {
            if (sw.Elapsed > timeout) throw new TimeoutException("Engine did not stop in time.");
            await Task.Delay(10);
        }

        return engine.GetSnapshot();
    }

    [Theory]
    [InlineData(20)]
    [InlineData(100)]
    [InlineData(400)]
    public async Task Achieves_target_rate(double cps)
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider();
        Assert.True(engine.Start(provider, Options(cps)));
        await Task.Delay(1000);
        await engine.StopAsync();

        var snapshot = engine.GetSnapshot();
        var measured = snapshot.TotalClicks / snapshot.Elapsed.TotalSeconds;
        Assert.InRange(measured, cps * 0.85, cps * 1.05);
        Assert.Equal(StopReason.User, snapshot.LastStopReason);
        Assert.True(provider.Disposed);
    }

    [Fact]
    public async Task Click_limit_stops_exactly()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider();
        engine.Start(provider, Options(500, o => o with { ClickLimit = 137 }));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(137, s.TotalClicks);
        Assert.Equal(137, provider.Clicks);
        Assert.Equal(StopReason.ClickLimitReached, s.LastStopReason);
    }

    [Fact]
    public async Task Time_limit_stops_on_time()
    {
        using var engine = NewEngine();
        engine.Start(new FakeInputProvider(), Options(50, o => o with { TimeLimit = TimeSpan.FromMilliseconds(400) }));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(StopReason.TimeLimitReached, s.LastStopReason);
        Assert.InRange(s.Elapsed.TotalMilliseconds, 380, 600);
        Assert.InRange(s.TotalClicks, 15, 23);
    }

    [Fact]
    public async Task Stop_is_fast_even_with_long_interval()
    {
        using var engine = NewEngine();
        engine.Start(new FakeInputProvider(), Options(0.2)); // one click every 5 s
        await Task.Delay(100);
        var sw = Stopwatch.StartNew();
        await engine.StopAsync();
        Assert.True(sw.ElapsedMilliseconds < 300, $"stop took {sw.ElapsedMilliseconds} ms");
        Assert.Equal(1, engine.GetSnapshot().TotalClicks); // first click is immediate
    }

    [Fact]
    public async Task Stop_during_hold_always_releases_button()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider();
        // 1 CPS with a 600 ms hold: stopping during the hold must still release.
        engine.Start(provider, Options(1, o => o with { HoldDuration = TimeSpan.FromMilliseconds(600) }));
        await Task.Delay(150);
        Assert.Equal(1, provider.Presses);
        await engine.StopAsync();
        Assert.Equal(provider.Presses, provider.Releases);
    }

    [Fact]
    public async Task Hold_duration_is_applied_between_press_and_release()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider();
        engine.Start(provider, Options(20, o => o with { HoldDuration = TimeSpan.FromMilliseconds(5), ClickLimit = 10 }));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(10, s.TotalClicks);
        Assert.Equal(10, provider.Presses);
        Assert.Equal(10, provider.Releases);
        Assert.Equal(0, provider.Clicks);
    }

    [Fact]
    public async Task Second_start_is_refused_while_running()
    {
        using var engine = NewEngine();
        Assert.True(engine.Start(new FakeInputProvider(), Options(10)));
        var second = new FakeInputProvider();
        Assert.False(engine.Start(second, Options(10)));
        Assert.False(second.Disposed); // not owned
        await engine.StopAsync();
        Assert.False(engine.IsActive);
        Assert.True(engine.Start(new FakeInputProvider(), Options(10)));
        await engine.StopAsync();
    }

    [Fact]
    public async Task Consecutive_failures_stop_the_engine()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider { ClickBehavior = _ => ClickStatus.Failed, LastError = "boom" };
        engine.Start(provider, Options(500, o => o with { MaxConsecutiveErrors = 5 }));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(StopReason.TooManyErrors, s.LastStopReason);
        Assert.Equal(5, s.FailedClicks);
        Assert.Equal(0, s.TotalClicks);
        Assert.Equal("boom", s.LastStopDetail);
    }

    [Fact]
    public async Task Exception_in_provider_faults_safely()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider { ClickBehavior = n => n == 3 ? throw new InvalidOperationException("kaputt") : ClickStatus.Ok };
        engine.Start(provider, Options(200));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(StopReason.Fault, s.LastStopReason);
        Assert.Equal(2, s.TotalClicks);
        Assert.Equal(EngineState.Idle, s.State);
        Assert.True(provider.Disposed);
    }

    [Fact]
    public async Task Preparation_failure_is_reported()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider { OnPrepare = () => throw new InputPreparationException("no window") };
        engine.Start(provider, Options(10));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(StopReason.PreparationFailed, s.LastStopReason);
        Assert.Equal("no window", s.LastStopDetail);
        Assert.Equal(0, provider.Clicks);
    }

    [Theory]
    [InlineData(ClickStatus.TargetLost, StopReason.TargetLost)]
    [InlineData(ClickStatus.AccessDenied, StopReason.AccessDenied)]
    [InlineData(ClickStatus.UserAborted, StopReason.FailSafe)]
    public async Task Fatal_click_status_stops_immediately(ClickStatus status, StopReason expected)
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider { ClickBehavior = n => n >= 4 ? status : ClickStatus.Ok };
        engine.Start(provider, Options(300));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(expected, s.LastStopReason);
        Assert.Equal(3, s.TotalClicks);
        Assert.Equal(4, provider.Clicks);
    }

    [Fact]
    public async Task Skipped_clicks_are_not_counted()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider { ClickBehavior = n => n % 2 == 0 ? ClickStatus.Skipped : ClickStatus.Ok };
        engine.Start(provider, Options(200, o => o with { ClickLimit = 10 }));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(10, s.TotalClicks);
        Assert.InRange(s.SkippedClicks, 9, 10);
        Assert.Equal(0, s.FailedClicks);
    }

    [Fact]
    public async Task Target_lost_detected_by_watchdog_stops()
    {
        using var engine = NewEngine();
        var lost = false;
        var provider = new FakeInputProvider { Health = () => Volatile.Read(ref lost) ? InputHealth.TargetLost : InputHealth.Healthy };
        engine.Start(provider, Options(20));
        await Task.Delay(100);
        Volatile.Write(ref lost, true);
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(2));
        Assert.Equal(StopReason.TargetLost, s.LastStopReason);
    }

    [Fact]
    public async Task Unresponsive_target_pauses_and_resumes()
    {
        using var engine = NewEngine();
        var hung = false;
        var provider = new FakeInputProvider { Health = () => Volatile.Read(ref hung) ? InputHealth.Unresponsive : InputHealth.Healthy };
        engine.Start(provider, Options(200, o => o with { UnresponsiveStopAfter = TimeSpan.FromSeconds(10) }));
        await Task.Delay(100);

        Volatile.Write(ref hung, true);
        await Task.Delay(150);
        var paused = engine.GetSnapshot();
        Assert.Equal(EngineState.Paused, paused.State);
        Assert.Equal(PauseReason.TargetUnresponsive, paused.PauseReason);
        var clicksWhilePaused = provider.Clicks;
        await Task.Delay(200);
        Assert.InRange(provider.Clicks - clicksWhilePaused, 0, 1);

        Volatile.Write(ref hung, false);
        await Task.Delay(200);
        Assert.Equal(EngineState.Running, engine.GetSnapshot().State);
        Assert.True(provider.Clicks > clicksWhilePaused + 10);
        await engine.StopAsync();
    }

    [Fact]
    public async Task Unresponsive_target_stops_after_timeout()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider { Health = () => InputHealth.Unresponsive };
        engine.Start(provider, Options(50, o => o with { UnresponsiveStopAfter = TimeSpan.FromMilliseconds(200) }));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(3));
        Assert.Equal(StopReason.TargetUnresponsive, s.LastStopReason);
    }

    [Fact]
    public async Task Backpressure_pauses_without_counting_errors_and_eventually_stops()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider { ClickBehavior = n => n > 5 ? ClickStatus.Backpressure : ClickStatus.Ok };
        engine.Start(provider, Options(500, o => o with { UnresponsiveStopAfter = TimeSpan.FromMilliseconds(400) }));
        await Task.Delay(150);
        var mid = engine.GetSnapshot();
        Assert.Equal(PauseReason.Backpressure, mid.PauseReason);
        Assert.Equal(0, mid.FailedClicks);
        // Back-off: far fewer attempts than 500/s.
        Assert.True(provider.Clicks < 30, $"attempts {provider.Clicks}");

        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(3));
        Assert.Equal(StopReason.TargetUnresponsive, s.LastStopReason);
        Assert.Equal(5, s.TotalClicks);
    }

    [Fact]
    public async Task Load_guard_throttles_and_pauses_under_overload()
    {
        using var engine = NewEngine(new FakeLoadSource(() => 1.0));
        var provider = new FakeInputProvider();
        engine.Start(provider, Options(200, o => o with { LoadProtectionEnabled = true, CpuThreshold = 0.9 }));
        await Task.Delay(150);
        var throttled = engine.GetSnapshot();
        Assert.True(throttled.ThrottleFactor < 1);
        Assert.True(throttled.EffectiveTargetCps < 200);

        var sw = Stopwatch.StartNew();
        while (engine.GetSnapshot().State != EngineState.Paused && sw.Elapsed < TimeSpan.FromSeconds(3)) await Task.Delay(20);
        var paused = engine.GetSnapshot();
        Assert.Equal(EngineState.Paused, paused.State);
        Assert.Equal(PauseReason.SystemOverload, paused.PauseReason);
        await engine.StopAsync();
    }

    [Fact]
    public async Task Stalled_input_call_is_detected()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider { ClickBehavior = n => n == 2 ? Block() : ClickStatus.Ok };
        engine.Start(provider, Options(50, o => o with { StallTimeout = TimeSpan.FromMilliseconds(200) }));
        var s = await WaitForIdle(engine, TimeSpan.FromSeconds(5));
        Assert.Equal(StopReason.EngineStalled, s.LastStopReason);

        static ClickStatus Block()
        {
            Thread.Sleep(700);
            return ClickStatus.Ok;
        }
    }

    [Fact]
    public async Task Countdown_delays_first_click()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider();
        engine.Start(provider, Options(100, o => o with { StartDelay = TimeSpan.FromMilliseconds(300) }));
        await Task.Delay(100);
        var s = engine.GetSnapshot();
        Assert.Equal(EngineState.Countdown, s.State);
        Assert.InRange(s.CountdownRemaining.TotalMilliseconds, 50, 300);
        Assert.Equal(0, provider.Clicks);
        await Task.Delay(400);
        Assert.Equal(EngineState.Running, engine.GetSnapshot().State);
        Assert.True(provider.Clicks > 0);
        await engine.StopAsync();
    }

    [Fact]
    public async Task Stop_during_countdown_never_clicks()
    {
        using var engine = NewEngine();
        var provider = new FakeInputProvider();
        engine.Start(provider, Options(100, o => o with { StartDelay = TimeSpan.FromSeconds(5) }));
        await Task.Delay(50);
        await engine.StopAsync(StopReason.Hotkey);
        Assert.Equal(0, provider.Clicks);
        Assert.Equal(StopReason.Hotkey, engine.GetSnapshot().LastStopReason);
    }

    [Fact]
    public async Task State_events_report_full_lifecycle()
    {
        using var engine = NewEngine();
        var states = new List<EngineState>();
        StopReason? finalReason = null;
        engine.StateChanged += (_, e) =>
        {
            lock (states) states.Add(e.State);
            if (e.State == EngineState.Idle) finalReason = e.StopReason;
        };
        engine.Start(new FakeInputProvider(), Options(100, o => o with { ClickLimit = 5 }));
        await WaitForIdle(engine, TimeSpan.FromSeconds(3));
        lock (states)
        {
            Assert.Equal([EngineState.Running, EngineState.Stopping, EngineState.Idle], states);
        }

        Assert.Equal(StopReason.ClickLimitReached, finalReason);
    }

    [Fact]
    public async Task Repeated_start_stop_cycles_leave_no_threads_behind()
    {
        using var engine = NewEngine();
        var before = Process.GetCurrentProcess().Threads.Count;
        for (var i = 0; i < 50; i++)
        {
            Assert.True(engine.Start(new FakeInputProvider(), Options(500)));
            await Task.Delay(5);
            await engine.StopAsync();
        }

        await Task.Delay(200);
        var after = Process.GetCurrentProcess().Threads.Count;
        Assert.True(after - before < 5, $"threads before {before}, after {after}");
    }
}
