namespace AutoClicker.Core.Abstractions;

/// <summary>Precise, cancellable waiting on the engine thread.</summary>
public interface IIntervalWaiter : IDisposable
{
    /// <summary>
    /// Blocks until <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/> reaches <paramref name="deadline"/>.
    /// Returns false when cancelled before the deadline.
    /// </summary>
    bool WaitUntil(long deadline, CancellationToken cancellationToken);
}

public interface IIntervalWaiterFactory
{
    /// <param name="spinThreshold">Final part of each wait that is busy-waited for precision. Zero disables spinning.</param>
    IIntervalWaiter Create(TimeSpan spinThreshold);
}

/// <summary>Source of system load samples for the load guard.</summary>
public interface ILoadSource
{
    LoadSample Sample();
}

/// <param name="SystemCpu">0..1 total CPU usage of the machine since the previous sample.</param>
/// <param name="ProcessCpu">0..1 CPU usage of this process relative to all cores.</param>
/// <param name="WorkingSetBytes">Working set of this process.</param>
public readonly record struct LoadSample(double SystemCpu, double ProcessCpu, long WorkingSetBytes);
