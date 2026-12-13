using System.Diagnostics;
using AutoClicker.Core.Abstractions;

namespace AutoClicker.Core.Engine;

/// <summary>
/// Portable waiter: coarse wait on the cancellation handle, then busy-wait for the final part.
/// Used where no high-resolution OS timer is available (tests, fallback).
/// </summary>
public sealed class SleepSpinWaiter(TimeSpan spinThreshold) : IIntervalWaiter
{
    // The default Windows timer tick is ~15.6 ms; anything below that has to be spun or yielded.
    private readonly long _spinTicks = Math.Max((long)(spinThreshold.TotalSeconds * Stopwatch.Frequency), Stopwatch.Frequency / 50);

    public bool WaitUntil(long deadline, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (cancellationToken.IsCancellationRequested) return false;
            var remaining = deadline - Stopwatch.GetTimestamp();
            if (remaining <= 0) return true;

            if (remaining > _spinTicks)
            {
                var ms = (int)((remaining - _spinTicks) * 1000 / Stopwatch.Frequency);
                if (ms > 0 && cancellationToken.WaitHandle.WaitOne(ms)) return false;
            }
            else if (remaining > Stopwatch.Frequency / 2000)
            {
                Thread.Yield();
            }
            else
            {
                Thread.SpinWait(20);
            }
        }
    }

    public void Dispose()
    {
    }
}

public sealed class SleepSpinWaiterFactory : IIntervalWaiterFactory
{
    public IIntervalWaiter Create(TimeSpan spinThreshold) => new SleepSpinWaiter(spinThreshold);
}
