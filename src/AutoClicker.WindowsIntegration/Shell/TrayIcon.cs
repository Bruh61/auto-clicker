using System.Windows.Interop;
using AutoClicker.WindowsIntegration.Native;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Shell;

/// <summary>
/// Notification-area icon via Shell_NotifyIcon (no WinForms dependency). Must be created on the WPF UI thread;
/// events are raised on that thread. Re-adds itself when Explorer restarts.
/// </summary>
public sealed unsafe class TrayIcon : IDisposable
{
    private const uint CallbackMessage = WM_APP + 0x42;
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    private readonly HwndSource _source;
    private readonly nint _icon;
    private string _tooltip;
    private bool _visible;
    private bool _disposed;

    /// <param name="icon">HICON; ownership is transferred to this instance.</param>
    public TrayIcon(nint icon, string tooltip)
    {
        _icon = icon;
        _tooltip = tooltip;
        _source = new HwndSource(new HwndSourceParameters("AdvancedAutoClicker.Tray")
        {
            ParentWindow = HWND_MESSAGE,
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        });
        _source.AddHook(WndProc);
    }

    /// <summary>Left click / keyboard select.</summary>
    public event EventHandler? Activated;

    /// <summary>Right click; argument is the screen point in physical pixels.</summary>
    public event EventHandler<(int X, int Y)>? ContextMenuRequested;

    public void Show()
    {
        if (_visible || _disposed) return;
        var data = CreateData(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        _visible = Shell_NotifyIcon(NIM_ADD, &data);
        if (_visible)
        {
            data.uVersion = NOTIFYICON_VERSION_4;
            Shell_NotifyIcon(NIM_SETVERSION, &data);
        }
    }

    public void Hide()
    {
        if (!_visible) return;
        var data = CreateData(0);
        Shell_NotifyIcon(NIM_DELETE, &data);
        _visible = false;
    }

    public void SetTooltip(string text)
    {
        _tooltip = text;
        if (!_visible) return;
        var data = CreateData(NIF_TIP | NIF_SHOWTIP);
        Shell_NotifyIcon(NIM_MODIFY, &data);
    }

    public void ShowBalloon(string title, string text, bool warning = false)
    {
        if (!_visible) return;
        var data = CreateData(NIF_INFO);
        Copy(title, data.szInfoTitle, 64);
        Copy(text, data.szInfo, 256);
        data.dwInfoFlags = warning ? NIIF_WARNING : NIIF_INFO;
        Shell_NotifyIcon(NIM_MODIFY, &data);
    }

    /// <summary>Required before showing a context menu so it closes when the user clicks elsewhere.</summary>
    public void PrepareForMenu() => SetForegroundWindow(_source.Handle);

    public void Dispose()
    {
        if (_disposed) return;
        Hide();
        _disposed = true;
        _source.RemoveHook(WndProc);
        _source.Dispose();
        IconLoader.Destroy(_icon);
    }

    private NOTIFYICONDATAW CreateData(uint flags)
    {
        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(NOTIFYICONDATAW),
            hWnd = _source.Handle,
            uID = 1,
            uFlags = flags,
            uCallbackMessage = CallbackMessage,
            hIcon = _icon,
        };
        Copy(_tooltip, data.szTip, 128);
        return data;
    }

    private static void Copy(string text, char* destination, int capacity)
    {
        var length = Math.Min(text.Length, capacity - 1);
        text.AsSpan(0, length).CopyTo(new Span<char>(destination, capacity));
        destination[length] = '\0';
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if ((uint)msg == CallbackMessage)
        {
            var evt = (uint)(lParam & 0xFFFF);
            switch (evt)
            {
                case NIN_SELECT:
                case NIN_KEYSELECT:
                case WM_LBUTTONDBLCLK:
                    Activated?.Invoke(this, EventArgs.Empty);
                    break;
                case WM_CONTEXTMENU:
                case WM_RBUTTONUP:
                    var x = (short)(wParam & 0xFFFF);
                    var y = (short)((wParam >> 16) & 0xFFFF);
                    ContextMenuRequested?.Invoke(this, (x, y));
                    break;
            }

            handled = true;
        }
        else if ((uint)msg == TaskbarCreated && _visible)
        {
            _visible = false;
            Show();
        }

        return 0;
    }
}
