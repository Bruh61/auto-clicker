using System.Windows.Input;
using AutoClicker.App.Localization;
using AutoClicker.App.Mvvm;
using AutoClicker.App.Services;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;

namespace AutoClicker.App.ViewModels;

public sealed class TierOption(EngineViewModel owner, SpeedTierInfo info) : ObservableObject
{
    public SpeedTier Tier => info.Tier;

    public string Name => Loc.Instance[$"Tier.{info.Tier}"];

    public string Range => info.Tier == SpeedTier.Custom
        ? Loc.Instance["Tier.CustomRange"]
        : $"{info.MinCps:0}–{info.MaxCps:0} CPS";

    public bool IsSelected
    {
        get => owner.Tier == info.Tier;
        set
        {
            if (value) owner.Tier = info.Tier;
        }
    }
}

/// <summary>Click engine settings (part of profiles). Writes straight into <see cref="AppSettings.Click"/>.</summary>
public sealed class EngineViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly ClickerService _clicker;
    private readonly PickerService _picker;

    public EngineViewModel(SettingsService settings, ClickerService clicker, PickerService picker)
    {
        _settings = settings;
        _clicker = clicker;
        _picker = picker;
        Tiers = SpeedTiers.All.Select(t => new TierOption(this, t)).ToList();
        PickFixedPositionCommand = new AsyncRelayCommand(PickFixedPositionAsync, () => !_picker.IsPicking);
        SetTierCommand = new RelayCommand(p =>
        {
            if (p is SpeedTier tier) Tier = tier;
            else if (p is string s && Enum.TryParse<SpeedTier>(s, out var parsed)) Tier = parsed;
        });
        clicker.PositionCaptured += (_, _) => RefreshAll();
    }

    private ClickSettings C => _settings.Settings.Click;

    public IReadOnlyList<TierOption> Tiers { get; }

    public ICommand PickFixedPositionCommand { get; }

    public ICommand SetTierCommand { get; }

    // ------------------------------------------------------------------ Mode / button / activation
    public InputMode InputMode
    {
        get => C.InputMode;
        set => Update(C.InputMode, value, v => C.InputMode = v);
    }

    public MouseButton Button
    {
        get => C.Button;
        set => Update(C.Button, value, v => C.Button = v);
    }

    public ActivationMode Activation
    {
        get => C.Activation;
        set
        {
            if (Update(C.Activation, value, v => C.Activation = v)) _ = _clicker.ApplyHotkeysAsync();
        }
    }

    public string InputModeName => Loc.Instance[$"Mode.{C.InputMode}"];

    public string ButtonName => Loc.Instance[$"Button.{C.Button}"];

    public string ActivationName => Loc.Instance[$"Activation.{C.Activation}.Long"];

    public bool IsGlobalMode => C.InputMode == InputMode.Global;

    // ------------------------------------------------------------------ Speed
    public SpeedTier Tier
    {
        get => C.Tier;
        set
        {
            if (value == C.Tier) return;
            C.Tier = value;
            if (value != SpeedTier.Custom) C.TierCps = SpeedTiers.Get(value).DefaultCps;
            Changed();
            foreach (var t in Tiers) t.RefreshAll();
        }
    }

    public bool IsCustomTier => C.Tier == SpeedTier.Custom;

    public double TierMin => SpeedTiers.Get(C.Tier == SpeedTier.Custom ? SpeedTier.Normal : C.Tier).MinCps;

    public double TierMax => SpeedTiers.Get(C.Tier == SpeedTier.Custom ? SpeedTier.Normal : C.Tier).MaxCps;

    public double TierCps
    {
        get => C.TierCps;
        set
        {
            if (C.Tier == SpeedTier.Custom) return;
            Update(C.TierCps, Math.Round(SpeedTiers.Get(C.Tier).Clamp(value), 1), v => C.TierCps = v);
        }
    }

    public IntervalMode CustomMode
    {
        get => C.CustomMode;
        set => Update(C.CustomMode, value, v => C.CustomMode = v);
    }

    public double CustomCps
    {
        get => C.CustomCps;
        set => Update(C.CustomCps, Math.Clamp(value, SpeedTiers.HardMinCps, SpeedTiers.HardMaxCps), v => C.CustomCps = v);
    }

    /// <summary>Whole milliseconds of the custom interval.</summary>
    public long IntervalMilliseconds
    {
        get => C.CustomIntervalMicroseconds / 1000;
        set => SetInterval(Math.Max(0, value) * 1000 + C.CustomIntervalMicroseconds % 1000);
    }

    /// <summary>Additional microseconds (0–999) of the custom interval.</summary>
    public long IntervalMicroseconds
    {
        get => C.CustomIntervalMicroseconds % 1000;
        set => SetInterval(C.CustomIntervalMicroseconds / 1000 * 1000 + Math.Clamp(value, 0, 999));
    }

    public double MaxCps
    {
        get => C.MaxCps;
        set => Update(C.MaxCps, Math.Clamp(value, 1, SpeedTiers.HardMaxCps), v => C.MaxCps = v);
    }

    public bool RandomizeInterval
    {
        get => C.RandomizeInterval;
        set => Update(C.RandomizeInterval, value, v => C.RandomizeInterval = v);
    }

    public double JitterPercent
    {
        get => C.JitterPercent;
        set => Update(C.JitterPercent, Math.Round(Math.Clamp(value, 0, 50)), v => C.JitterPercent = v);
    }

    public double HoldDurationMs
    {
        get => C.HoldDurationMs;
        set => Update(C.HoldDurationMs, Math.Clamp(value, 0, 10_000), v => C.HoldDurationMs = v);
    }

    /// <summary>Resolved target rate and interval, e.g. "45 CPS · interval 22.222 ms".</summary>
    public string Summary
    {
        get
        {
            var cps = C.ResolveTargetCps();
            var intervalMs = 1000.0 / cps;
            var text = Loc.Instance.Format("Engine.Summary", cps, intervalMs);
            if (C.HoldDurationMs > intervalMs * 0.8) text += " · " + Loc.Instance["Engine.HoldClamped"];
            return text;
        }
    }

    public bool IsAboveCeiling => C.Tier == SpeedTier.Custom
        ? (C.CustomMode == IntervalMode.ClicksPerSecond ? C.CustomCps : 1e6 / C.CustomIntervalMicroseconds) > C.MaxCps + 1e-9
        : SpeedTiers.Get(C.Tier).Clamp(C.TierCps) > C.MaxCps + 1e-9;

    // ------------------------------------------------------------------ Limits
    public bool ClickLimitEnabled
    {
        get => C.ClickLimitEnabled;
        set => Update(C.ClickLimitEnabled, value, v => C.ClickLimitEnabled = v);
    }

    public long ClickLimit
    {
        get => C.ClickLimit;
        set => Update(C.ClickLimit, Math.Clamp(value, 1, 1_000_000_000_000L), v => C.ClickLimit = v);
    }

    public bool TimeLimitEnabled
    {
        get => C.TimeLimitEnabled;
        set => Update(C.TimeLimitEnabled, value, v => C.TimeLimitEnabled = v);
    }

    public double TimeLimitSeconds
    {
        get => C.TimeLimitSeconds;
        set => Update(C.TimeLimitSeconds, Math.Clamp(value, 0.1, 7 * 24 * 3600), v => C.TimeLimitSeconds = v);
    }

    public double StartDelaySeconds
    {
        get => C.StartDelaySeconds;
        set => Update(C.StartDelaySeconds, Math.Clamp(value, 0, 3600), v => C.StartDelaySeconds = v);
    }

    // ------------------------------------------------------------------ Global mode
    public bool FixedPositionEnabled
    {
        get => C.FixedPositionEnabled;
        set => Update(C.FixedPositionEnabled, value, v => C.FixedPositionEnabled = v);
    }

    public int FixedX
    {
        get => C.FixedX;
        set => Update(C.FixedX, value, v => C.FixedX = v);
    }

    public int FixedY
    {
        get => C.FixedY;
        set => Update(C.FixedY, value, v => C.FixedY = v);
    }

    public bool FailSafeEnabled
    {
        get => C.FailSafeEnabled;
        set => Update(C.FailSafeEnabled, value, v => C.FailSafeEnabled = v);
    }

    public bool SkipOwnWindows
    {
        get => C.SkipOwnWindows;
        set => Update(C.SkipOwnWindows, value, v => C.SkipOwnWindows = v);
    }

    private void SetInterval(long microseconds)
    {
        microseconds = Math.Clamp(microseconds, 1_000, 3_600_000_000L);
        if (microseconds == C.CustomIntervalMicroseconds)
        {
            OnPropertyChanged(nameof(IntervalMilliseconds));
            OnPropertyChanged(nameof(IntervalMicroseconds));
            return;
        }

        C.CustomIntervalMicroseconds = microseconds;
        Changed();
    }

    private async Task PickFixedPositionAsync()
    {
        var point = await _picker.PickAsync();
        if (point is not { } p) return;
        C.FixedPositionEnabled = true;
        C.FixedX = p.X;
        C.FixedY = p.Y;
        Changed();
    }

    private bool Update<T>(T current, T value, Action<T> apply)
    {
        if (EqualityComparer<T>.Default.Equals(current, value))
        {
            RefreshAll(); // a clamped value must be shown again
            return false;
        }

        apply(value);
        Changed();
        return true;
    }

    private void Changed()
    {
        _settings.MarkDirty();
        RefreshAll();
    }
}
