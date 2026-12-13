using System.Runtime.InteropServices;
using AutoClicker.Core.Configuration;
using AutoClicker.Core.Diagnostics;
using AutoClicker.WindowsIntegration.Native;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Hotkeys;

/// <param name="Id">Application-defined identifier.</param>
/// <param name="TrackRelease">Raise <see cref="HotkeyManager.Released"/> when the key is let go (hold-to-click).</param>
public readonly record struct HotkeyBinding(int Id, Hotkey Hotkey, bool TrackRelease = false);

public enum HotkeyRegistrationStatus
{
    Registered,
    NotAssigned,
    AlreadyInUse,
    Failed,
}

public sealed class HotkeyEventArgs(int id) : EventArgs
{
    public int Id { get; } = id;
}

/// <summary>
/// System-wide hotkeys via RegisterHotKey on a dedicated message thread. Events are raised on that thread.
/// Release detection (for hold mode) polls the key state every 10 ms only while a tracked key is held.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const string Category = "Hotkeys";
    private const uint PollIntervalMs = 10;

    private readonly IAppLogger _log;
    private readonly MessageWindowThread _thread;
    private readonly Dictionary<int, HotkeyBinding> _active = new(); // message thread only
    private readonly HashSet<int> _held = new(); // message thread only

    public HotkeyManager(IAppLogger? logger = null)
    {
        _log = logger ?? NullLogger.Instance;
        _thread = new MessageWindowThread("HotkeyThread", HandleMessage);
    }

    public event EventHandler<HotkeyEventArgs>? Pressed;

    public event EventHandler<HotkeyEventArgs>? Released;

    /// <summary>Replaces all registrations. Returns the status per binding id.</summary>
    public Task<IReadOnlyDictionary<int, HotkeyRegistrationStatus>> ApplyAsync(IEnumerable<HotkeyBinding> bindings)
    {
        var list = bindings.ToList();
        return _thread.InvokeAsync<IReadOnlyDictionary<int, HotkeyRegistrationStatus>>(() =>
        {
            UnregisterAll();
            var result = new Dictionary<int, HotkeyRegistrationStatus>();
            foreach (var binding in list)
            {
                result[binding.Id] = Register(binding);
            }

            return result;
        });
    }

    /// <summary>Adds or replaces one registration without touching the others.</summary>
    public Task<HotkeyRegistrationStatus> RegisterAsync(HotkeyBinding binding) => _thread.InvokeAsync(() =>
    {
        Unregister(binding.Id);
        return Register(binding);
    });

    public Task<bool> UnregisterAsync(int id) => _thread.InvokeAsync(() => Unregister(id));

    public void Dispose()
    {
        try
        {
            _thread.InvokeAsync(() =>
            {
                UnregisterAll();
                return true;
            }).Wait(TimeSpan.FromSeconds(1));
        }
        catch (Exception)
        {
        }

        _thread.Dispose();
    }

    private HotkeyRegistrationStatus Register(HotkeyBinding binding)
    {
        if (binding.Hotkey.IsEmpty) return HotkeyRegistrationStatus.NotAssigned;
        var modifiers = (uint)binding.Hotkey.Modifiers | MOD_NOREPEAT;
        if (RegisterHotKey(_thread.Handle, binding.Id, modifiers, (uint)binding.Hotkey.VirtualKey))
        {
            _active[binding.Id] = binding;
            return HotkeyRegistrationStatus.Registered;
        }

        var error = Marshal.GetLastPInvokeError();
        _log.Warn(Category, $"RegisterHotKey failed for id {binding.Id} (vk 0x{binding.Hotkey.VirtualKey:X2}, mods {binding.Hotkey.Modifiers}), error {error}");
        return error == ERROR_HOTKEY_ALREADY_REGISTERED ? HotkeyRegistrationStatus.AlreadyInUse : HotkeyRegistrationStatus.Failed;
    }

    private bool Unregister(int id)
    {
        if (!_active.Remove(id)) return false;
        if (_held.Remove(id)) KillTimer(_thread.Handle, (nuint)id);
        return UnregisterHotKey(_thread.Handle, id);
    }

    private void UnregisterAll()
    {
        foreach (var id in _active.Keys.ToList()) Unregister(id);
    }

    private bool HandleMessage(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_HOTKEY:
            {
                var id = (int)wParam;
                if (!_active.TryGetValue(id, out var binding)) return true;
                if (binding.TrackRelease)
                {
                    if (!_held.Add(id)) return true; // already held
                    SetTimer(_thread.Handle, (nuint)id, PollIntervalMs, 0);
                }

                Raise(Pressed, id);
                return true;
            }

            case WM_TIMER:
            {
                var id = (int)wParam;
                if (!_held.Contains(id) || !_active.TryGetValue(id, out var binding)) return true;
                if ((GetAsyncKeyState(binding.Hotkey.VirtualKey) & 0x8000) == 0)
                {
                    _held.Remove(id);
                    KillTimer(_thread.Handle, (nuint)id);
                    Raise(Released, id);
                }

                return true;
            }

            case WM_CLOSE:
                UnregisterAll();
                return true;
        }

        return false;
    }

    private void Raise(EventHandler<HotkeyEventArgs>? handler, int id)
    {
        try
        {
            handler?.Invoke(this, new HotkeyEventArgs(id));
        }
        catch (Exception ex)
        {
            _log.Error(Category, "Hotkey handler threw", ex);
        }
    }
}
