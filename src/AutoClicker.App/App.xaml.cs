using System.Windows;
using System.Windows.Threading;
using AutoClicker.App.Controls;
using AutoClicker.App.Localization;
using AutoClicker.App.Services;
using AutoClicker.App.ViewModels;
using AutoClicker.App.Views;
using AutoClicker.Core.Diagnostics;
using AutoClicker.Core.Engine;
using AutoClicker.Infrastructure;
using AutoClicker.WindowsIntegration.Hotkeys;
using AutoClicker.WindowsIntegration.Shell;
using AutoClicker.WindowsIntegration.SystemInfo;
using AutoClicker.WindowsIntegration.Timing;
using AutoClicker.WindowsIntegration.Windows;

namespace AutoClicker.App;

/// <summary>Composition root: creates all services, wires global error handling and owns the shutdown sequence.</summary>
public partial class App : Application
{
    private const string Category = "App";

    private SingleInstance? _instance;
    private FileLogger? _logger;
    private PerformanceMonitor? _performance;
    private ClickEngine? _engine;
    private HotkeyManager? _hotkeys;
    private ClickerService? _clicker;
    private SettingsService? _settings;
    private TrayService? _tray;
    private MainWindow? _window;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instance = new SingleInstance("AdvancedAutoClicker");
        if (!_instance.IsFirstInstance)
        {
            _instance.SignalFirstInstance();
            Shutdown(0);
            return;
        }

        var paths = AppPaths.Detect();
        paths.EnsureCreated();
        _logger = new FileLogger(paths.LogsDirectory);
        _logger.Info(Category, "Starting", new Dictionary<string, object?>
        {
            ["version"] = typeof(App).Assembly.GetName().Version?.ToString(),
            ["os"] = Environment.OSVersion.VersionString,
            ["portable"] = paths.IsPortable,
        });
        InstallErrorHandlers();

        var settingsManager = new SettingsManager(paths, _logger);
        var appSettings = settingsManager.Load();
        Loc.Instance.SetLanguage(appSettings.Interface.Language);

        _settings = new SettingsService(settingsManager, appSettings);
        _performance = new PerformanceMonitor();
        _engine = new ClickEngine(new HighResolutionWaiterFactory(), _performance, _logger);
        _hotkeys = new HotkeyManager(_logger);
        var windows = new WindowManager();
        _clicker = new ClickerService(_settings, _engine, _hotkeys, windows, _logger, Dispatcher);
        var picker = new PickerService(_clicker, windows);
        var dialogs = new DialogService();

        var main = new MainViewModel(
            _clicker,
            new StatusViewModel(_clicker, _performance),
            new EngineViewModel(_settings, _clicker, picker),
            new WindowModeViewModel(_settings, _clicker, windows, picker, _logger),
            new ProfilesViewModel(_settings, new ProfileManager(paths, _logger), _clicker, dialogs, paths, _logger),
            new SettingsViewModel(_settings, _clicker, dialogs, paths));

        _clicker.EnsureTarget();
        HotkeyBox.RecordingChanged += (_, recording) => _ = _clicker.SuspendHotkeysAsync(recording);

        _window = new MainWindow(main, appSettings, _instance.ShowMessage);
        MainWindow = _window;
        _window.Closed += (_, _) => ExitApplication();
        _tray = new TrayService(_window, main, ExitApplication);

        _ = InitializeHotkeysAsync(main);

        if (appSettings.Interface.StartMinimized && (appSettings.Interface.MinimizeToTray || appSettings.Interface.CloseToTray))
        {
            // Stay in the tray; the window is created so the HWND exists for single-instance activation.
            _window.Show();
            _window.Hide();
        }
        else
        {
            _window.Show();
        }
    }

    private async Task InitializeHotkeysAsync(MainViewModel main)
    {
        await _clicker!.ApplyHotkeysAsync();
        var failed = _clicker.HotkeyStatus.Where(s => s.Value is HotkeyRegistrationStatus.AlreadyInUse or HotkeyRegistrationStatus.Failed).ToList();
        if (failed.Count > 0) main.Show(new ServiceMessage(MessageSeverity.Warning, Loc.Instance["Msg.HotkeyConflict"]));
    }

    /// <summary>Orderly shutdown: stop clicking first, then persist, then release OS resources.</summary>
    public void ExitApplication()
    {
        if (_exiting) return;
        _exiting = true;
        _logger?.Info(Category, "Exiting");

        try
        {
            _engine?.Stop(StopReason.ApplicationExit, TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            _logger?.Error(Category, "Stopping engine on exit failed", ex);
        }

        if (_window is not null)
        {
            _window.AllowClose = true;
            if (_window.IsLoaded) _window.Close();
        }

        _settings?.SaveNow();
        _tray?.Dispose();
        _clicker?.Dispose();
        _hotkeys?.Dispose();
        _engine?.Dispose();
        _performance?.Dispose();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _logger?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void InstallErrorHandlers()
    {
        // UI thread: log, stop clicking, keep the app alive.
        DispatcherUnhandledException += (_, e) =>
        {
            EmergencyStop("Unhandled UI exception", e.Exception);
            e.Handled = true;
            try
            {
                new DialogService().ShowError(Loc.Instance["Error.Title"], Loc.Instance.Format("Error.Text", e.Exception.Message));
            }
            catch (Exception)
            {
                // Showing the dialog must not cause another failure loop.
            }
        };

        // Any other thread: the process may terminate – make sure no input keeps running.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => EmergencyStop("Unhandled exception", e.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _logger?.Error(Category, "Unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }

    private void EmergencyStop(string message, Exception? ex)
    {
        _logger?.Log(LogLevel.Critical, Category, message, ex);
        try
        {
            _engine?.RequestStop(StopReason.Fault, ex?.Message);
        }
        catch (Exception)
        {
        }
    }
}
