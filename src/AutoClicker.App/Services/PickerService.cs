using System.Windows;
using AutoClicker.App.Views;
using AutoClicker.Core.Abstractions;
using AutoClicker.WindowsIntegration.Shell;
using AutoClicker.WindowsIntegration.Windows;

namespace AutoClicker.App.Services;

/// <summary>
/// Interactive point selection: hides the main window, shows a click-through hint next to the cursor (with the window
/// under it), and returns the screen point of the next physical left click. Right click or Esc cancels.
/// </summary>
public sealed class PickerService(ClickerService clicker, WindowManager windows)
{
    private ScreenPointPicker? _picker;

    public bool IsPicking => _picker?.IsPicking == true;

    public async Task<PixelPoint?> PickAsync()
    {
        if (IsPicking) return null;
        var main = Application.Current.MainWindow;
        var previousState = main?.WindowState ?? WindowState.Normal;
        main?.Hide();

        var overlay = new PickerOverlay();
        overlay.Show();
        _picker ??= new ScreenPointPicker();

        void OnMoved(object? sender, PixelPoint p)
        {
            var root = WindowManager.GetRootWindowFromPoint(p);
            var title = root == 0 ? "" : windows.GetInfo(root)?.Title ?? "";
            overlay.Update(p, title, WindowManager.BelongsToCurrentProcess(root));
        }

        void OnCancel(object? sender, EventArgs e) => _picker?.Cancel();

        _picker.Moved += OnMoved;
        clicker.PickerCancelRequested += OnCancel;
        await clicker.SetPickerCancelHotkeyAsync(true);
        OnMoved(null, WindowManager.GetCursorPosition());
        try
        {
            return await _picker.PickAsync();
        }
        finally
        {
            _picker.Moved -= OnMoved;
            clicker.PickerCancelRequested -= OnCancel;
            await clicker.SetPickerCancelHotkeyAsync(false);
            overlay.Close();
            if (main is not null)
            {
                main.Show();
                main.WindowState = previousState == WindowState.Minimized ? WindowState.Normal : previousState;
                main.Activate();
            }
        }
    }
}
