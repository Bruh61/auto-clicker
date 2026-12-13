using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Shell;

/// <summary>One running instance per user session. A second start asks the first instance to show itself.</summary>
public sealed class SingleInstance : IDisposable
{
    private const nint HWND_BROADCAST = 0xFFFF;
    private readonly Mutex _mutex;

    public SingleInstance(string name)
    {
        _mutex = new Mutex(initiallyOwned: true, $@"Local\{name}", out var created);
        IsFirstInstance = created;
        ShowMessage = RegisterWindowMessage(name + ".Show");
    }

    public bool IsFirstInstance { get; }

    /// <summary>Window message the first instance listens for.</summary>
    public uint ShowMessage { get; }

    public void SignalFirstInstance() => PostMessage(HWND_BROADCAST, ShowMessage, 0, 0);

    public void Dispose()
    {
        if (IsFirstInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
        }

        _mutex.Dispose();
    }
}
