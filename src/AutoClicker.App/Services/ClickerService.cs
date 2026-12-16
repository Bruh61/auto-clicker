using System.Windows.Threading;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.Core.Diagnostics;
using AutoClicker.Core.Engine;
using AutoClicker.WindowsIntegration.Hotkeys;
using AutoClicker.WindowsIntegration.Input;
using AutoClicker.WindowsIntegration.Windows;

namespace AutoClicker.App.Services;

public enum MessageSeverity
{
    Info,
    Warning,
    Error,
}

public sealed record ServiceMessage(MessageSeverity Severity, string Text);

/// <summary>
/// Application controller between UI, click engine, input providers, target window and global hotkeys.
/// All public members and events are used on the UI thread; engine and hotkey events are marshalled here.
/// </summary>
public sealed class ClickerService : IDisposable
{
    public const int HotkeyStartStop = 1;
    public const int HotkeyEmergencyStop = 2;
    public const int HotkeyCapture = 3;
    public const int HotkeyPickerCancel = 9;

    private const string Category = "Clicker";
    private const int VK_ESCAPE = 0x1B;

    private readonly SettingsService _settings;
    private readonly HotkeyManager _hotkeys;
    private readonly WindowManager _windows;
    private readonly IAppLogger _log;
    private readonly Dispatcher _ui;
    private bool _hotkeysSuspended;
    private bool _pickerHotkeyActive;
    private bool _disposed;

    public ClickerService(SettingsService settings, ClickEngine engine, HotkeyManager hotkeys, WindowManager windows, IAppLogger log, Dispatcher ui)
    {
        _settings = settings;
        Engine = engine;
        _hotkeys = hotkeys;
        _windows = windows;
        _log = log;
        _ui = ui;

        engine.StateChanged += (_, e) => _ui.BeginInvoke(() => EngineStateChanged?.Invoke(this, e));
        hotkeys.Pressed += (_, e) => _ui.BeginInvoke(() => OnHotkeyPressed(e.Id));
        hotkeys.Released += (_, e) => _ui.BeginInvoke(() => OnHotkeyReleased(e.Id));
    }

    public event EventHandler<EngineStateChangedEventArgs>? EngineStateChanged;

    public event EventHandler<ServiceMessage>? Message;

    public event EventHandler? TargetChanged;

    /// <summary>A position was captured (hotkey or picker) and written to the settings.</summary>
    public event EventHandler? PositionCaptured;
    /// <summary>A sequence step was added through the capture hotkey.</summary>
    public event EventHandler? SequenceChanged;

    public event EventHandler? HotkeyStatusChanged;

    public event EventHandler? PickerCancelRequested;

    public ClickEngine Engine { get; }

    public AppSettings Settings => _settings.Settings;

    public nint TargetHandle { get; private set; }

    public IReadOnlyDictionary<int, HotkeyRegistrationStatus> HotkeyStatus { get; private set; } = new Dictionary<int, HotkeyRegistrationStatus>();

    // ------------------------------------------------------------------------------ Target window

    public WindowInfo? CurrentTarget => TargetHandle != 0 ? _windows.GetInfo(TargetHandle) : null;

    public void SetTarget(WindowInfo? info)
    {
        TargetHandle = info?.Handle ?? 0;
        Settings.Target.Window = info?.ToDescriptor();
        _settings.MarkDirty();
        TargetChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Returns a live target, re-acquiring it by process/class/title when the handle became invalid.</summary>
    public WindowInfo? EnsureTarget()
    {
        if (TargetHandle != 0 && WindowManager.IsAlive(TargetHandle)) return _windows.GetInfo(TargetHandle);

        var descriptor = Settings.Target.Window;
        if (descriptor is null || !Settings.WindowDetection.AutoReacquire) return null;

        var resolved = _windows.Resolve(descriptor);
        if (resolved is null) return null;

        _log.Info(Category, $"Re-acquired target window '{resolved.Title}' ({resolved.ProcessName})");
        TargetHandle = resolved.Handle;
        TargetChanged?.Invoke(this, EventArgs.Empty);
        return resolved;
    }

    /// <summary>After a profile load / reset the stored descriptor may point to another window.</summary>
    public void ReloadTargetFromSettings()
    {
        TargetHandle = 0;
        EnsureTarget();
        TargetChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------------------ Engine control

    public bool Start(bool fromHoldHotkey = false)
    {
        if (Engine.IsActive) return false;
        var click = Settings.Click;

        IInputProvider provider;
        if (click.InputMode == InputMode.Global)
        {
            provider = InputProviderFactory.CreateGlobal(click);
        }
        else
        {
            var target = EnsureTarget();
            if (target is null)
            {
                Raise(MessageSeverity.Warning, Localization.Loc.Instance["Msg.NoTarget"]);
                return false;
            }

            provider = InputProviderFactory.CreateForTarget(target.Handle, Settings.Target, click.Button);
        }

        var options = EngineRunOptions.From(click, Settings.Performance, ignoreStartDelay: fromHoldHotkey);
        if (!Engine.Start(provider, options))
        {
            provider.Dispose();
            return false;
        }

        return true;
    }

    public void Stop(StopReason reason = StopReason.User) => Engine.RequestStop(reason);

    public void Toggle()
    {
        if (Engine.IsActive) Stop(StopReason.User);
        else Start();
    }

    // ------------------------------------------------------------------------------ Hotkeys

    public async Task ApplyHotkeysAsync()
    {
        if (_disposed) return;
        var h = Settings.Hotkeys;
        var bindings = new List<HotkeyBinding>();
        if (!_hotkeysSuspended)
        {
            bindings.Add(new HotkeyBinding(HotkeyStartStop, h.StartStop, TrackRelease: Settings.Click.Activation == ActivationMode.Hold));
            bindings.Add(new HotkeyBinding(HotkeyEmergencyStop, h.EmergencyStop));
            bindings.Add(new HotkeyBinding(HotkeyCapture, h.CapturePosition));
        }

        if (_pickerHotkeyActive) bindings.Add(new HotkeyBinding(HotkeyPickerCancel, new Hotkey(VK_ESCAPE, HotkeyModifiers.None)));

        try
        {
            var result = await _hotkeys.ApplyAsync(bindings);
            if (!_hotkeysSuspended) HotkeyStatus = result;
            HotkeyStatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _log.Error(Category, "Applying hotkeys failed", ex);
        }
    }

    /// <summary>Temporarily releases all global hotkeys (while the user records a new one).</summary>
    public Task SuspendHotkeysAsync(bool suspend)
    {
        if (_hotkeysSuspended == suspend) return Task.CompletedTask;
        _hotkeysSuspended = suspend;
        return ApplyHotkeysAsync();
    }

    public Task SetPickerCancelHotkeyAsync(bool active)
    {
        _pickerHotkeyActive = active;
        return ApplyHotkeysAsync();
    }

    private void OnHotkeyPressed(int id)
    {
        switch (id)
        {
            case HotkeyStartStop when Settings.Click.Activation == ActivationMode.Hold:
                Start(fromHoldHotkey: true);
                break;
            case HotkeyStartStop:
                if (Engine.IsActive) Stop(StopReason.Hotkey);
                else Start();
                break;
            case HotkeyEmergencyStop:
                Stop(StopReason.EmergencyStop);
                break;
            case HotkeyCapture:
                ApplyCapturedPoint(WindowManager.GetCursorPosition());
                break;
            case HotkeyPickerCancel:
                PickerCancelRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void OnHotkeyReleased(int id)
    {
        if (id == HotkeyStartStop && Settings.Click.Activation == ActivationMode.Hold) Stop(StopReason.Hotkey);
    }

    // ------------------------------------------------------------------------------ Position capture

    /// <summary>
    /// Window Mode: the window under the point becomes the target and the point its client position.
    /// Global Mode: the point becomes the fixed click position.
    /// </summary>
    public bool ApplyCapturedPoint(PixelPoint screen, InputMode? mode = null)
    {
        var loc = Localization.Loc.Instance;
        if ((mode ?? Settings.Click.InputMode) == InputMode.Window)
        {
            var root = WindowManager.GetRootWindowFromPoint(screen);
            if (root == 0 || WindowManager.BelongsToCurrentProcess(root))
            {
                Raise(MessageSeverity.Warning, loc["Msg.CaptureOwnWindow"]);
                return false;
            }

            var info = _windows.GetInfo(root);
            var client = WindowManager.ScreenToClientPoint(root, screen);
            if (info is null || client is null) return false;

            // With an active click sequence the hotkey adds a step in the current target window.
            if (Settings.Target.SequenceEnabled && root == TargetHandle)
            {
                if (Settings.Target.Sequence.Count >= TargetSettings.MaxSequenceSteps)
                {
                    Raise(MessageSeverity.Warning, loc.Format("Msg.SequenceFull", TargetSettings.MaxSequenceSteps));
                    return false;
                }

                Settings.Target.Sequence.Add(new ClickSequenceStep { ClientX = client.Value.X, ClientY = client.Value.Y });
                _settings.MarkDirty();
                Raise(MessageSeverity.Info, loc.Format("Msg.StepAdded", Settings.Target.Sequence.Count, client.Value.X, client.Value.Y));
                SequenceChanged?.Invoke(this, EventArgs.Empty);
                return true;
            }

            Settings.Target.ClientX = client.Value.X;
            Settings.Target.ClientY = client.Value.Y;
            Settings.Target.ReferenceWidth = info.ClientWidth;
            Settings.Target.ReferenceHeight = info.ClientHeight;
            SetTarget(info);
            Raise(MessageSeverity.Info, loc.Format("Msg.TargetCaptured", info.Title, client.Value.X, client.Value.Y));
        }
        else
        {
            Settings.Click.FixedPositionEnabled = true;
            Settings.Click.FixedX = screen.X;
            Settings.Click.FixedY = screen.Y;
            _settings.MarkDirty();
            Raise(MessageSeverity.Info, loc.Format("Msg.FixedCaptured", screen.X, screen.Y));
        }

        PositionCaptured?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Raise(MessageSeverity severity, string text) => Message?.Invoke(this, new ServiceMessage(severity, text));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Engine.Stop(StopReason.ApplicationExit, TimeSpan.FromSeconds(2));
    }
}
