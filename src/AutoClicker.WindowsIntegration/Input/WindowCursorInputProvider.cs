using System.Runtime.InteropServices;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.WindowsIntegration.Windows;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Input;

/// <summary>
/// Window Mode with the real mouse: before every click the click point (client coordinates of the target window,
/// optionally scaled with its size) is converted to screen coordinates. If the cursor is not exactly there it is moved
/// there; then the click is sent with <c>SendInput</c> like a physical click.
/// <para>
/// The point follows the window when it is moved or resized. A click is skipped (not sent elsewhere) while the window
/// is minimized, the point lies outside its client area, or another window covers the point. The user's mouse is NOT
/// independent while the engine runs: every click puts the cursor back.
/// </para>
/// </summary>
public sealed class WindowCursorInputProvider : IInputProvider
{
    private readonly nint _root;
    private readonly TargetSettings _target;

    public WindowCursorInputProvider(nint rootWindow, TargetSettings target)
    {
        _root = rootWindow;
        _target = target.Clone();
    }

    public string Name => "SendInput (Fenster)";

    public string? LastError { get; private set; }

    /// <summary>Screen position (physical pixels) of the last click attempt, for diagnostics and tests.</summary>
    public PixelPoint? LastScreenPoint { get; private set; }

    /// <summary>True when the last click had to move the cursor back onto the click point.</summary>
    public bool LastClickMovedCursor { get; private set; }

    public void Prepare()
    {
        if (!WindowManager.IsAlive(_root)) throw new InputPreparationException("The target window no longer exists.");
    }

    public ClickStatus Click(MouseButton button)
    {
        var status = PlaceCursor();
        if (status != ClickStatus.Ok) return status;
        var (down, up) = GlobalInputProvider.Flags(button);
        return Report(GlobalInputProvider.Send(down, up));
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

    public void Dispose()
    {
    }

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

        GetCursorPos(out var current);
        if (current.X != screen.X || current.Y != screen.Y)
        {
            if (!SetCursorPos(screen.X, screen.Y))
            {
                LastError = $"SetCursorPos failed ({Marshal.GetLastPInvokeError()}).";
                return ClickStatus.Failed;
            }

            LastClickMovedCursor = true;
        }

        return ClickStatus.Ok;
    }

    private ClickStatus Report((ClickStatus Status, string? Error) result)
    {
        if (result.Error is not null) LastError = result.Error;
        return result.Status;
    }
}
