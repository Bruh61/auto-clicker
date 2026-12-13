using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using AutoClicker.App.ViewModels;
using AutoClicker.Core.Configuration;
using AutoClicker.WindowsIntegration.Shell;

namespace AutoClicker.App.Views;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly uint _showMessage;

    public MainWindow(MainViewModel viewModel, AppSettings settings, uint showMessage)
    {
        InitializeComponent();
        DataContext = viewModel;
        _settings = settings;
        _showMessage = showMessage;
        RestorePlacement();
        StateChanged += (_, _) => OnStateChanged();
    }

    /// <summary>Set by the application when the window may really close (exit from tray menu, shutdown).</summary>
    public bool AllowClose { get; set; }

    /// <summary>Hidden into the tray (minimize/close to tray).</summary>
    public event EventHandler? HiddenToTray;

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; // bring to front even if another app is in the foreground
        Topmost = _settings.Interface.AlwaysOnTop;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        WindowAppearance.ApplyDarkChrome(handle, 0x00352F2A); // BGR of #2A2F35
        HwndSource.FromHwnd(handle)?.AddHook(WndProc);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SavePlacement();
        if (!AllowClose && _settings.Interface.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
            return;
        }

        base.OnClosing(e);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if ((uint)msg == _showMessage)
        {
            ShowFromTray();
            handled = true;
        }

        return 0;
    }

    private void OnStateChanged()
    {
        // With WindowChrome a maximized window extends beyond the screen by the resize border.
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        MaxIcon.Data = Geometry.Parse(WindowState == WindowState.Maximized
            ? "M2.5,0.5 H9.5 V7.5 M0.5,2.5 H7.5 V9.5 H0.5 Z"
            : "M0.5,0.5 H9.5 V9.5 H0.5 Z");

        if (WindowState == WindowState.Minimized && _settings.Interface.MinimizeToTray)
        {
            Hide();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void RestorePlacement()
    {
        var p = _settings.Placement;
        Width = Math.Max(MinWidth, p.Width);
        Height = Math.Max(MinHeight, p.Height);
        if (!double.IsNaN(p.Left) && !double.IsNaN(p.Top))
        {
            // Only restore when the window would be visible on the current desktop.
            var visible = p.Left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100
                          && p.Top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100
                          && p.Left + Width > SystemParameters.VirtualScreenLeft + 100
                          && p.Top > SystemParameters.VirtualScreenTop - 10;
            if (visible)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = p.Left;
                Top = p.Top;
            }
        }

        if (p.Maximized) WindowState = WindowState.Maximized;
    }

    private void SavePlacement()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.IsEmpty) return;
        _settings.Placement.Left = bounds.Left;
        _settings.Placement.Top = bounds.Top;
        _settings.Placement.Width = bounds.Width;
        _settings.Placement.Height = bounds.Height;
        _settings.Placement.Maximized = WindowState == WindowState.Maximized;
    }
}
