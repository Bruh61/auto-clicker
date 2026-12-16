namespace AutoClicker.Core.Abstractions;

/// <summary>
/// Delivers mouse input to a target. One instance is owned by exactly one engine run.
/// <see cref="Prepare"/>, <see cref="Click"/>, <see cref="Press"/> and <see cref="Release"/> are called on the
/// engine thread only. <see cref="CheckHealth"/> is called from the watchdog and must be thread-safe and fast.
/// </summary>
public interface IInputProvider : IDisposable
{
    /// <summary>Short technical name for logging and UI ("SendInput", "PostMessage", ...).</summary>
    string Name { get; }

    /// <summary>Validates the target and caches whatever is needed. Throws <see cref="InputPreparationException"/> with a user-facing reason.</summary>
    void Prepare();

    /// <summary>Button down and up as fast as possible.</summary>
    ClickStatus Click(MouseButton button);

    ClickStatus Press(MouseButton button);

    ClickStatus Release(MouseButton button);

    InputHealth CheckHealth();

    /// <summary>Optional detail for the last non-OK status (for logging / UI).</summary>
    string? LastError { get; }
}

/// <summary>Thrown by <see cref="IInputProvider.Prepare"/> when the configuration cannot work.</summary>
public sealed class InputPreparationException(string message) : Exception(message);

/// <summary>
/// Optional for providers: a pause the engine inserts after a click (for example the wait time of a sequence step).
/// The engine waits cancellably and then re-anchors its timeline.
/// </summary>
public interface IStepDelaySource
{
    /// <summary>Returns the pause requested by the last click and clears it.</summary>
    TimeSpan TakePendingDelay();
}
