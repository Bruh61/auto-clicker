using System.Runtime.InteropServices;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.WindowsIntegration.Native;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Windows;

public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public override string ToString() => $"{Left}, {Top} · {Width} × {Height}";
}

public enum WindowResponsiveness
{
    Responsive,
    NotResponding,
    Closed,
}

/// <summary>Snapshot of a top-level window. All coordinates are physical pixels (the app is per-monitor DPI aware).</summary>
public sealed record WindowInfo(
    nint Handle,
    string Title,
    string ClassName,
    int ProcessId,
    string ProcessName,
    string? ProcessPath,
    PixelRect Bounds,
    int ClientWidth,
    int ClientHeight,
    bool IsMinimized,
    bool IsVisible)
{
    public string HandleHex => $"0x{Handle:X8}";

    public TargetWindowDescriptor ToDescriptor() => new() { ProcessName = ProcessName, ClassName = ClassName, Title = Title };
}

public sealed class WindowEnumerationOptions
{
    public bool IncludeUntitled { get; init; }
    public bool IncludeToolWindows { get; init; }
    public bool IncludeOwnProcess { get; init; }
}

/// <summary>Window discovery and geometry. All methods are thread-safe (no state besides a process-name cache).</summary>
public sealed class WindowManager
{
    private static readonly int OwnProcessId = Environment.ProcessId;
    private readonly Dictionary<uint, (string Name, string? Path)> _processCache = new();
    private readonly object _cacheGate = new();

    public IReadOnlyList<WindowInfo> GetTopLevelWindows(WindowEnumerationOptions? options = null)
    {
        options ??= new WindowEnumerationOptions();
        lock (_cacheGate) _processCache.Clear(); // PIDs can be reused; names are cached per enumeration only.
        var handles = EnumerateTopLevelHandles();
        var result = new List<WindowInfo>(handles.Count);
        foreach (var hwnd in handles)
        {
            if (!IsWindowVisible(hwnd) || IsCloaked(hwnd)) continue;

            var exStyle = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            if (!options.IncludeToolWindows && (exStyle & WS_EX_TOOLWINDOW) != 0 && (exStyle & WS_EX_APPWINDOW) == 0) continue;

            var info = GetInfo(hwnd);
            if (info is null) continue;
            if (!options.IncludeOwnProcess && info.ProcessId == OwnProcessId) continue;
            if (!options.IncludeUntitled && string.IsNullOrWhiteSpace(info.Title)) continue;
            if (info.Bounds.Width <= 0 || info.Bounds.Height <= 0) continue;
            result.Add(info);
        }

        return result;
    }

    public WindowInfo? GetInfo(nint hwnd)
    {
        if (hwnd == 0 || !IsWindow(hwnd)) return null;
        GetWindowThreadProcessId(hwnd, out var pid);
        GetWindowRect(hwnd, out var rect);
        GetClientRect(hwnd, out var client);
        var (name, path) = GetProcessName(pid);
        return new WindowInfo(
            hwnd,
            GetWindowTitle(hwnd),
            GetWindowClass(hwnd),
            (int)pid,
            name,
            path,
            new PixelRect(rect.Left, rect.Top, rect.Width, rect.Height),
            client.Width,
            client.Height,
            IsIconic(hwnd),
            IsWindowVisible(hwnd));
    }

    public static bool IsAlive(nint hwnd) => hwnd != 0 && IsWindow(hwnd);

    public static bool BelongsToCurrentProcess(nint hwnd)
    {
        if (hwnd == 0) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid == OwnProcessId;
    }

    /// <summary>Top-level window under a screen point (the window that would receive a real click there).</summary>
    public static nint GetRootWindowFromPoint(PixelPoint screenPoint)
    {
        var hwnd = WindowFromPoint(new POINT(screenPoint.X, screenPoint.Y));
        return hwnd == 0 ? 0 : GetAncestor(hwnd, GA_ROOT);
    }

    public static PixelPoint GetCursorPosition()
    {
        GetCursorPos(out var p);
        return new PixelPoint(p.X, p.Y);
    }

    public static PixelPoint? ScreenToClientPoint(nint hwnd, PixelPoint screen)
    {
        var p = new POINT(screen.X, screen.Y);
        return ScreenToClient(hwnd, ref p) ? new PixelPoint(p.X, p.Y) : null;
    }

    public static PixelPoint? ClientToScreenPoint(nint hwnd, PixelPoint client)
    {
        var p = new POINT(client.X, client.Y);
        return ClientToScreen(hwnd, ref p) ? new PixelPoint(p.X, p.Y) : null;
    }

    public static (int Width, int Height) GetClientSize(nint hwnd)
        => GetClientRect(hwnd, out var r) ? (r.Width, r.Height) : (0, 0);

    /// <summary>
    /// Finds the deepest visible, enabled child window of <paramref name="root"/> at a client point of the root and
    /// converts the point into that child's client coordinates. Mouse messages must be sent to that child.
    /// </summary>
    public static (nint Window, PixelPoint ClientPoint) ResolveDeepestChild(nint root, PixelPoint rootClientPoint)
    {
        var current = root;
        var screen = new POINT(rootClientPoint.X, rootClientPoint.Y);
        ClientToScreen(root, ref screen);

        for (var depth = 0; depth < 32; depth++)
        {
            var local = screen;
            ScreenToClient(current, ref local);
            var child = ChildWindowFromPointEx(current, local, CWP_SKIPINVISIBLE | CWP_SKIPDISABLED | CWP_SKIPTRANSPARENT);
            if (child == 0 || child == current) break;
            current = child;
        }

        var result = screen;
        ScreenToClient(current, ref result);
        return (current, new PixelPoint(result.X, result.Y));
    }

    /// <summary>Probes whether the window's thread is pumping messages.</summary>
    public static WindowResponsiveness ProbeResponsiveness(nint hwnd, uint timeoutMs = 150)
    {
        if (!IsAlive(hwnd)) return WindowResponsiveness.Closed;
        if (IsHungAppWindow(hwnd)) return WindowResponsiveness.NotResponding;
        var ok = SendMessageTimeout(hwnd, WM_NULL, 0, 0, SMTO_ABORTIFHUNG | SMTO_ERRORONEXIT, timeoutMs, out _);
        if (ok != 0) return WindowResponsiveness.Responsive;
        return IsAlive(hwnd) ? WindowResponsiveness.NotResponding : WindowResponsiveness.Closed;
    }

    /// <summary>Finds a window again after a restart: same process and class; exact title preferred.</summary>
    public WindowInfo? Resolve(TargetWindowDescriptor descriptor, bool includeOwnProcess = false)
    {
        var candidates = GetTopLevelWindows(new WindowEnumerationOptions { IncludeUntitled = true, IncludeToolWindows = true, IncludeOwnProcess = includeOwnProcess })
            .Where(w => string.Equals(w.ProcessName, descriptor.ProcessName, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(w.ClassName, descriptor.ClassName, StringComparison.Ordinal))
            .ToList();

        return candidates.FirstOrDefault(w => w.Title == descriptor.Title)
               ?? candidates.FirstOrDefault(w => !string.IsNullOrEmpty(descriptor.Title) && w.Title.Contains(descriptor.Title, StringComparison.OrdinalIgnoreCase))
               ?? (candidates.Count == 1 ? candidates[0] : null);
    }

    private static bool IsCloaked(nint hwnd)
        => DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private (string Name, string? Path) GetProcessName(uint pid)
    {
        lock (_cacheGate)
        {
            if (_processCache.TryGetValue(pid, out var cached)) return cached;
        }

        var path = GetProcessImagePath(pid);
        var entry = (path is null ? $"PID {pid}" : System.IO.Path.GetFileNameWithoutExtension(path), path);
        lock (_cacheGate)
        {
            if (_processCache.Count > 512) _processCache.Clear();
            _processCache[pid] = entry;
        }

        return entry;
    }

    private static unsafe List<nint> EnumerateTopLevelHandles()
    {
        var list = new List<nint>(256);
        var handle = GCHandle.Alloc(list);
        try
        {
            EnumWindows(&EnumCallback, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return list;
    }

    [UnmanagedCallersOnly]
    private static int EnumCallback(nint hwnd, nint lParam)
    {
        var list = (List<nint>)GCHandle.FromIntPtr(lParam).Target!;
        list.Add(hwnd);
        return 1;
    }
}
