namespace AutoClicker.Core.Configuration;

/// <summary>Modifier flags; values match the Win32 MOD_* constants.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>A global hotkey: Win32 virtual-key code plus modifiers. VirtualKey 0 means "not assigned".</summary>
public readonly record struct Hotkey(int VirtualKey, HotkeyModifiers Modifiers)
{
    public static readonly Hotkey None = new(0, HotkeyModifiers.None);

    public bool IsEmpty => VirtualKey == 0;
}
