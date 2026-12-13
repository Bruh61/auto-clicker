using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Shell;

/// <summary>DWM tweaks for the custom-chrome main window. Silently ignored where unsupported (e.g. corners on Windows 10).</summary>
public static class WindowAppearance
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    public static void ApplyDarkChrome(nint hwnd, uint borderColorBgr)
    {
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, 1, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, (int)borderColorBgr, sizeof(int));
    }

    /// <summary>Makes a window ignore the mouse and never take focus (overlay hints).</summary>
    public static void MakeClickThrough(nint hwnd)
    {
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (nint)ex);
    }

    /// <summary>Moves a window (physical pixels) without activating it and keeps it topmost.</summary>
    public static void MoveTopmost(nint hwnd, int x, int y)
        => SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
}
