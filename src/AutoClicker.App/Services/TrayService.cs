using System.Windows;
using System.Windows.Controls;
using AutoClicker.App.Localization;
using AutoClicker.App.ViewModels;
using AutoClicker.App.Views;
using AutoClicker.WindowsIntegration.Shell;

namespace AutoClicker.App.Services;

/// <summary>Notification-area icon with context menu (show, start/stop, exit) and status tooltip.</summary>
public sealed class TrayService : IDisposable
{
    private readonly TrayIcon _icon;
    private readonly MainWindow _window;
    private readonly MainViewModel _vm;
    private readonly System.Windows.Threading.DispatcherTimer _tooltipTimer;
    private string _lastTooltip = "";

    public TrayService(MainWindow window, MainViewModel vm, Action exit)
    {
        _window = window;
        _vm = vm;
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;
        using var ms = new System.IO.MemoryStream();
        stream.CopyTo(ms);
        _icon = new TrayIcon(IconLoader.FromIco(ms.ToArray(), IconLoader.SmallIconSize), "Advanced Auto Clicker");
        _icon.Activated += (_, _) => window.ShowFromTray();
        _icon.ContextMenuRequested += (_, _) => ShowMenu(exit);
        _icon.Show();

        window.HiddenToTray += (_, _) =>
        {
            if (!_hintShown)
            {
                _hintShown = true;
                _icon.ShowBalloon("Advanced Auto Clicker", Loc.Instance["Tray.StillRunning"]);
            }
        };
        vm.BackgroundNotification += (_, m) =>
        {
            if (!window.IsVisible && m.Severity != MessageSeverity.Info) _icon.ShowBalloon("Advanced Auto Clicker", m.Text, warning: true);
        };

        _tooltipTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tooltipTimer.Tick += (_, _) =>
        {
            var text = vm.Status.TrayText;
            if (text == _lastTooltip) return;
            _lastTooltip = text;
            _icon.SetTooltip(text);
        };
        _tooltipTimer.Start();
    }

    private bool _hintShown;

    private void ShowMenu(Action exit)
    {
        var loc = Loc.Instance;
        var menu = new ContextMenu();
        menu.Items.Add(Item(loc["Tray.Show"], () => _window.ShowFromTray()));
        menu.Items.Add(Item(_vm.Status.IsActive ? loc["Action.Stop"] : loc["Action.Start"], () => _vm.ToggleCommand.Execute(null)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(loc["Tray.Exit"], exit));
        _icon.PrepareForMenu();
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    public void Dispose()
    {
        _tooltipTimer.Stop();
        _icon.Dispose();
    }
}
