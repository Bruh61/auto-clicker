using System.Runtime.InteropServices;
using AutoClicker.Core.Abstractions;
using AutoClicker.WindowsIntegration.Native;
using AutoClicker.WindowsIntegration.Windows;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Input;

/// <summary>
/// Global Mode: real system input through <c>SendInput</c>. Clicks land wherever the system cursor is (or at a fixed
/// position the cursor is moved to). This is indistinguishable from the physical mouse for most applications, but it
/// means the user's mouse is NOT independent while the engine runs.
/// </summary>
public sealed class GlobalInputProvider : IInputProvider
{
    /// <summary>Marker in dwExtraInfo so our own hooks can recognise injected events.</summary>
    public static readonly nuint InjectionSignature = 0x4143_4C4B; // "ACLK"

    private readonly PixelPoint? _fixedPosition;
    private readonly bool _failSafe;
    private readonly bool _skipOwnWindows;
    private readonly int _failSafeDistance;
    private PixelPoint? _lastPlaced;

    /// <param name="fixedPosition">Screen position (physical pixels) to click at; null = current cursor position.</param>
    /// <param name="failSafe">With a fixed position: stop when the user moves the mouse away from it.</param>
    /// <param name="skipOwnWindows">Do not click while the cursor is over a window of this process (e.g. the Stop button).</param>
    public GlobalInputProvider(PixelPoint? fixedPosition, bool failSafe, bool skipOwnWindows, int failSafeDistance = 24)
    {
        _fixedPosition = fixedPosition;
        _failSafe = failSafe;
        _skipOwnWindows = skipOwnWindows;
        _failSafeDistance = failSafeDistance;
    }

    public string Name => "SendInput";

    public string? LastError { get; private set; }

    public void Prepare()
    {
        if (_fixedPosition is { } p)
        {
            var left = GetSystemMetrics(SM_XVIRTUALSCREEN);
            var top = GetSystemMetrics(SM_YVIRTUALSCREEN);
            var width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            var height = GetSystemMetrics(SM_CYVIRTUALSCREEN);
            if (p.X < left || p.Y < top || p.X >= left + width || p.Y >= top + height)
            {
                throw new InputPreparationException($"Fixed position {p} is outside the virtual screen.");
            }
        }
    }

    public ClickStatus Click(MouseButton button)
    {
        var status = PrepareCursor();
        if (status != ClickStatus.Ok) return status;
        var (down, up) = Flags(button);
        return Report(Send(down, up));
    }

    public ClickStatus Press(MouseButton button)
    {
        var status = PrepareCursor();
        if (status != ClickStatus.Ok) return status;
        return Report(Send(Flags(button).Down, 0));
    }

    public ClickStatus Release(MouseButton button) => Report(Send(Flags(button).Up, 0));

    public InputHealth CheckHealth() => InputHealth.Healthy;

    public void Dispose()
    {
    }

    private ClickStatus PrepareCursor()
    {
        if (_fixedPosition is { } target)
        {
            GetCursorPos(out var current);
            if (_failSafe && _lastPlaced is { } last &&
                (Math.Abs(current.X - last.X) > _failSafeDistance || Math.Abs(current.Y - last.Y) > _failSafeDistance))
            {
                LastError = "Mouse moved by the user (fail-safe).";
                return ClickStatus.UserAborted;
            }

            if (current.X != target.X || current.Y != target.Y)
            {
                if (!SetCursorPos(target.X, target.Y))
                {
                    LastError = $"SetCursorPos failed ({Marshal.GetLastPInvokeError()}).";
                    return ClickStatus.Failed;
                }
            }

            _lastPlaced = target;
        }

        if (_skipOwnWindows)
        {
            GetCursorPos(out var p);
            if (WindowManager.BelongsToCurrentProcess(WindowManager.GetRootWindowFromPoint(new PixelPoint(p.X, p.Y))))
            {
                return ClickStatus.Skipped;
            }
        }

        return ClickStatus.Ok;
    }

    private ClickStatus Report((ClickStatus Status, string? Error) result)
    {
        if (result.Error is not null) LastError = result.Error;
        return result.Status;
    }

    /// <summary>Sends one or two mouse button events through SendInput at the current cursor position.</summary>
    internal static unsafe (ClickStatus Status, string? Error) Send(uint first, uint second)
    {
        var inputs = stackalloc INPUT[2];
        var count = 0u;
        inputs[count++] = MouseInput(first);
        if (second != 0) inputs[count++] = MouseInput(second);

        var sent = SendInput(count, inputs, sizeof(INPUT));
        if (sent == count) return (ClickStatus.Ok, null);

        // Note: when UIPI blocks the input (elevated foreground window) Windows does not report it.
        return (ClickStatus.Failed, $"SendInput inserted {sent}/{count} events (error {Marshal.GetLastPInvokeError()}).");
    }

    /// <summary>
    /// Mouse move through SendInput. Relative: dx/dy in mickeys (0,0 = a move event without displacement).
    /// Absolute: dx/dy normalized to 0..65535 over the virtual desktop.
    /// </summary>
    internal static unsafe (ClickStatus Status, string? Error) SendMove(int dx, int dy, bool absolute)
    {
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            mi = new MOUSEINPUT
            {
                dx = dx,
                dy = dy,
                dwFlags = absolute ? MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK : MOUSEEVENTF_MOVE,
                dwExtraInfo = InjectionSignature,
            },
        };

        var sent = SendInput(1, &input, sizeof(INPUT));
        return sent == 1 ? (ClickStatus.Ok, null) : (ClickStatus.Failed, $"SendInput move failed (error {Marshal.GetLastPInvokeError()}).");
    }

    private static INPUT MouseInput(uint flags) => new()
    {
        type = INPUT_MOUSE,
        mi = new MOUSEINPUT { dwFlags = flags, dwExtraInfo = InjectionSignature },
    };

    internal static (uint Down, uint Up) Flags(MouseButton button) => button switch
    {
        MouseButton.Right => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
        MouseButton.Middle => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
        _ => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
    };
}
