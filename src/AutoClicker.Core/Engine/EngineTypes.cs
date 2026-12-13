using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;

namespace AutoClicker.Core.Engine;

public enum EngineState
{
    Idle,
    Countdown,
    Running,
    Paused,
    Stopping,
}

public enum PauseReason
{
    None,
    TargetUnresponsive,
    SystemOverload,
    Backpressure,
}

public enum StopReason
{
    None,
    User,
    Hotkey,
    EmergencyStop,
    ClickLimitReached,
    TimeLimitReached,
    TargetLost,
    TargetUnresponsive,
    AccessDenied,
    FailSafe,
    TooManyErrors,
    PreparationFailed,
    EngineStalled,
    Fault,
    ApplicationExit,
}

/// <summary>Immutable parameters of one engine run.</summary>
public sealed record EngineRunOptions
{
    public required double TargetCps { get; init; }
    public MouseButton Button { get; init; } = MouseButton.Left;

    /// <summary>0..0.5 – maximum relative deviation of each interval.</summary>
    public double JitterFraction { get; init; }

    public TimeSpan HoldDuration { get; init; } = TimeSpan.Zero;
    public long ClickLimit { get; init; }
    public TimeSpan TimeLimit { get; init; } = TimeSpan.Zero;
    public TimeSpan StartDelay { get; init; } = TimeSpan.Zero;
    public TimeSpan SpinThreshold { get; init; } = TimeSpan.FromMicroseconds(250);

    public bool LoadProtectionEnabled { get; init; } = true;
    public double CpuThreshold { get; init; } = 0.9;
    public bool PauseOnUnresponsive { get; init; } = true;
    public TimeSpan UnresponsiveStopAfter { get; init; } = TimeSpan.FromSeconds(10);
    public int MaxConsecutiveErrors { get; init; } = 25;

    /// <summary>Watchdog period. Lower = faster reaction, slightly more overhead.</summary>
    public TimeSpan WatchdogInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>A running engine that makes no progress for this long is stopped.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public int? RandomSeed { get; init; }

    public static EngineRunOptions From(ClickSettings click, PerformanceSettings performance, bool ignoreStartDelay = false) => new()
    {
        TargetCps = click.ResolveTargetCps(),
        Button = click.Button,
        JitterFraction = click.RandomizeInterval ? click.JitterPercent / 100.0 : 0,
        HoldDuration = TimeSpan.FromMilliseconds(click.HoldDurationMs),
        ClickLimit = click.ClickLimitEnabled ? click.ClickLimit : 0,
        TimeLimit = click.TimeLimitEnabled ? TimeSpan.FromSeconds(click.TimeLimitSeconds) : TimeSpan.Zero,
        StartDelay = ignoreStartDelay ? TimeSpan.Zero : TimeSpan.FromSeconds(click.StartDelaySeconds),
        SpinThreshold = performance.SpinThreshold,
        LoadProtectionEnabled = performance.LoadProtectionEnabled,
        CpuThreshold = performance.CpuThresholdPercent / 100.0,
        PauseOnUnresponsive = performance.PauseOnUnresponsive,
        UnresponsiveStopAfter = TimeSpan.FromSeconds(performance.UnresponsiveStopSeconds),
        MaxConsecutiveErrors = performance.MaxConsecutiveErrors,
    };
}

/// <summary>Consistent-enough view of the engine for the UI (read lock-free).</summary>
public readonly record struct EngineSnapshot(
    EngineState State,
    PauseReason PauseReason,
    StopReason LastStopReason,
    string? LastStopDetail,
    long TotalClicks,
    long FailedClicks,
    long SkippedClicks,
    long MissedSlots,
    TimeSpan Elapsed,
    TimeSpan CountdownRemaining,
    double TargetCps,
    double EffectiveTargetCps,
    double ThrottleFactor,
    bool InputLimited,
    double AverageClickCostMicroseconds,
    string? ProviderName);

public sealed class EngineStateChangedEventArgs(EngineState state, PauseReason pauseReason, StopReason stopReason, string? detail) : EventArgs
{
    public EngineState State { get; } = state;
    public PauseReason PauseReason { get; } = pauseReason;
    public StopReason StopReason { get; } = stopReason;
    public string? Detail { get; } = detail;
}
