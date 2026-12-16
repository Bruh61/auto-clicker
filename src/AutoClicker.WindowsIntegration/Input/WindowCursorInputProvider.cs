using System.Diagnostics;
using System.Runtime.InteropServices;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.WindowsIntegration.Timing;
using AutoClicker.WindowsIntegration.Windows;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Input;

/// <summary>
/// Window Mode with the real mouse: before every click the click point (client coordinates of the target window,
/// optionally scaled with its size) is converted to screen coordinates. If the cursor is not exactly there it is moved
/// there; then the click is sent with <c>SendInput</c> like a physical click.
/// </para>
/// <para>
/// The input imitates a physical mouse: after the cursor is placed a move event goes through the input stream (so
/// applications that read the mouse directly see the hover), followed by a short settle time; a click is a press, a short hold and a release instead of
/// two events in the same instant, which some applications do not recognise as a click.
/// <para>
/// The point follows the window when it is moved or resized. A click is skipped (not sent elsewhere) while the window
/// is minimized, the point lies outside its client area, another window covers the point, or (with the color check)
/// the screen color at the point does not match the captured color. The user's mouse is NOT
/// independent while the engine runs: every click puts the cursor back.
/// </para>
/// </summary>
public sealed class WindowCursorInputProvider : IInputProvider
{
    /// <summary>Pause after moving the cursor, so the target processes the hover before the button goes down.</summary>
    public static readonly TimeSpan DefaultMoveSettle = TimeSpan.FromMilliseconds(20);

    /// <summary>How long the button stays down for a single click (the engine's hold duration applies when it is longer).</summary>
    public static readonly TimeSpan DefaultPressDuration = TimeSpan.FromMilliseconds(15);

    private readonly nint _root;
    private readonly TargetSettings _target;
    private readonly long _settleTicks;
    private readonly long _pressTicks;
    private readonly HighResolutionWaiter _waiter = new(TimeSpan.FromMicroseconds(250));

    public WindowCursorInputProvider(nint rootWindow, TargetSettings target, TimeSpan? moveSettle = null, TimeSpan? pressDuration = null)
    {
        _root = rootWindow;
        _target = target.Clone();
        _settleTicks = ToTicks(moveSettle ?? DefaultMoveSettle);
        _pressTicks = ToTicks(pressDuration ?? DefaultPressDuration);
    }

    public string Name => "SendInput (Fenster)";

    public string? LastError { get; private set; }

    /// <summary>Screen position (physical pixels) of the last click attempt, for diagnostics and tests.</summary>
    public PixelPoint? LastScreenPoint { get; private set; }

    /// <summary>True when the last click had to move the cursor back onto the click point.</summary>
    public bool LastClickMovedCursor { get; private set; }

    /// <summary>Screen color (0xRRGGBB) read at the click point by the last color check; null when none was read.</summary>
    public int? LastColor { get; private set; }

    public void Prepare()
    {
        if (!WindowManager.IsAlive(_root)) throw new InputPreparationException("The target window no longer exists.");
        if (_target.ColorCheckEnabled && _target.ColorCheckRgb is null)
        {
            throw new InputPreparationException("The color check is enabled but no color was captured yet.");
        }
    }

    public ClickStatus Click(MouseButton button)
    {
        var status = PlaceCursor();
        if (status != ClickStatus.Ok) return status;
        var (down, up) = GlobalInputProvider.Flags(button);
        status = Report(GlobalInputProvider.Send(down, 0));
        if (status != ClickStatus.Ok) return status;

        try
        {
            Wait(_pressTicks);
        }
        finally
        {
            status = Report(GlobalInputProvider.Send(up, 0)); // the button is always released
        }

        return status;
    }

    public ClickStatus Press(MouseButton button)
    {
        var status = PlaceCursor();
        if (status != ClickStatus.Ok) return status;
        return Report(GlobalInputProvider.Send(GlobalInputProvider.Flags(button).Down, 0));
    }

    public ClickStatus Release(MouseButton button) => Report(GlobalInputProvider.Send(GlobalInputProvider.Flags(button).Up, 0));

    public InputHealth CheckHealth() => WindowManager.ProbeResponsiveness(_root) switch
    {
        WindowResponsiveness.Closed => InputHealth.TargetLost,
        WindowResponsiveness.NotResponding => InputHealth.Unresponsive,
        _ => InputHealth.Healthy,
    };

    public void Dispose() => _waiter.Dispose();

    /// <summary>Checks that the cursor is on the click point inside the target window and moves it there if not.</summary>
    private ClickStatus PlaceCursor()
    {
        LastClickMovedCursor = false;
        if (!WindowManager.IsAlive(_root))
        {
            LastError = "The target window was closed.";
            return ClickStatus.TargetLost;
        }

        if (IsIconic(_root))
        {
            LastError = "The target window is minimized.";
            return ClickStatus.Skipped;
        }

        var (width, height) = WindowManager.GetClientSize(_root);
        var client = _target.ResolveClientPoint(width, height);
        if (client.X < 0 || client.Y < 0 || client.X >= width || client.Y >= height)
        {
            LastError = $"The click point {client} lies outside the client area ({width} × {height}).";
            return ClickStatus.Skipped;
        }

        if (WindowManager.ClientToScreenPoint(_root, client) is not { } screen)
        {
            LastError = "The click point could not be converted to screen coordinates.";
            return ClickStatus.Skipped;
        }

        LastScreenPoint = screen;
        if (WindowManager.GetRootWindowFromPoint(screen) != _root)
        {
            LastError = "Another window covers the click point.";
            return ClickStatus.Skipped;
        }

        if (_target.ColorCheckEnabled && _target.ColorCheckRgb is { } reference)
        {
            LastColor = ScreenPixel.Read(screen);
            if (LastColor is not { } actual)
            {
                LastError = "The screen color at the click point could not be read.";
                return ClickStatus.Skipped;
            }

            if (!ColorCheck.Matches(actual, reference, _target.ColorTolerance))
            {
                LastError = $"Color {ColorCheck.ToHex(actual)} does not match {ColorCheck.ToHex(reference)} (tolerance {_target.ColorTolerance}).";
                return ClickStatus.Skipped;
            }
        }

        GetCursorPos(out var current);
        if (current.X != screen.X || current.Y != screen.Y)
        {
            var moved = MoveCursor(screen);
            if (moved != ClickStatus.Ok) return moved;
            LastClickMovedCursor = true;
            Wait(_settleTicks);
        }

        return ClickStatus.Ok;
    }

    /// <summary>
    /// Puts the cursor exactly on the point with SetCursorPos (pixel-exact in every DPI awareness mode), then sends a
    /// zero-distance relative move through the input stream so applications that read the mouse directly also
    /// register movement at the new position.
    /// </summary>
    private ClickStatus MoveCursor(PixelPoint screen)
    {
        if (!SetCursorPos(screen.X, screen.Y))
        {
            LastError = $"SetCursorPos failed ({Marshal.GetLastPInvokeError()}).";
            return ClickStatus.Failed;
        }

        return Report(GlobalInputProvider.SendMove(0, 0, absolute: false));
    }

    private void Wait(long ticks)
    {
        if (ticks > 0) _waiter.WaitUntil(Stopwatch.GetTimestamp() + ticks, CancellationToken.None);
    }

    private static long ToTicks(TimeSpan duration) =>
        duration <= TimeSpan.Zero ? 0 : (long)(duration.TotalSeconds * Stopwatch.Frequency);

    private ClickStatus Report((ClickStatus Status, string? Error) result)
    {
        if (result.Error is not null) LastError = result.Error;
        return result.Status;
    }
}
