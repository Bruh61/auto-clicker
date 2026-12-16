using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using AutoClicker.App.Localization;
using AutoClicker.App.Mvvm;
using AutoClicker.App.Services;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.Core.Diagnostics;
using AutoClicker.WindowsIntegration.Input;
using AutoClicker.WindowsIntegration.Windows;

namespace AutoClicker.App.ViewModels;

public sealed class WindowItem(WindowInfo info) : ObservableObject
{
    public WindowInfo Info { get; } = info;
    public string Title => string.IsNullOrWhiteSpace(Info.Title) ? Loc.Instance["Window.Untitled"] : Info.Title;
    public string Subtitle => $"{Info.ProcessName}  ·  {Info.ClassName}";
    public string Initial => string.IsNullOrEmpty(Info.ProcessName) ? "?" : Info.ProcessName[..1].ToUpperInvariant();
}

public sealed class DeliveryOption(WindowDeliveryMethod method, Func<WindowDeliveryMethod> current, Action<DeliveryOption> select) : ObservableObject
{
    public WindowDeliveryMethod Method { get; } = method;

    /// <summary>Two-way so mouse, keyboard (arrow keys) and UI Automation selection all change the setting.</summary>
    public bool IsSelected
    {
        get => current() == Method;
        set
        {
            if (value) select(this);
        }
    }

    public string Name => Loc.Instance[$"Delivery.{Method}"];
    public string Description => Loc.Instance[$"Delivery.{Method}.Desc"];
}

/// <summary>Target window selection and Window Mode options.</summary>
public sealed class WindowModeViewModel : ObservableObject
{
    private const string Category = "WindowMode";

    private readonly SettingsService _settings;
    private readonly ClickerService _clicker;
    private readonly WindowManager _windows;
    private readonly PickerService _picker;
    private readonly IAppLogger _log;
    private readonly ObservableCollection<WindowItem> _items = [];
    private readonly DispatcherTimer _infoTimer;
    private string _filter = "";
    private WindowItem? _selected;
    private WindowInfo? _target;
    private WindowResponsiveness? _responsiveness;
    private string? _testResult;
    private bool _testOk;
    private bool _refreshing;
    private bool _probeRunning;

    public WindowModeViewModel(SettingsService settings, ClickerService clicker, WindowManager windows, PickerService picker, IAppLogger log)
    {
        _settings = settings;
        _clicker = clicker;
        _windows = windows;
        _picker = picker;
        _log = log;

        Windows = CollectionViewSource.GetDefaultView(_items);
        Windows.Filter = o => o is WindowItem w && Matches(w);
        DeliveryOptions = Enum.GetValues<WindowDeliveryMethod>()
            .Select(m => new DeliveryOption(m, () => T.Delivery, o => SelectedDelivery = o))
            .ToList();

        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !_refreshing);
        PickCommand = new AsyncRelayCommand(PickAsync, () => !_picker.IsPicking);
        TestClickCommand = new AsyncRelayCommand(TestClickAsync, () => _target is not null && !_clicker.Engine.IsActive);
        ClearTargetCommand = new RelayCommand(() =>
        {
            _clicker.SetTarget(null);
            Selected = null;
        });

        clicker.TargetChanged += (_, _) => UpdateTarget();
        clicker.PositionCaptured += (_, _) => RefreshAll();

        _infoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _infoTimer.Tick += (_, _) => UpdateTarget(probe: true);
        _infoTimer.Start();

        UpdateTarget();
        _ = RefreshAsync();
    }

    private TargetSettings T => _settings.Settings.Target;

    public ICollectionView Windows { get; }

    public IReadOnlyList<DeliveryOption> DeliveryOptions { get; }

    public ICommand RefreshCommand { get; }
    public ICommand PickCommand { get; }
    public ICommand TestClickCommand { get; }
    public ICommand ClearTargetCommand { get; }

    public int WindowCount => _items.Count;

    public string Filter
    {
        get => _filter;
        set
        {
            if (SetField(ref _filter, value)) Windows.Refresh();
        }
    }

    public WindowItem? Selected
    {
        get => _selected;
        set
        {
            if (!SetField(ref _selected, value) || value is null) return;
            if (value.Info.Handle == _clicker.TargetHandle) return;

            // A new window: keep the click position if it still fits, otherwise use the client centre.
            var info = _windows.GetInfo(value.Info.Handle) ?? value.Info;
            if (T.ClientX < 0 || T.ClientY < 0 || T.ClientX >= info.ClientWidth || T.ClientY >= info.ClientHeight)
            {
                T.ClientX = Math.Max(0, info.ClientWidth / 2);
                T.ClientY = Math.Max(0, info.ClientHeight / 2);
            }

            T.ReferenceWidth = info.ClientWidth;
            T.ReferenceHeight = info.ClientHeight;
            _clicker.SetTarget(info);
            TestResult = null;
        }
    }

    // ------------------------------------------------------------------ Target information
    public bool HasTarget => _target is not null;

    public bool HasStoredTarget => _target is null && T.Window is not null;

    public string StoredTargetText => T.Window is { } d ? Loc.Instance.Format("Window.StoredTarget", d.Title, d.ProcessName) : "";

    public string TargetTitle => _target is null ? Loc.Instance["Window.NoTarget"] : (string.IsNullOrWhiteSpace(_target.Title) ? Loc.Instance["Window.Untitled"] : _target.Title);

    public string TargetProcess => _target is null ? "–" : $"{_target.ProcessName}  (PID {_target.ProcessId})";

    public string TargetClass => _target?.ClassName ?? "–";

    public string TargetHandle => _target?.HandleHex ?? "–";

    public string TargetBounds => _target is null ? "–" : _target.Bounds.ToString();

    public string TargetClientSize => _target is null ? "–" : $"{_target.ClientWidth} × {_target.ClientHeight}";

    public string TargetPath => _target?.ProcessPath ?? "";

    /// <summary>ok | warn | error</summary>
    public string TargetStateKind => _target is null ? "error"
        : _responsiveness == WindowResponsiveness.NotResponding ? "error"
        : _target.IsMinimized ? "warn" : "ok";

    public string TargetState => _target is null
        ? (T.Window is null ? Loc.Instance["Window.State.None"] : Loc.Instance["Window.State.NotFound"])
        : _responsiveness == WindowResponsiveness.NotResponding ? Loc.Instance["Window.State.Hung"]
        : _target.IsMinimized ? Loc.Instance["Window.State.Minimized"]
        : Loc.Instance["Window.State.Ok"];

    public string ClickPointScreenText
    {
        get
        {
            if (_target is null) return "–";
            var p = T.ResolveClientPoint(_target.ClientWidth, _target.ClientHeight);
            var outside = p.X < 0 || p.Y < 0 || p.X >= _target.ClientWidth || p.Y >= _target.ClientHeight;
            return outside ? Loc.Instance.Format("Window.PointOutside", p.X, p.Y) : Loc.Instance.Format("Window.PointEffective", p.X, p.Y);
        }
    }

    // ------------------------------------------------------------------ Options
    public int ClientX
    {
        get => T.ClientX;
        set => Update(T.ClientX, Math.Clamp(value, -32768, 32767), v => T.ClientX = v);
    }

    public int ClientY
    {
        get => T.ClientY;
        set => Update(T.ClientY, Math.Clamp(value, -32768, 32767), v => T.ClientY = v);
    }

    public bool ScaleWithWindowSize
    {
        get => T.ScaleWithWindowSize;
        set
        {
            if (value && _target is not null)
            {
                T.ReferenceWidth = _target.ClientWidth;
                T.ReferenceHeight = _target.ClientHeight;
            }

            Update(T.ScaleWithWindowSize, value, v => T.ScaleWithWindowSize = v);
        }
    }

    public bool SendMouseMove
    {
        get => T.SendMouseMove;
        set => Update(T.SendMouseMove, value, v => T.SendMouseMove = v);
    }

    public DeliveryOption SelectedDelivery
    {
        get => DeliveryOptions.First(o => o.Method == T.Delivery);
        set
        {
            if (value is null) return;
            Update(T.Delivery, value.Method, v => T.Delivery = v);
            foreach (var option in DeliveryOptions) option.RefreshAll();
        }
    }

    public bool IsUiAutomation => T.Delivery == WindowDeliveryMethod.UiAutomation;

    public string? TestResult
    {
        get => _testResult;
        private set => SetField(ref _testResult, value);
    }

    public bool TestOk
    {
        get => _testOk;
        private set => SetField(ref _testOk, value);
    }

    // ------------------------------------------------------------------ Actions
    public async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var options = new WindowEnumerationOptions
            {
                IncludeUntitled = _settings.Settings.WindowDetection.IncludeUntitled,
                IncludeToolWindows = _settings.Settings.WindowDetection.IncludeToolWindows,
            };
            var list = await Task.Run(() => _windows.GetTopLevelWindows(options));
            _items.Clear();
            foreach (var info in list.OrderBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase).ThenBy(w => w.Title))
            {
                _items.Add(new WindowItem(info));
            }

            _selected = _items.FirstOrDefault(i => i.Info.Handle == _clicker.TargetHandle);
            OnPropertyChanged(nameof(Selected));
            OnPropertyChanged(nameof(WindowCount));
        }
        catch (Exception ex)
        {
            _log.Error(Category, "Window enumeration failed", ex);
        }
        finally
        {
            _refreshing = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task PickAsync()
    {
        var point = await _picker.PickAsync();
        if (point is { } p && _clicker.ApplyCapturedPoint(p, InputMode.Window))
        {
            TestResult = null;
            await RefreshAsync();
        }
    }

    private async Task TestClickAsync()
    {
        var target = _clicker.EnsureTarget();
        if (target is null)
        {
            TestOk = false;
            TestResult = Loc.Instance["Msg.NoTarget"];
            return;
        }

        var settings = T.Clone();
        var button = _settings.Settings.Click.Button;
        var (status, error, element) = await Task.Run(() =>
        {
            using var provider = InputProviderFactory.CreateWindow(target.Handle, settings, button);
            try
            {
                provider.Prepare();
                var s = provider.Click(button);
                return (s, provider.LastError, (provider as UiAutomationInputProvider)?.ElementDescription);
            }
            catch (InputPreparationException ex)
            {
                return (ClickStatus.Failed, ex.Message, null);
            }
        });

        TestOk = status == ClickStatus.Ok;
        var loc = Loc.Instance;
        TestResult = TestOk
            ? (element is null ? loc["Window.TestSent"] : loc.Format("Window.TestSentElement", element))
            : loc.Format("Window.TestFailed", loc[$"ClickStatus.{status}"], error ?? "");
        _log.Info(Category, $"Test click: {status} {error} {element}");
    }

    private void UpdateTarget(bool probe = false)
    {
        _target = _clicker.TargetHandle != 0 ? _windows.GetInfo(_clicker.TargetHandle) : null;
        if (_target is null && _clicker.TargetHandle != 0) _responsiveness = WindowResponsiveness.Closed;
        RefreshAll();

        if (probe && _target is not null && !_probeRunning)
        {
            _probeRunning = true;
            var handle = _target.Handle;
            Task.Run(() => WindowManager.ProbeResponsiveness(handle)).ContinueWith(t =>
            {
                _probeRunning = false;
                if (t.IsCompletedSuccessfully && _responsiveness != t.Result)
                {
                    _responsiveness = t.Result;
                    RefreshAll();
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    private bool Matches(WindowItem w)
    {
        if (string.IsNullOrWhiteSpace(_filter)) return true;
        return w.Info.Title.Contains(_filter, StringComparison.OrdinalIgnoreCase)
               || w.Info.ProcessName.Contains(_filter, StringComparison.OrdinalIgnoreCase)
               || w.Info.ClassName.Contains(_filter, StringComparison.OrdinalIgnoreCase);
    }

    private void Update<TValue>(TValue current, TValue value, Action<TValue> apply)
    {
        if (!EqualityComparer<TValue>.Default.Equals(current, value))
        {
            apply(value);
            _settings.MarkDirty();
            TestResult = null;
        }

        RefreshAll();
    }
}
