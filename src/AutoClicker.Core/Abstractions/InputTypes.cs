namespace AutoClicker.Core.Abstractions;

public enum MouseButton
{
    Left,
    Right,
    Middle,
}

/// <summary>How clicks reach their target.</summary>
public enum InputMode
{
    /// <summary>Real system input (SendInput) at the system cursor. The real mouse is NOT independent.</summary>
    Global,

    /// <summary>Clicks are delivered to one selected window without moving the system cursor.</summary>
    Window,
}

/// <summary>Technique used by Window Mode to deliver a click.</summary>
public enum WindowDeliveryMethod
{
    /// <summary>Asynchronous mouse messages (PostMessage). Fastest, works with classic Win32 controls.</summary>
    PostMessage,

    /// <summary>Synchronous mouse messages (SendMessageTimeout). Waits until the target processed each message: natural back-pressure.</summary>
    SendMessage,

    /// <summary>UI Automation patterns (Invoke/Toggle/Select) on the element under the click point. Works for many standard UI frameworks, no coordinates involved.</summary>
    UiAutomation,

    /// <summary>
    /// Real mouse: the cursor is checked before every click and moved onto the click point inside the target window
    /// (follows moves and resizes), then the click is sent with SendInput. Works where window messages are ignored,
    /// but the user's mouse is not independent while clicking. Skips clicks while the point is covered or minimized.
    /// </summary>
    RealCursor,
}

/// <summary>Result of a single input operation.</summary>
public enum ClickStatus
{
    Ok,

    /// <summary>The input was deliberately not sent (e.g. cursor is over this application). Not counted, not an error.</summary>
    Skipped,

    /// <summary>The target cannot accept more input right now (message queue full, synchronous timeout).</summary>
    Backpressure,

    /// <summary>The target window no longer exists.</summary>
    TargetLost,

    /// <summary>Windows refused the input (e.g. UIPI: target runs elevated).</summary>
    AccessDenied,

    /// <summary>The fail-safe detected that the user moved the mouse.</summary>
    UserAborted,

    /// <summary>Any other failure.</summary>
    Failed,
}

/// <summary>Health of the target as seen by the watchdog.</summary>
public enum InputHealth
{
    Healthy,
    Unresponsive,
    TargetLost,
}

/// <summary>A point in physical screen or client pixels.</summary>
public readonly record struct PixelPoint(int X, int Y)
{
    public override string ToString() => $"{X}, {Y}";
}
