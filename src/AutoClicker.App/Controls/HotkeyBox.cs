using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AutoClicker.App.Localization;
using AutoClicker.Core.Configuration;

namespace AutoClicker.App.Controls;

/// <summary>
/// Records a key combination when focused. Backspace/Delete clears, Escape leaves the field unchanged.
/// Global hotkeys are suspended while recording (see <see cref="RecordingChanged"/>), otherwise the current hotkey
/// would be swallowed by Windows before this control sees it.
/// </summary>
public sealed class HotkeyBox : TextBox
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(
        nameof(Hotkey), typeof(Hotkey), typeof(HotkeyBox),
        new FrameworkPropertyMetadata(Hotkey.None, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((HotkeyBox)d).UpdateText()));

    public static event EventHandler<bool>? RecordingChanged;

    public HotkeyBox()
    {
        // Implicit styles do not apply to subclasses; reuse the app's TextBox look.
        SetResourceReference(StyleProperty, typeof(TextBox));
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        Cursor = Cursors.Hand;
        UpdateText();
        Loc.Instance.LanguageChanged += (_, _) => UpdateText();
    }

    public Hotkey Hotkey
    {
        get => (Hotkey)GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    public static string Format(Hotkey hotkey)
    {
        if (hotkey.IsEmpty) return Loc.Instance["Hotkey.None"];
        var parts = ModifierParts(hotkey.Modifiers);
        var key = KeyInterop.KeyFromVirtualKey(hotkey.VirtualKey);
        parts.Add(key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            Key.None => $"VK 0x{hotkey.VirtualKey:X2}",
            _ => key.ToString(),
        });
        return string.Join(" + ", parts);
    }

    private static List<string> ModifierParts(HotkeyModifiers modifiers)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add(Loc.Instance.Language == "de" ? "Strg" : "Ctrl");
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add(Loc.Instance.Language == "de" ? "Umschalt" : "Shift");
        if (modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        return parts;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        Text = Loc.Instance["Hotkey.Recording"];
        RecordingChanged?.Invoke(this, true);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        UpdateText();
        RecordingChanged?.Invoke(this, false);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Escape:
            case Key.Tab:
                MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                return;
            case Key.Back:
            case Key.Delete:
                Hotkey = Hotkey.None;
                MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                return;
            case Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin
                or Key.ImeProcessed or Key.DeadCharProcessed or Key.None:
                Text = string.Join(" + ", ModifierParts(CurrentModifiers())) + " + …";
                return;
        }

        Hotkey = new Hotkey(KeyInterop.VirtualKeyFromKey(key), CurrentModifiers());
        MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
    }

    private static HotkeyModifiers CurrentModifiers()
    {
        var m = HotkeyModifiers.None;
        var k = Keyboard.Modifiers;
        if (k.HasFlag(ModifierKeys.Control)) m |= HotkeyModifiers.Control;
        if (k.HasFlag(ModifierKeys.Alt)) m |= HotkeyModifiers.Alt;
        if (k.HasFlag(ModifierKeys.Shift)) m |= HotkeyModifiers.Shift;
        if (k.HasFlag(ModifierKeys.Windows)) m |= HotkeyModifiers.Win;
        return m;
    }

    private void UpdateText()
    {
        if (!IsKeyboardFocused) Text = Format(Hotkey);
    }
}
