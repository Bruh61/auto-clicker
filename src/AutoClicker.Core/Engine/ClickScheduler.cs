namespace AutoClicker.Core.Engine;

/// <summary>
/// Pure timing logic of the engine (no threads, no clock): decides when the next click is due.
/// <list type="bullet">
/// <item>Keeps the average rate exact by scheduling on an absolute timeline (no drift).</item>
/// <item>Never bursts: if the engine fell behind by more than a small window, the timeline is re-anchored instead of catching up.</item>
/// <item>Applies jitter (mean-preserving), a throttle factor from the load guard and tracks the cost of the input path.</item>
/// </list>
/// All times are <see cref="System.Diagnostics.Stopwatch"/> ticks.
/// </summary>
public sealed class ClickScheduler
{
    private readonly long _frequency;
    private readonly double _jitter;
    private readonly Random _random;
    private readonly long _maxLagTicks;
    private long _nextDue;
    private double _costEma = -1;

    public ClickScheduler(double targetCps, double jitterFraction, long frequency, Random random)
    {
        if (!(targetCps > 0) || double.IsInfinity(targetCps)) throw new ArgumentOutOfRangeException(nameof(targetCps));
        _frequency = frequency;
        _jitter = Math.Clamp(jitterFraction, 0, 0.5);
        _random = random;
        TargetCps = targetCps;
        BaseIntervalTicks = Math.Max(1, (long)Math.Round(frequency / targetCps));
        // Allow catching up to 2 intervals of lateness (keeps the average exact) but never more than 50 ms worth.
        _maxLagTicks = Math.Max(1, Math.Min(2 * BaseIntervalTicks, frequency / 20));
    }

    public double TargetCps { get; }

    public long BaseIntervalTicks { get; }

    /// <summary>1 = full speed. Values below 1 stretch every interval (set by the load guard). Clamped to [0.05, 1].</summary>
    public double ThrottleFactor
    {
        get => Volatile.Read(ref _throttle);
        set => Volatile.Write(ref _throttle, Math.Clamp(double.IsFinite(value) ? value : 1, 0.05, 1));
    }

    private double _throttle = 1;

    /// <summary>Times the timeline had to be re-anchored because the engine fell behind.</summary>
    public long MissedSlots { get; private set; }

    /// <summary>True when the input call itself takes longer than the configured interval.</summary>
    public bool InputLimited { get; private set; }

    public double AverageCostTicks => Math.Max(0, _costEma);

    /// <summary>Current interval including throttle (without jitter).</summary>
    public long EffectiveIntervalTicks => Math.Max(1, (long)(BaseIntervalTicks / ThrottleFactor));

    public double EffectiveCps => _frequency / (double)EffectiveIntervalTicks;

    /// <summary>Starts (or re-anchors after a pause) the timeline: first click is due immediately.</summary>
    public long Start(long now)
    {
        _nextDue = now;
        return _nextDue;
    }

    /// <summary>Call after each click. Returns the deadline of the next click.</summary>
    /// <param name="now">Timestamp after the click finished.</param>
    /// <param name="clickCostTicks">How long the input call took.</param>
    public long ScheduleNext(long now, long clickCostTicks)
    {
        _costEma = _costEma < 0 ? clickCostTicks : _costEma * 0.9 + clickCostTicks * 0.1;

        var interval = EffectiveIntervalTicks;
        InputLimited = _costEma > interval * 0.95;

        if (_jitter > 0)
        {
            var factor = 1 + (_random.NextDouble() * 2 - 1) * _jitter;
            interval = Math.Max(1, (long)(interval * factor));
        }

        _nextDue += interval;

        var lag = now - _nextDue;
        if (lag > _maxLagTicks)
        {
            // Fell behind (slow input path, system stall, debugger...). Do NOT fire a burst of catch-up clicks.
            MissedSlots += lag / Math.Max(1, interval);
            _nextDue = now;
        }

        return _nextDue;
    }
}
