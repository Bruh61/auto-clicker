using AutoClicker.Core.Abstractions;
using System.Windows.Input;
using System.Windows.Threading;
using AutoClicker.App.Localization;
using AutoClicker.App.Mvvm;
using AutoClicker.App.Services;
using AutoClicker.Core.Engine;

namespace AutoClicker.App.ViewModels;

public enum Page
{
    Dashboard,
    Engine,
    Window,
    Profiles,
    Settings,
}

public sealed class MainViewModel : ObservableObject
{
    private readonly ClickerService _clicker;
    private readonly DispatcherTimer _notificationTimer;
    private Page _page = Page.Dashboard;
    private ServiceMessage? _notification;

    public MainViewModel(ClickerService clicker, StatusViewModel status, EngineViewModel engine, WindowModeViewModel window,
        ProfilesViewModel profiles, SettingsViewModel settings)
    {
        _clicker = clicker;
        Status = status;
        Engine = engine;
        Window = window;
        Profiles = profiles;
        Settings = settings;

        ToggleCommand = new RelayCommand(() => _clicker.Toggle());
        StopCommand = new RelayCommand(() => _clicker.Stop(StopReason.User));
        NavigateCommand = new RelayCommand(p =>
        {
            if (p is Page page) CurrentPage = page;
            else if (p is string s && Enum.TryParse<Page>(s, out var parsed)) CurrentPage = parsed;
        });
        DismissNotificationCommand = new RelayCommand(() => Notification = null);

        _notificationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _notificationTimer.Tick += (_, _) =>
        {
            _notificationTimer.Stop();
            Notification = null;
        };

        engine.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(EngineViewModel.InputMode) or null or "") OnPropertyChanged(nameof(UsesRealMouse)); };
        window.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(WindowModeViewModel.SelectedDelivery) or null or "") OnPropertyChanged(nameof(UsesRealMouse)); };

        clicker.Message += (_, m) => Show(m);
        clicker.EngineStateChanged += (_, e) => OnEngineState(e);
        profiles.ProfileApplied += (_, _) => RefreshEverything();
        settings.SettingsReset += (_, _) => RefreshEverything();
        Loc.Instance.LanguageChanged += (_, _) => RefreshEverything();
    }

    public StatusViewModel Status { get; }

    /// <summary>True when clicking takes over the real mouse (Global Mode, or Window Mode with the real-cursor method).</summary>
    public bool UsesRealMouse => Engine.InputMode == InputMode.Global ||
                                 _clicker.Settings.Target.Delivery == WindowDeliveryMethod.RealCursor;
    public EngineViewModel Engine { get; }
    public WindowModeViewModel Window { get; }
    public ProfilesViewModel Profiles { get; }
    public SettingsViewModel Settings { get; }

    public ICommand ToggleCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand NavigateCommand { get; }
    public ICommand DismissNotificationCommand { get; }

    public Page CurrentPage
    {
        get => _page;
        set
        {
            if (!SetField(ref _page, value)) return;
            OnPropertyChanged(nameof(PageTitle));
            OnPropertyChanged(nameof(PageSubtitle));
            if (value == Page.Window) _ = Window.RefreshAsync();
            if (value == Page.Profiles) Profiles.Reload();
        }
    }

    public string PageTitle => Loc.Instance[$"Page.{_page}"];

    public string PageSubtitle => Loc.Instance[$"Page.{_page}.Subtitle"];

    public ServiceMessage? Notification
    {
        get => _notification;
        private set
        {
            SetField(ref _notification, value);
            OnPropertyChanged(nameof(NotificationKind));
        }
    }

    /// <summary>info | warn | error</summary>
    public string NotificationKind => _notification?.Severity switch
    {
        MessageSeverity.Error => "error",
        MessageSeverity.Warning => "warn",
        _ => "info",
    };

    /// <summary>Raised for messages that should also appear as tray balloon when the window is hidden.</summary>
    public event EventHandler<ServiceMessage>? BackgroundNotification;

    public void Show(ServiceMessage message)
    {
        Notification = message;
        _notificationTimer.Stop();
        _notificationTimer.Interval = TimeSpan.FromSeconds(message.Severity == MessageSeverity.Info ? 5 : 10);
        _notificationTimer.Start();
        BackgroundNotification?.Invoke(this, message);
    }

    private void OnEngineState(EngineStateChangedEventArgs e)
    {
        if (e.State != EngineState.Idle) return;
        var loc = Loc.Instance;
        var reason = loc[$"Stop.{e.StopReason}"];
        var text = string.IsNullOrEmpty(e.Detail) ? reason : $"{reason}: {e.Detail}";
        switch (e.StopReason)
        {
            case StopReason.User or StopReason.Hotkey or StopReason.ApplicationExit or StopReason.None:
                return;
            case StopReason.ClickLimitReached or StopReason.TimeLimitReached or StopReason.EmergencyStop:
                Show(new ServiceMessage(MessageSeverity.Info, loc.Format("Msg.Stopped", text)));
                break;
            default:
                Show(new ServiceMessage(MessageSeverity.Warning, loc.Format("Msg.Stopped", text)));
                break;
        }
    }

    private void RefreshEverything()
    {
        RefreshAll();
        Status.RefreshAll();
        Engine.RefreshAll();
        foreach (var t in Engine.Tiers) t.RefreshAll();
        Window.ReloadSequence();
        foreach (var o in Window.DeliveryOptions) o.RefreshAll();
        Window.Windows.Refresh();
        Profiles.Reload();
        Settings.RefreshAll();
        foreach (var h in Settings.Hotkeys) h.RefreshAll();
        foreach (var p in Settings.PrecisionOptions) p.RefreshAll();
    }
}
