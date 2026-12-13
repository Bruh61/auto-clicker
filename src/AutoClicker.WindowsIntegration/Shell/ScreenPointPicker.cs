using AutoClicker.Core.Abstractions;
using AutoClicker.WindowsIntegration.Native;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Shell;

/// <summary>
/// Lets the user pick a screen point with the next physical left click anywhere on the desktop. Uses a low-level mouse
/// hook that swallows that click (so the target does not receive it); a right click cancels. Coordinates are physical
/// pixels on every monitor regardless of DPI. Must be used on a thread with a message loop (the WPF UI thread).
/// Injected (synthetic) input is ignored, so a running clicker cannot trigger it.
/// </summary>
public sealed unsafe class ScreenPointPicker : IDisposable
{
    private static ScreenPointPicker? _active;

    private readonly SynchronizationContext _context;
    private nint _hook;
    private TaskCompletionSource<PixelPoint?>? _pending;

    public ScreenPointPicker()
    {
        _context = SynchronizationContext.Current
                   ?? throw new InvalidOperationException("ScreenPointPicker requires a thread with a message loop.");
    }

    /// <summary>Raised for every physical mouse move while picking (UI thread).</summary>
    public event EventHandler<PixelPoint>? Moved;

    public bool IsPicking => _pending is not null;

    public Task<PixelPoint?> PickAsync()
    {
        if (_pending is not null) return _pending.Task;
        if (_active is not null) throw new InvalidOperationException("Another picker is active.");

        _hook = SetWindowsHookEx(WH_MOUSE_LL, &HookProc, CurrentModuleHandle(), 0);
        if (_hook == 0) throw new System.ComponentModel.Win32Exception();
        _active = this;
        _pending = new TaskCompletionSource<PixelPoint?>();
        return _pending.Task;
    }

    public void Cancel() => Complete(null);

    public void Dispose() => Complete(null);

    private void Complete(PixelPoint? point)
    {
        if (_hook != 0)
        {
            UnhookWindowsHookEx(_hook);
            _hook = 0;
        }

        if (ReferenceEquals(_active, this)) _active = null;
        var pending = _pending;
        _pending = null;
        pending?.TrySetResult(point);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    private static nint HookProc(int code, nint wParam, nint lParam)
    {
        var self = _active;
        if (code < 0 || self is null) return CallNextHookEx(0, code, wParam, lParam);

        try
        {
            var data = (MSLLHOOKSTRUCT*)lParam;
            if ((data->flags & LLMHF_INJECTED) != 0) return CallNextHookEx(0, code, wParam, lParam);

            var point = new PixelPoint(data->pt.X, data->pt.Y);
            switch ((uint)wParam)
            {
                case WM_MOUSEMOVE:
                    self.Moved?.Invoke(self, point);
                    break;
                case WM_LBUTTONDOWN:
                    return 1; // swallow
                case WM_LBUTTONUP:
                    // Unhook after returning from the hook callback.
                    self._context.Post(_ => self.Complete(point), null);
                    return 1;
                case WM_RBUTTONDOWN:
                    return 1;
                case WM_RBUTTONUP:
                    self._context.Post(_ => self.Complete(null), null);
                    return 1;
            }
        }
        catch (Exception)
        {
            // Never throw across the native boundary.
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }
}
