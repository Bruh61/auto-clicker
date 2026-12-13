using System.Diagnostics;
using System.Runtime.InteropServices;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.WindowsIntegration.Windows;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Input;

/// <summary>
/// Window Mode via window messages (WM_xBUTTONDOWN/UP). The system cursor is never touched, so the user keeps full
/// control of the real mouse. Messages go to the deepest child window under the click point.
/// <para>
/// Limitations (by design of Windows, not of this tool): applications that read the mouse through Raw Input,
/// DirectInput, GetCursorPos/GetAsyncKeyState or a game loop (most games, many DirectX/OpenGL/Chromium/Electron/UWP apps)
/// ignore or misinterpret such messages. Windows of elevated processes reject them (UIPI) unless this app is elevated too.
/// </para>
/// </summary>
public sealed class WindowMessageInputProvider : IInputProvider
{
    private static readonly long RefreshTicks = Stopwatch.Frequency / 5; // re-resolve geometry every 200 ms

    private readonly nint _root;
    private readonly TargetSettings _target;
    private readonly bool _synchronous;
    private readonly uint _sendTimeoutMs;

    private nint _child;
    private nint _lParam;
    private long _lastRefresh;

    public WindowMessageInputProvider(nint rootWindow, TargetSettings target, bool synchronous, uint sendTimeoutMs = 250)
    {
        _root = rootWindow;
        _target = target.Clone();
        _synchronous = synchronous;
        _sendTimeoutMs = sendTimeoutMs;
    }

    public string Name => _synchronous ? "SendMessage" : "PostMessage";

    public string? LastError { get; private set; }

    /// <summary>The window that currently receives the messages (for diagnostics/tests).</summary>
    public nint ReceivingWindow => _child;

    public PixelPoint ReceivingPoint => new((short)(_lParam & 0xFFFF), (short)((_lParam >> 16) & 0xFFFF));

    public void Prepare()
    {
        if (!WindowManager.IsAlive(_root)) throw new InputPreparationException("The target window no longer exists.");
        Refresh(force: true);
    }

    public ClickStatus Click(MouseButton button)
    {
        var (down, up, mk) = Messages(button);
        var refresh = RefreshIfDue();
        if (refresh != ClickStatus.Ok) return refresh;

        if (_target.SendMouseMove)
        {
            var move = Deliver(WM_MOUSEMOVE, 0);
            if (move != ClickStatus.Ok) return move;
        }

        var status = Deliver(down, mk);
        return status == ClickStatus.Ok ? Deliver(up, 0) : status;
    }

    public ClickStatus Press(MouseButton button)
    {
        var (down, _, mk) = Messages(button);
        var refresh = RefreshIfDue();
        if (refresh != ClickStatus.Ok) return refresh;
        if (_target.SendMouseMove)
        {
            var move = Deliver(WM_MOUSEMOVE, 0);
            if (move != ClickStatus.Ok) return move;
        }

        return Deliver(down, mk);
    }

    public ClickStatus Release(MouseButton button) => Deliver(Messages(button).Up, 0);

    public InputHealth CheckHealth() => WindowManager.ProbeResponsiveness(_root) switch
    {
        WindowResponsiveness.Closed => InputHealth.TargetLost,
        WindowResponsiveness.NotResponding => InputHealth.Unresponsive,
        _ => InputHealth.Healthy,
    };

    public void Dispose()
    {
    }

    private ClickStatus RefreshIfDue()
    {
        if (Stopwatch.GetTimestamp() - _lastRefresh < RefreshTicks) return ClickStatus.Ok;
        if (!WindowManager.IsAlive(_root))
        {
            LastError = "The target window was closed.";
            return ClickStatus.TargetLost;
        }

        Refresh(force: false);
        return ClickStatus.Ok;
    }

    private void Refresh(bool force)
    {
        var (width, height) = WindowManager.GetClientSize(_root);
        var point = _target.ResolveClientPoint(width, height);
        var (child, childPoint) = WindowManager.ResolveDeepestChild(_root, point);
        _child = child;
        _lParam = MakeLParam(childPoint.X, childPoint.Y);
        _lastRefresh = Stopwatch.GetTimestamp();
    }

    private ClickStatus Deliver(uint message, nint wParam)
    {
        if (_synchronous)
        {
            var ok = SendMessageTimeout(_child, message, wParam, _lParam, SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT, _sendTimeoutMs, out _);
            return ok != 0 ? ClickStatus.Ok : Classify(Marshal.GetLastPInvokeError());
        }

        return PostMessage(_child, message, wParam, _lParam) ? ClickStatus.Ok : Classify(Marshal.GetLastPInvokeError());
    }

    private ClickStatus Classify(int error)
    {
        switch (error)
        {
            case ERROR_NOT_ENOUGH_QUOTA:
                LastError = "The target's message queue is full.";
                return ClickStatus.Backpressure;
            case ERROR_TIMEOUT:
                LastError = $"The target did not process the message within {_sendTimeoutMs} ms.";
                return ClickStatus.Backpressure;
            case ERROR_ACCESS_DENIED:
                LastError = "Access denied (the target probably runs with administrator rights).";
                return ClickStatus.AccessDenied;
            case ERROR_INVALID_WINDOW_HANDLE:
                if (!WindowManager.IsAlive(_root))
                {
                    LastError = "The target window was closed.";
                    return ClickStatus.TargetLost;
                }

                // Only the child disappeared (UI rebuilt) - resolve again on the next click.
                _lastRefresh = 0;
                LastError = "Target control changed.";
                return ClickStatus.Failed;
            default:
                if (!WindowManager.IsAlive(_root))
                {
                    LastError = "The target window was closed.";
                    return ClickStatus.TargetLost;
                }

                LastError = $"Message delivery failed (Win32 error {error}).";
                return ClickStatus.Failed;
        }
    }

    private static (uint Down, uint Up, nint Mk) Messages(MouseButton button) => button switch
    {
        MouseButton.Right => (WM_RBUTTONDOWN, WM_RBUTTONUP, MK_RBUTTON),
        MouseButton.Middle => (WM_MBUTTONDOWN, WM_MBUTTONUP, MK_MBUTTON),
        _ => (WM_LBUTTONDOWN, WM_LBUTTONUP, MK_LBUTTON),
    };
}
