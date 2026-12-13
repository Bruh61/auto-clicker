using System.Windows;
using System.Windows.Interop;
using AutoClicker.App.Localization;
using AutoClicker.Core.Abstractions;
using AutoClicker.WindowsIntegration.Shell;

namespace AutoClicker.App.Views;

/// <summary>Click-through hint that follows the cursor while a position is being picked.</summary>
public partial class PickerOverlay : Window
{
    private nint _handle;

    public PickerOverlay()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        WindowAppearance.MakeClickThrough(_handle);
    }

    public void Update(PixelPoint cursor, string windowTitle, bool ownWindow)
    {
        PointText.Text = $"X {cursor.X}   Y {cursor.Y}";
        WindowText.Text = ownWindow ? Loc.Instance["Picker.OwnWindow"]
            : string.IsNullOrWhiteSpace(windowTitle) ? Loc.Instance["Window.Untitled"] : windowTitle;
        if (_handle != 0) WindowAppearance.MoveTopmost(_handle, cursor.X + 22, cursor.Y + 22);
    }
}
