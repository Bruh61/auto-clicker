using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Input;
using AutoClicker.App.Localization;
using AutoClicker.App.Mvvm;
using AutoClicker.App.Services;
using AutoClicker.Core.Configuration;
using AutoClicker.Infrastructure;
using AutoClicker.WindowsIntegration.Hotkeys;

namespace AutoClicker.App.ViewModels;

public sealed class HotkeyItem(SettingsViewModel owner, int id, string key, Func<HotkeySettings, Hotkey> get, Action<HotkeySettings, Hotkey> set) : ObservableObject
{
    public int Id { get; } = id;
    public string Name => Loc.Instance[$"Hotkey.{key}"];
    public string Description => Loc.Instance[$"Hotkey.{key}.Desc"];

    public Hotkey Hotkey
    {
        get => get(owner.Settings.Hotkeys);
        set
        {
            if (get(owner.Settings.Hotkeys) == value) return;
            set(owner.Settings.Hotkeys, value);
            owner.OnHotkeyChanged();
        }
    }

    public HotkeyRegistrationStatus? Status => owner.StatusOf(Id);

    public string StatusText => Status switch
    {
        HotkeyRegistrationStatus.Registered => Loc.Instance["Hotkey.Status.Registered"],
        HotkeyRegistrationStatus.AlreadyInUse => Loc.Instance["Hotkey.Status.InUse"],
        HotkeyRegistrationStatus.Failed => Loc.Instance["Hotkey.Status.Failed"],
        HotkeyRegistrationStatus.NotAssigned => Loc.Instance["Hotkey.Status.None"],
        _ => "",
    };

    /// <summary>ok | warn | error</summary>
    public string StatusKind => Status switch
    {
        HotkeyRegistrationStatus.Registered => "ok",
        HotkeyRegistrationStatus.NotAssigned => "warn",
        null => "warn",
        _ => "error",
    };

    public string Display => Controls.HotkeyBox.Format(Hotkey);
}

public sealed record LanguageOption(string Code, string Name)
{
    public override string ToString() => Name;
}

public sealed class PrecisionOption(PrecisionMode mode) : ObservableObject
{
    public PrecisionMode Mode { get; } = mode;

    public string Name => Loc.Instance[$"Precision.{Mode}"];
    public string Description => Loc.Instance[$"Precision.{Mode}.Desc"];
}

public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly ClickerService _clicker;
    private readonly DialogService _dialogs;
    private readonly AppPaths _paths;

    public SettingsViewModel(SettingsService settings, ClickerService clicker, DialogService dialogs, AppPaths paths)
    {
        _settings = settings;
        _clicker = clicker;
        _dialogs = dialogs;
        _paths = paths;

        Hotkeys =
        [
            new HotkeyItem(this, ClickerService.HotkeyStartStop, "StartStop", h => h.StartStop, (h, v) => h.StartStop = v),
            new HotkeyItem(this, ClickerService.HotkeyEmergencyStop, "EmergencyStop", h => h.EmergencyStop, (h, v) => h.EmergencyStop = v),
            new HotkeyItem(this, ClickerService.HotkeyCapture, "Capture", h => h.CapturePosition, (h, v) => h.CapturePosition = v),
        ];
        PrecisionOptions = Enum.GetValues<PrecisionMode>().Select(m => new PrecisionOption(m)).ToList();

        clicker.HotkeyStatusChanged += (_, _) =>
        {
            foreach (var h in Hotkeys) h.RefreshAll();
            OnPropertyChanged(nameof(HotkeyProblem));
        };

        OpenDataFolderCommand = new RelayCommand(() => ProfilesViewModel.OpenFolder(_paths.Root));
        OpenLogsCommand = new RelayCommand(() => ProfilesViewModel.OpenFolder(_paths.LogsDirectory));
        ResetCommand = new RelayCommand(Reset, () => !_clicker.Engine.IsActive);
        ResetHotkeysCommand = new RelayCommand(() =>
        {
            Settings.Hotkeys = new HotkeySettings();
            OnHotkeyChanged();
        });
    }

    /// <summary>Raised after all settings were reset to defaults.</summary>
    public event EventHandler? SettingsReset;

    public AppSettings Settings => _settings.Settings;

    public IReadOnlyList<HotkeyItem> Hotkeys { get; }

    public IReadOnlyList<LanguageOption> Languages { get; } = [new("de", "Deutsch"), new("en", "English")];

    public IReadOnlyList<PrecisionOption> PrecisionOptions { get; }

    public ICommand OpenDataFolderCommand { get; }
    public ICommand OpenLogsCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand ResetHotkeysCommand { get; }

    public bool HotkeyProblem => Hotkeys.Any(h => h.StatusKind == "error");

    internal HotkeyRegistrationStatus? StatusOf(int id) => _clicker.HotkeyStatus.TryGetValue(id, out var s) ? s : null;

    internal void OnHotkeyChanged()
    {
        _settings.MarkDirty();
        _ = _clicker.ApplyHotkeysAsync();
        foreach (var h in Hotkeys) h.RefreshAll();
    }

    // ------------------------------------------------------------------ Interface
    public LanguageOption SelectedLanguage
    {
        get => Languages.First(l => l.Code == Settings.Interface.Language);
        set
        {
            if (value is null || value.Code == Settings.Interface.Language) return;
            Settings.Interface.Language = value.Code;
            _settings.MarkDirty();
            Loc.Instance.SetLanguage(value.Code);
        }
    }

    public bool MinimizeToTray
    {
        get => Settings.Interface.MinimizeToTray;
        set => Set(Settings.Interface.MinimizeToTray, value, v => Settings.Interface.MinimizeToTray = v);
    }

    public bool CloseToTray
    {
        get => Settings.Interface.CloseToTray;
        set => Set(Settings.Interface.CloseToTray, value, v => Settings.Interface.CloseToTray = v);
    }

    public bool AlwaysOnTop
    {
        get => Settings.Interface.AlwaysOnTop;
        set => Set(Settings.Interface.AlwaysOnTop, value, v => Settings.Interface.AlwaysOnTop = v);
    }

    public bool StartMinimized
    {
        get => Settings.Interface.StartMinimized;
        set => Set(Settings.Interface.StartMinimized, value, v => Settings.Interface.StartMinimized = v);
    }

    public bool Animations
    {
        get => Settings.Interface.Animations;
        set => Set(Settings.Interface.Animations, value, v => Settings.Interface.Animations = v);
    }

    // ------------------------------------------------------------------ Performance
    public PrecisionOption SelectedPrecision
    {
        get => PrecisionOptions.First(p => p.Mode == Settings.Performance.Precision);
        set
        {
            if (value is not null) Set(Settings.Performance.Precision, value.Mode, v => Settings.Performance.Precision = v);
        }
    }

    public bool LoadProtectionEnabled
    {
        get => Settings.Performance.LoadProtectionEnabled;
        set => Set(Settings.Performance.LoadProtectionEnabled, value, v => Settings.Performance.LoadProtectionEnabled = v);
    }

    public double CpuThresholdPercent
    {
        get => Settings.Performance.CpuThresholdPercent;
        set => Set(Settings.Performance.CpuThresholdPercent, (int)Math.Clamp(Math.Round(value), 50, 100), v => Settings.Performance.CpuThresholdPercent = v);
    }

    public bool PauseOnUnresponsive
    {
        get => Settings.Performance.PauseOnUnresponsive;
        set => Set(Settings.Performance.PauseOnUnresponsive, value, v => Settings.Performance.PauseOnUnresponsive = v);
    }

    public int UnresponsiveStopSeconds
    {
        get => Settings.Performance.UnresponsiveStopSeconds;
        set => Set(Settings.Performance.UnresponsiveStopSeconds, Math.Clamp(value, 1, 600), v => Settings.Performance.UnresponsiveStopSeconds = v);
    }

    public int MaxConsecutiveErrors
    {
        get => Settings.Performance.MaxConsecutiveErrors;
        set => Set(Settings.Performance.MaxConsecutiveErrors, Math.Clamp(value, 1, 10_000), v => Settings.Performance.MaxConsecutiveErrors = v);
    }

    // ------------------------------------------------------------------ Window detection
    public bool IncludeUntitled
    {
        get => Settings.WindowDetection.IncludeUntitled;
        set => Set(Settings.WindowDetection.IncludeUntitled, value, v => Settings.WindowDetection.IncludeUntitled = v);
    }

    public bool IncludeToolWindows
    {
        get => Settings.WindowDetection.IncludeToolWindows;
        set => Set(Settings.WindowDetection.IncludeToolWindows, value, v => Settings.WindowDetection.IncludeToolWindows = v);
    }

    public bool AutoReacquire
    {
        get => Settings.WindowDetection.AutoReacquire;
        set => Set(Settings.WindowDetection.AutoReacquire, value, v => Settings.WindowDetection.AutoReacquire = v);
    }

    // ------------------------------------------------------------------ About
    public string Version => Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";

    public string Runtime => $"{RuntimeInformation.FrameworkDescription} · {RuntimeInformation.OSDescription} · {RuntimeInformation.ProcessArchitecture}";

    public string DataPath => _paths.Root + (_paths.IsPortable ? "  (portable)" : "");

    private void Set<T>(T current, T value, Action<T> apply)
    {
        if (!EqualityComparer<T>.Default.Equals(current, value))
        {
            apply(value);
            _settings.MarkDirty();
        }

        RefreshAll();
    }

    private void Reset()
    {
        var loc = Loc.Instance;
        if (!_dialogs.Confirm(loc["Settings.ResetTitle"], loc["Settings.ResetText"], loc["Common.Reset"], danger: true)) return;

        var language = Settings.Interface.Language;
        var defaults = SettingsManager.Defaults();
        Settings.Click = defaults.Click;
        Settings.Target = defaults.Target;
        Settings.Hotkeys = defaults.Hotkeys;
        Settings.Performance = defaults.Performance;
        Settings.WindowDetection = defaults.WindowDetection;
        Settings.Interface = defaults.Interface;
        Settings.Interface.Language = language;
        Settings.ActiveProfile = null;
        _settings.MarkDirty();
        _clicker.ReloadTargetFromSettings();
        _ = _clicker.ApplyHotkeysAsync();
        RefreshAll();
        foreach (var h in Hotkeys) h.RefreshAll();
        SettingsReset?.Invoke(this, EventArgs.Empty);
    }
}
