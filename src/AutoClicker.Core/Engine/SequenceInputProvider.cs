using AutoClicker.Core.Abstractions;

namespace AutoClicker.Core.Engine;

/// <summary>
/// Clicks several positions in order and then starts over. Each step has its own inner provider (same technique,
/// different position). A step is finished only when its click was carried out (<see cref="ClickStatus.Ok"/>); a
/// skipped click (covered, color does not match) repeats the same step, so a sequence can wait for something to
/// appear. After a finished step its pause is handed to the engine through <see cref="IStepDelaySource"/>.
/// </summary>
public sealed class SequenceInputProvider : IInputProvider, IStepDelaySource
{
    private readonly IReadOnlyList<(IInputProvider Provider, TimeSpan DelayAfter)> _steps;
    private int _index;
    private int _pressedIndex = -1;
    private long _pendingDelayTicks;

    public SequenceInputProvider(IReadOnlyList<(IInputProvider Provider, TimeSpan DelayAfter)> steps)
    {
        if (steps.Count == 0) throw new ArgumentException("A sequence needs at least one step.", nameof(steps));
        _steps = steps;
    }

    public string Name => $"{_steps[0].Provider.Name} · {_steps.Count}×";

    public string? LastError { get; private set; }

    public int StepCount => _steps.Count;

    /// <summary>Zero-based index of the step that is clicked next.</summary>
    public int CurrentStep => Volatile.Read(ref _index);

    public void Prepare()
    {
        foreach (var (provider, _) in _steps) provider.Prepare();
    }

    public ClickStatus Click(MouseButton button)
    {
        var index = CurrentStep;
        var provider = _steps[index].Provider;
        var status = provider.Click(button);
        LastError = provider.LastError;
        if (status == ClickStatus.Ok) Complete(index);
        return status;
    }

    public ClickStatus Press(MouseButton button)
    {
        var index = CurrentStep;
        var provider = _steps[index].Provider;
        var status = provider.Press(button);
        LastError = provider.LastError;
        if (status == ClickStatus.Ok) _pressedIndex = index;
        return status;
    }

    public ClickStatus Release(MouseButton button)
    {
        var index = _pressedIndex >= 0 ? _pressedIndex : CurrentStep;
        var provider = _steps[index].Provider;
        var status = provider.Release(button);
        LastError = provider.LastError;
        if (status == ClickStatus.Ok && _pressedIndex >= 0)
        {
            _pressedIndex = -1;
            Complete(index);
        }

        return status;
    }

    public InputHealth CheckHealth() => _steps[CurrentStep].Provider.CheckHealth();

    public TimeSpan TakePendingDelay() => TimeSpan.FromTicks(Interlocked.Exchange(ref _pendingDelayTicks, 0));

    public void Dispose()
    {
        foreach (var (provider, _) in _steps) provider.Dispose();
    }

    private void Complete(int index)
    {
        Interlocked.Exchange(ref _pendingDelayTicks, _steps[index].DelayAfter.Ticks);
        Volatile.Write(ref _index, (index + 1) % _steps.Count);
    }
}
