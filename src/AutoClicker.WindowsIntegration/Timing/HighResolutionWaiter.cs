using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AutoClicker.Core.Abstractions;
using Microsoft.Win32.SafeHandles;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Timing;

/// <summary>
/// Waits with a high-resolution waitable timer (Windows 10 1803+, ~0.5 ms granularity, no global timer-resolution change)
/// and optionally busy-waits the final <c>spinThreshold</c> for sub-millisecond precision.
/// Falls back to a normal waitable timer plus <c>timeBeginPeriod(1)</c> on older systems.
/// With a spin threshold the margin adapts: if the timer keeps waking up later than the margin allows
/// (system timer jitter varies with load and other programs), the margin grows up to <see cref="MaxAdaptiveSpin"/>.
/// The wait is always cancellable through the token.
/// </summary>
public sealed unsafe class HighResolutionWaiter : IIntervalWaiter
{
    private readonly TimerWaitHandle _timer;
    private static readonly TimeSpan MaxAdaptiveSpin = TimeSpan.FromMilliseconds(1);
    private readonly long _spinTicks;
    private readonly long _maxSpinTicks;
    private double _oversleepEma; // ticks the timer woke up after its due time
    private readonly bool _usesTimePeriod;
    private WaitHandle[]? _handles;
    private CancellationToken _cachedToken;

    public HighResolutionWaiter(TimeSpan spinThreshold)
    {
        _spinTicks = (long)(spinThreshold.TotalSeconds * Stopwatch.Frequency);
        _maxSpinTicks = Math.Max(_spinTicks, (long)(MaxAdaptiveSpin.TotalSeconds * Stopwatch.Frequency));
        var handle = CreateWaitableTimerEx(0, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        if (handle == 0)
        {
            handle = CreateWaitableTimerEx(0, null, 0, TIMER_ALL_ACCESS);
            if (handle == 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateWaitableTimerEx failed.");
            timeBeginPeriod(1);
            _usesTimePeriod = true;
        }

        IsHighResolution = !_usesTimePeriod;
        _timer = new TimerWaitHandle(handle);
    }

    public bool IsHighResolution { get; }

    /// <summary>The spin margin currently in use (configured threshold, widened when the timer oversleeps).</summary>
    public TimeSpan EffectiveSpin => TimeSpan.FromSeconds((double)EffectiveSpinTicks / Stopwatch.Frequency);

    private long EffectiveSpinTicks => _spinTicks == 0
        ? 0
        : Math.Min(_maxSpinTicks, Math.Max(_spinTicks, (long)(_oversleepEma * 1.5)));

    public bool WaitUntil(long deadline, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (cancellationToken.IsCancellationRequested) return false;
            var remaining = deadline - Stopwatch.GetTimestamp();
            if (remaining <= 0) return true;

            var spinTicks = EffectiveSpinTicks;
            if (remaining > spinTicks)
            {
                var sleepTicks = remaining - spinTicks;
                var wakeDue = Stopwatch.GetTimestamp() + sleepTicks;
                long due = -Math.Max(1, sleepTicks * 10_000_000 / Stopwatch.Frequency); // negative = relative, 100 ns units
                if (!SetWaitableTimerEx(_timer.Handle, in due, 0, 0, 0, 0, 0))
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "SetWaitableTimerEx failed.");
                }

                if (WaitHandle.WaitAny(HandlesFor(cancellationToken)) == 1)
                {
                    CancelWaitableTimer(_timer.Handle);
                    return false;
                }

                if (_spinTicks > 0)
                {
                    var oversleep = Math.Max(0, Stopwatch.GetTimestamp() - wakeDue);
                    _oversleepEma += (oversleep - _oversleepEma) * 0.1;
                }
            }
            else
            {
                Thread.SpinWait(16);
            }
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        if (_usesTimePeriod) timeEndPeriod(1);
    }

    private WaitHandle[] HandlesFor(CancellationToken token)
    {
        if (_handles is null || !_cachedToken.Equals(token))
        {
            _handles = [_timer, token.WaitHandle];
            _cachedToken = token;
        }

        return _handles;
    }

    private sealed class TimerWaitHandle : WaitHandle
    {
        public TimerWaitHandle(nint handle)
        {
            Handle = handle;
            SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
        }

        public new nint Handle { get; }
    }
}

public sealed class HighResolutionWaiterFactory : IIntervalWaiterFactory
{
    public IIntervalWaiter Create(TimeSpan spinThreshold) => new HighResolutionWaiter(spinThreshold);
}
