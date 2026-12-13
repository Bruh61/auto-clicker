namespace AutoClicker.Core.Engine;

/// <summary>
/// Measures the real click rate from periodic samples of a monotonic click counter.
/// Single-threaded: call from one thread (e.g. the UI timer). The counter itself is read from the engine lock-free.
/// </summary>
public sealed class CpsMeter(TimeSpan window, long frequency)
{
    private readonly Queue<(long Timestamp, long Count)> _samples = new();
    private readonly long _windowTicks = (long)(window.TotalSeconds * frequency);

    private long _lastCount = -1;

    public double Current { get; private set; }

    public double Peak { get; private set; }

    public double Add(long timestamp, long totalCount)
    {
        if (totalCount < _lastCount)
        {
            Reset(); // counter restarted (new run)
        }

        _lastCount = totalCount;

        _samples.Enqueue((timestamp, totalCount));
        while (_samples.Count > 2 && timestamp - _samples.Peek().Timestamp > _windowTicks)
        {
            _samples.Dequeue();
        }

        var oldest = _samples.Peek();
        var dt = (timestamp - oldest.Timestamp) / (double)frequency;
        Current = dt > 0.05 ? (totalCount - oldest.Count) / dt : 0;
        Peak = Math.Max(Peak, Current);
        return Current;
    }

    public void Reset()
    {
        _samples.Clear();
        _lastCount = -1;
        Current = 0;
        Peak = 0;
    }
}
