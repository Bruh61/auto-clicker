using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using AutoClicker.WindowsIntegration.Native;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Tests;

/// <summary>
/// A real top-level Win32 window on its own message-loop thread that records the messages it receives.
/// Layout (client coordinates): a child window at (200,20)-(300,120) and a Win32 push button at (20,200)-(140,240).
/// </summary>
internal sealed unsafe class TestWindow : IDisposable
{
    public const uint WM_TEST_HANG = WM_APP + 5;
    public const uint WM_COMMAND = 0x0111;
    private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint BS_PUSHBUTTON = 0x0;

    private static readonly ConcurrentDictionary<nint, TestWindow> Owners = new();
    private static readonly string ClassName = "ACTestWindow_" + Guid.NewGuid().ToString("N");
    private static readonly object ClassGate = new();
    private static bool _registered;

    private readonly Thread _thread;
    private readonly TaskCompletionSource _ready = new();
    private readonly ConcurrentQueue<Received> _messages = new();

    public TestWindow(string title, int x = 120, int y = 120, int width = 480, int height = 360, bool topmost = false)
    {
        Title = title;
        _thread = new Thread(() => Run(x, y, width, height, topmost)) { IsBackground = true, Name = "TestWindow" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Task.GetAwaiter().GetResult();
    }

    public readonly record struct Received(nint Window, uint Message, nint WParam, int X, int Y);

    public string Title { get; }
    public nint Handle { get; private set; }
    public nint Child { get; private set; }
    public nint Button { get; private set; }

    public IReadOnlyList<Received> Messages => _messages.ToArray();

    public int Count(uint message, nint? window = null) => _messages.Count(m => m.Message == message && (window is null || m.Window == window));

    public void Hang(int milliseconds) => PostMessage(Handle, WM_TEST_HANG, milliseconds, 0);

    public void Close()
    {
        if (Handle != 0 && IsWindow(Handle)) PostMessage(Handle, WM_CLOSE, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(3));
    }

    public void Dispose() => Close();

    /// <summary>Waits until a predicate holds (messages are processed asynchronously).</summary>
    public bool WaitFor(Func<TestWindow, bool> predicate, int timeoutMs = 2000)
    {
        var end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            if (predicate(this)) return true;
            Thread.Sleep(10);
        }

        return predicate(this);
    }

    private void Run(int x, int y, int width, int height, bool topmost)
    {
        try
        {
            EnsureClass();
            var module = CurrentModuleHandle();
            fixed (char* cls = ClassName)
            fixed (char* title = Title)
            fixed (char* childTitle = "child")
            fixed (char* buttonClass = "BUTTON")
            fixed (char* buttonText = "Press me")
            {
                Handle = CreateWindowEx(topmost ? WS_EX_TOPMOST : 0, cls, title, WS_OVERLAPPEDWINDOW | WS_VISIBLE, x, y, width, height, 0, 0, module, 0);
                if (Handle == 0) throw new Win32Exception();
                Owners[Handle] = this;

                Child = CreateWindowEx(0, cls, childTitle, WS_CHILD | WS_VISIBLE, 200, 20, 100, 100, Handle, 1, module, 0);
                Owners[Child] = this;

                Button = CreateWindowEx(0, buttonClass, buttonText, WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON, 20, 200, 120, 40, Handle, 2, module, 0);
            }
        }
        catch (Exception ex)
        {
            _ready.SetException(ex);
            return;
        }

        _ready.SetResult();
        while (GetMessage(out var msg, 0, 0, 0) > 0)
        {
            TranslateMessage(in msg);
            DispatchMessage(in msg);
        }
    }

    private static void EnsureClass()
    {
        lock (ClassGate)
        {
            if (_registered) return;
            fixed (char* cls = ClassName)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = &WndProc,
                    hInstance = CurrentModuleHandle(),
                    lpszClassName = cls,
                    hbrBackground = 6, // COLOR_WINDOW + 1
                };
                if (RegisterClassEx(&wc) == 0) throw new Win32Exception();
            }

            _registered = true;
        }
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (Owners.TryGetValue(hwnd, out var owner))
        {
            switch (msg)
            {
                case WM_TEST_HANG:
                    Thread.Sleep((int)wParam);
                    return 0;
                case >= WM_MOUSEMOVE and <= WM_MBUTTONUP:
                case WM_COMMAND:
                    owner._messages.Enqueue(new Received(hwnd, msg, wParam, (short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)));
                    if (msg == WM_COMMAND) return 0;
                    break;
                case WM_DESTROY when hwnd == owner.Handle:
                    Owners.TryRemove(hwnd, out _);
                    PostQuitMessage(0);
                    return 0;
            }
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }
}
