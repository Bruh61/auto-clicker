using AutoClicker.Core.Abstractions;

namespace AutoClicker.Core.Tests;

/// <summary>Scriptable provider recording every call.</summary>
internal sealed class FakeInputProvider : IInputProvider
{
    private int _clicks, _presses, _releases, _healthChecks;

    public string Name => "Fake";
    public string? LastError { get; set; }
    public Func<int, ClickStatus> ClickBehavior { get; set; } = _ => ClickStatus.Ok;
    public Func<InputHealth> Health { get; set; } = () => InputHealth.Healthy;
    public Action? OnPrepare { get; set; }
    public TimeSpan ClickDelay { get; set; }
    public bool Disposed { get; private set; }

    public int Clicks => Volatile.Read(ref _clicks);
    public int Presses => Volatile.Read(ref _presses);
    public int Releases => Volatile.Read(ref _releases);
    public int HealthChecks => Volatile.Read(ref _healthChecks);

    public void Prepare() => OnPrepare?.Invoke();

    public ClickStatus Click(MouseButton button)
    {
        var n = Interlocked.Increment(ref _clicks);
        if (ClickDelay > TimeSpan.Zero) Thread.Sleep(ClickDelay);
        return ClickBehavior(n);
    }

    public ClickStatus Press(MouseButton button)
    {
        Interlocked.Increment(ref _presses);
        return ClickStatus.Ok;
    }

    public ClickStatus Release(MouseButton button)
    {
        Interlocked.Increment(ref _releases);
        return ClickStatus.Ok;
    }

    public InputHealth CheckHealth()
    {
        Interlocked.Increment(ref _healthChecks);
        return Health();
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeLoadSource(Func<double> cpu) : ILoadSource
{
    public LoadSample Sample() => new(cpu(), 0, 0);
}
