using AutoClicker.Core.Abstractions;

namespace AutoClicker.Core.Configuration;

public enum ActivationMode
{
    /// <summary>Hotkey press starts, next press stops.</summary>
    Toggle,

    /// <summary>Clicks only while the hotkey is held down.</summary>
    Hold,
}

public enum IntervalMode
{
    ClicksPerSecond,
    Interval,
}

public enum PrecisionMode
{
    /// <summary>High-resolution timer only. Lowest CPU usage.</summary>
    Efficient,

    /// <summary>Timer plus a short busy-wait (0.25 ms) before each click.</summary>
    Balanced,

    /// <summary>Timer plus a longer busy-wait (1 ms). Most even intervals, highest CPU usage.</summary>
    Precise,
}

/// <summary>Everything that defines how clicks are produced. Part of profiles.</summary>
public sealed class ClickSettings
{
    public InputMode InputMode { get; set; } = InputMode.Global;
    public MouseButton Button { get; set; } = MouseButton.Left;
    public SpeedTier Tier { get; set; } = SpeedTier.Normal;

    /// <summary>Rate within the selected (non-custom) tier.</summary>
    public double TierCps { get; set; } = 10;

    public IntervalMode CustomMode { get; set; } = IntervalMode.ClicksPerSecond;
    public double CustomCps { get; set; } = 25;

    /// <summary>Custom interval in microseconds (1 000 µs = 1 ms).</summary>
    public long CustomIntervalMicroseconds { get; set; } = 40_000;

    /// <summary>User-defined ceiling applied on top of every tier.</summary>
    public double MaxCps { get; set; } = 500;

    public bool RandomizeInterval { get; set; }

    /// <summary>Maximum deviation of each interval in percent (± around the mean).</summary>
    public double JitterPercent { get; set; } = 15;

    /// <summary>Time between button down and up. 0 = as fast as possible.</summary>
    public double HoldDurationMs { get; set; }

    public ActivationMode Activation { get; set; } = ActivationMode.Toggle;

    public bool ClickLimitEnabled { get; set; }
    public long ClickLimit { get; set; } = 1000;

    public bool TimeLimitEnabled { get; set; }
    public double TimeLimitSeconds { get; set; } = 60;

    public double StartDelaySeconds { get; set; }

    // --- Global mode ---------------------------------------------------------
    public bool FixedPositionEnabled { get; set; }
    public int FixedX { get; set; }
    public int FixedY { get; set; }

    /// <summary>Stop when the user moves the mouse away from the fixed position.</summary>
    public bool FailSafeEnabled { get; set; } = true;

    /// <summary>Do not click while the cursor is over this application's own windows.</summary>
    public bool SkipOwnWindows { get; set; } = true;

    public ClickSettings Clone() => (ClickSettings)MemberwiseClone();

    /// <summary>Target rate after tier, custom values and the max-CPS ceiling were applied.</summary>
    public double ResolveTargetCps()
    {
        double cps;
        if (Tier == SpeedTier.Custom)
        {
            cps = CustomMode == IntervalMode.ClicksPerSecond
                ? CustomCps
                : 1_000_000.0 / Math.Max(1, CustomIntervalMicroseconds);
        }
        else
        {
            cps = SpeedTiers.Get(Tier).Clamp(TierCps);
        }

        var ceiling = Math.Clamp(MaxCps, SpeedTiers.HardMinCps, SpeedTiers.HardMaxCps);
        return Math.Clamp(cps, SpeedTiers.HardMinCps, ceiling);
    }

    /// <summary>Brings every value into its valid range (after loading untrusted files or user input).</summary>
    public void Normalize()
    {
        if (!Enum.IsDefined(InputMode)) InputMode = InputMode.Global;
        if (!Enum.IsDefined(Button)) Button = MouseButton.Left;
        if (!Enum.IsDefined(Tier)) Tier = SpeedTier.Normal;
        if (!Enum.IsDefined(CustomMode)) CustomMode = IntervalMode.ClicksPerSecond;
        if (!Enum.IsDefined(Activation)) Activation = ActivationMode.Toggle;

        if (Tier != SpeedTier.Custom) TierCps = Finite(TierCps, SpeedTiers.Get(Tier).DefaultCps, SpeedTiers.Get(Tier).MinCps, SpeedTiers.Get(Tier).MaxCps);
        CustomCps = Finite(CustomCps, 25, SpeedTiers.HardMinCps, SpeedTiers.HardMaxCps);
        CustomIntervalMicroseconds = Math.Clamp(CustomIntervalMicroseconds, 1_000, 3_600_000_000L);
        MaxCps = Finite(MaxCps, 500, 1, SpeedTiers.HardMaxCps);
        JitterPercent = Finite(JitterPercent, 15, 0, 50);
        HoldDurationMs = Finite(HoldDurationMs, 0, 0, 10_000);
        ClickLimit = Math.Clamp(ClickLimit, 1, 1_000_000_000_000L);
        TimeLimitSeconds = Finite(TimeLimitSeconds, 60, 0.1, 7 * 24 * 3600);
        StartDelaySeconds = Finite(StartDelaySeconds, 0, 0, 3600);
    }

    private static double Finite(double value, double fallback, double min, double max)
        => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

/// <summary>Identifies a window across restarts (handles are not stable).</summary>
public sealed class TargetWindowDescriptor
{
    public string ProcessName { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string Title { get; set; } = "";

    public TargetWindowDescriptor Clone() => (TargetWindowDescriptor)MemberwiseClone();
}

/// <summary>Window Mode configuration. Part of profiles.</summary>
public sealed class TargetSettings
{
    public WindowDeliveryMethod Delivery { get; set; } = WindowDeliveryMethod.PostMessage;
    public TargetWindowDescriptor? Window { get; set; }

    /// <summary>Click position in client pixels of the top-level target window.</summary>
    public int ClientX { get; set; } = 100;
    public int ClientY { get; set; } = 100;

    /// <summary>Client size when the position was picked; used for <see cref="ScaleWithWindowSize"/>.</summary>
    public int ReferenceWidth { get; set; }
    public int ReferenceHeight { get; set; }

    /// <summary>Keep the position proportional when the window is resized.</summary>
    public bool ScaleWithWindowSize { get; set; }

    /// <summary>Send WM_MOUSEMOVE before each click (needed by controls with hover tracking).</summary>
    public bool SendMouseMove { get; set; } = true;

    /// <summary>
    /// Real-cursor method: click only while the screen color at the click point matches <see cref="ColorCheckRgb"/>
    /// (for example a button that only appears at certain times).
    /// </summary>
    public bool ColorCheckEnabled { get; set; }

    /// <summary>Reference color as 0xRRGGBB; null while no color was captured.</summary>
    public int? ColorCheckRgb { get; set; }

    /// <summary>Allowed difference per color channel (0–255).</summary>
    public int ColorTolerance { get; set; } = ColorCheck.DefaultTolerance;

    public const int MaxSequenceSteps = 50;

    /// <summary>Click the <see cref="Sequence"/> steps in order (then start over) instead of the single click point.</summary>
    public bool SequenceEnabled { get; set; }

    public List<ClickSequenceStep> Sequence { get; set; } = [];

    /// <summary>True when a run uses the sequence: enabled and at least one step.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UsesSequence => SequenceEnabled && Sequence.Count > 0;

    /// <summary>Settings for one step: its position and its own color check; everything else is shared.</summary>
    public TargetSettings ForStep(ClickSequenceStep step)
    {
        var copy = Clone();
        copy.ClientX = step.ClientX;
        copy.ClientY = step.ClientY;
        copy.ColorCheckEnabled = step.ColorRgb is not null;
        copy.ColorCheckRgb = step.ColorRgb;
        copy.SequenceEnabled = false;
        copy.Sequence = [];
        return copy;
    }

    public TargetSettings Clone()
    {
        var copy = (TargetSettings)MemberwiseClone();
        copy.Window = Window?.Clone();
        copy.Sequence = (Sequence ?? []).Select(step => step.Clone()).ToList();
        return copy;
    }

    public void Normalize()
    {
        if (!Enum.IsDefined(Delivery)) Delivery = WindowDeliveryMethod.PostMessage;
        ClientX = Math.Clamp(ClientX, -32768, 32767);
        ClientY = Math.Clamp(ClientY, -32768, 32767);
        ReferenceWidth = Math.Max(0, ReferenceWidth);
        ReferenceHeight = Math.Max(0, ReferenceHeight);
        if (ColorCheckRgb is < 0 or > 0xFFFFFF) ColorCheckRgb = null;
        ColorTolerance = Math.Clamp(ColorTolerance, 0, 255);
        Sequence = (Sequence ?? []).Where(step => step is not null).Take(MaxSequenceSteps).ToList();
        foreach (var step in Sequence) step.Normalize();
    }

    /// <summary>Click position for the current client size.</summary>
    public PixelPoint ResolveClientPoint(int clientWidth, int clientHeight)
    {
        if (ScaleWithWindowSize && ReferenceWidth > 0 && ReferenceHeight > 0 && clientWidth > 0 && clientHeight > 0)
        {
            return new PixelPoint(
                (int)Math.Round(ClientX * (double)clientWidth / ReferenceWidth),
                (int)Math.Round(ClientY * (double)clientHeight / ReferenceHeight));
        }

        return new PixelPoint(ClientX, ClientY);
    }
}

public sealed class HotkeySettings
{
    private const int VK_F6 = 0x75, VK_F7 = 0x76, VK_F8 = 0x77;

    /// <summary>Start/stop (toggle mode) or click-while-held (hold mode).</summary>
    public Hotkey StartStop { get; set; } = new(VK_F6, HotkeyModifiers.None);

    /// <summary>Always stops, never starts.</summary>
    public Hotkey EmergencyStop { get; set; } = new(VK_F7, HotkeyModifiers.None);

    /// <summary>Stores the current cursor position as click position (global fixed position / window target).</summary>
    public Hotkey CapturePosition { get; set; } = new(VK_F8, HotkeyModifiers.None);
}

public sealed class PerformanceSettings
{
    public PrecisionMode Precision { get; set; } = PrecisionMode.Balanced;

    /// <summary>Throttle and pause the engine when the system CPU is saturated.</summary>
    public bool LoadProtectionEnabled { get; set; } = true;

    public int CpuThresholdPercent { get; set; } = 90;

    /// <summary>Pause while the target window does not respond, resume when it does.</summary>
    public bool PauseOnUnresponsive { get; set; } = true;

    /// <summary>Stop when the target stays unresponsive this long.</summary>
    public int UnresponsiveStopSeconds { get; set; } = 10;

    /// <summary>Stop after this many failed clicks in a row.</summary>
    public int MaxConsecutiveErrors { get; set; } = 25;

    public void Normalize()
    {
        if (!Enum.IsDefined(Precision)) Precision = PrecisionMode.Balanced;
        CpuThresholdPercent = Math.Clamp(CpuThresholdPercent, 50, 100);
        UnresponsiveStopSeconds = Math.Clamp(UnresponsiveStopSeconds, 1, 600);
        MaxConsecutiveErrors = Math.Clamp(MaxConsecutiveErrors, 1, 10_000);
    }

    public TimeSpan SpinThreshold => Precision switch
    {
        PrecisionMode.Efficient => TimeSpan.Zero,
        PrecisionMode.Precise => TimeSpan.FromMilliseconds(1),
        _ => TimeSpan.FromMicroseconds(250),
    };
}

public sealed class WindowDetectionSettings
{
    public bool IncludeUntitled { get; set; }
    public bool IncludeToolWindows { get; set; }

    /// <summary>Find the target again by process/class/title when its handle became invalid (e.g. after restart).</summary>
    public bool AutoReacquire { get; set; } = true;
}

public sealed class InterfaceSettings
{
    public string Language { get; set; } = "de";
    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool StartMinimized { get; set; }
    public bool Animations { get; set; } = true;
}

public sealed class WindowPlacementSettings
{
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 1180;
    public double Height { get; set; } = 760;
    public bool Maximized { get; set; }
}

/// <summary>Root of the persisted application state ("last settings").</summary>
public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public ClickSettings Click { get; set; } = new();
    public TargetSettings Target { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public PerformanceSettings Performance { get; set; } = new();
    public WindowDetectionSettings WindowDetection { get; set; } = new();
    public InterfaceSettings Interface { get; set; } = new();
    public WindowPlacementSettings Placement { get; set; } = new();
    public string? ActiveProfile { get; set; }

    public void Normalize()
    {
        Click ??= new();
        Target ??= new();
        Hotkeys ??= new();
        Performance ??= new();
        WindowDetection ??= new();
        Interface ??= new();
        Placement ??= new();
        Click.Normalize();
        Target.Normalize();
        Performance.Normalize();
        if (Interface.Language is not ("de" or "en")) Interface.Language = "de";
    }
}

/// <summary>A named, shareable click configuration.</summary>
public sealed class Profile
{
    public string Name { get; set; } = "";
    public DateTimeOffset Modified { get; set; } = DateTimeOffset.Now;
    public ClickSettings Click { get; set; } = new();
    public TargetSettings Target { get; set; } = new();

    public void Normalize()
    {
        Click ??= new();
        Target ??= new();
        Click.Normalize();
        Target.Normalize();
    }
}
