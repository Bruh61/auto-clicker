using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Native;

/// <summary>
/// A dedicated thread with its own Win32 message loop and a message-only window. Used for global hotkeys so they keep
/// working even while the UI thread is busy, and so no hotkey logic depends on WPF.
/// </summary>
internal sealed unsafe class MessageWindowThread : IDisposable
{
    private const string ClassName = "AdvancedAutoClicker.MessageWindow";
    private const uint WM_INVOKE = WM_APP + 1;

    private static readonly ConcurrentDictionary<nint, MessageWindowThread> Windows = new();
    private static readonly object ClassGate = new();
    private static bool _classRegistered;

    private readonly Func<uint, nint, nint, bool> _handler;
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly Thread _thread;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _disposed;

    /// <param name="handler">Called on the message thread for each message; return true when handled.</param>
    public MessageWindowThread(string name, Func<uint, nint, nint, bool> handler)
    {
        _handler = handler;
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.Start();
        _ready.Task.GetAwaiter().GetResult();
    }

    public nint Handle { get; private set; }

    public int ManagedThreadId => _thread.ManagedThreadId;

    public Task<T> InvokeAsync<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_disposed)
        {
            tcs.SetException(new ObjectDisposedException(nameof(MessageWindowThread)));
            return tcs.Task;
        }

        _queue.Enqueue(() =>
        {
            try
            {
                tcs.SetResult(func());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        PostMessage(Handle, WM_INVOKE, 0, 0);
        return tcs.Task;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        PostMessage(Handle, WM_CLOSE, 0, 0);
        if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void Run()
    {
        try
        {
            EnsureClass();
            fixed (char* cls = ClassName)
            {
                Handle = CreateWindowEx(0, cls, null, 0, 0, 0, 0, 0, HWND_MESSAGE, 0, CurrentModuleHandle(), 0);
            }

            if (Handle == 0) throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateWindowEx failed.");
            Windows[Handle] = this;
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

        Windows.TryRemove(Handle, out _);
    }

    private static void EnsureClass()
    {
        lock (ClassGate)
        {
            if (_classRegistered) return;
            fixed (char* cls = ClassName)
            {
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = &WndProc,
                    hInstance = CurrentModuleHandle(),
                    lpszClassName = cls,
                };
                if (RegisterClassEx(&wc) == 0)
                {
                    var error = Marshal.GetLastPInvokeError();
                    if (error != 1410) throw new Win32Exception(error, "RegisterClassEx failed."); // 1410 = class already exists
                }
            }

            _classRegistered = true;
        }
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            if (Windows.TryGetValue(hwnd, out var owner))
            {
                switch (msg)
                {
                    case WM_INVOKE:
                        while (owner._queue.TryDequeue(out var action)) action();
                        return 0;
                    case WM_CLOSE:
                        while (owner._queue.TryDequeue(out var pending)) pending();
                        owner._handler(WM_CLOSE, wParam, lParam);
                        DestroyWindow(hwnd);
                        return 0;
                    case WM_DESTROY:
                        PostQuitMessage(0);
                        return 0;
                    default:
                        if (owner._handler(msg, wParam, lParam)) return 0;
                        break;
                }
            }
        }
        catch (Exception)
        {
            // Never let an exception cross the native boundary.
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }
}
