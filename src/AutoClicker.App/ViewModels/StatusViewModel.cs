using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AutoClicker.App.Localization;
using AutoClicker.App.Mvvm;
using AutoClicker.App.Services;
using AutoClicker.Core.Engine;
using AutoClicker.WindowsIntegration.SystemInfo;

namespace AutoClicker.App.ViewModels;

/// <summary>Live engine status for dashboard, sidebar and tray. Polls the engine snapshot (lock-free) – no per-click events.</summary>
public sealed class StatusViewModel : ObservableObject
{
    private const int HistoryLength = 120; // 30 s at 4 samples/s
    private const double SparkWidth = 300, SparkHeight = 64;

    private readonly ClickerService _clicker;
    private readonly PerformanceMonitor _performance;
    private readonly DispatcherTimer _timer;
    private readonly CpsMeter _meter = new(TimeSpan.FromSeconds(1), Stopwatch.Frequency);
    private readonly Queue<double> _history = new();
    private EngineSnapshot _snapshot;
    private int _tick;

    public StatusViewModel(ClickerService clicker, PerformanceMonitor performance)
    {
        _clicker = clicker;
        _performance = performance;
        for (var i = 0; i < HistoryLength; i++) _history.Enqueue(0);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        Update();
    }

    public EngineState State => _snapshot.State;

    public bool IsActive => _snapshot.State != EngineState.Idle;

    public bool IsRunning => _snapshot.State == EngineState.Running;

    public bool IsPaused => _snapshot.State == EngineState.Paused || (_snapshot.State == EngineState.Running && _snapshot.PauseReason != PauseReason.None);

    public bool IsCountdown => _snapshot.State == EngineState.Countdown;

    /// <summary>idle | countdown | running | paused – used by styles.</summary>
    public string StateKind => _snapshot.State switch
    {
        EngineState.Countdown => "countdown",
        EngineState.Running when _snapshot.PauseReason != PauseReason.None => "paused",
        EngineState.Running => "running",
        EngineState.Paused => "paused",
        EngineState.Stopping => "countdown",
        _ => "idle",
    };

    public string StateTitle => _snapshot.State switch
    {
        EngineState.Countdown => Loc.Instance.Format("State.Countdown", Math.Ceiling(_snapshot.CountdownRemaining.TotalSeconds)),
        EngineState.Running when _snapshot.PauseReason == PauseReason.Backpressure => Loc.Instance["State.Throttled"],
        EngineState.Running => Loc.Instance["State.Running"],
        EngineState.Paused => Loc.Instance["State.Paused"],
        EngineState.Stopping => Loc.Instance["State.Stopping"],
        _ => Loc.Instance["State.Idle"],
    };

    public string StateDetail
    {
        get
        {
            var loc = Loc.Instance;
            if (_snapshot.PauseReason != PauseReason.None) return loc[$"Pause.{_snapshot.PauseReason}"];
            if (_snapshot.State == EngineState.Running)
            {
                if (_snapshot.InputLimited) return loc["Status.InputLimited"];
                if (_snapshot.ThrottleFactor < 0.999) return loc.Format("Status.Throttled", _snapshot.ThrottleFactor * 100);
                return loc.Format("Status.Via", _snapshot.ProviderName);
            }

            if (_snapshot.State == EngineState.Idle && _snapshot.LastStopReason != StopReason.None)
            {
                var text = loc.Format("Status.LastStop", loc[$"Stop.{_snapshot.LastStopReason}"]);
                return string.IsNullOrEmpty(_snapshot.LastStopDetail) ? text : $"{text} – {_snapshot.LastStopDetail}";
            }

            return loc["Status.Ready"];
        }
    }

    public double ActualCps => _meter.Current;

    public string ActualCpsText => FormatCps(_meter.Current);

    public string PeakCpsText => FormatCps(_meter.Peak);

    public string TargetCpsText => FormatCps(IsActive ? _snapshot.EffectiveTargetCps : _clicker.Settings.Click.ResolveTargetCps());

    public string ConfiguredCpsText => FormatCps(_clicker.Settings.Click.ResolveTargetCps());

    public string ClicksText => _snapshot.TotalClicks.ToString("N0", Loc.Instance.Culture);

    public long Clicks => _snapshot.TotalClicks;

    public string ElapsedText => _snapshot.Elapsed.ToString(_snapshot.Elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss\.f", Loc.Instance.Culture);

    public string FailedText => Loc.Instance.Format("Status.Failed", _snapshot.FailedClicks, _snapshot.MissedSlots);

    public string LatencyText => _snapshot.AverageClickCostMicroseconds > 0
        ? Loc.Instance.Format("Status.Cost", _snapshot.AverageClickCostMicroseconds)
        : "–";

    public string SystemCpuText { get; private set; } = "–";

    public string ProcessCpuText { get; private set; } = "–";

    public string MemoryText { get; private set; } = "–";

    public PointCollection SparkLine { get; private set; } = [];

    public PointCollection SparkArea { get; private set; } = [];

    public string SparkMaxText { get; private set; } = "";

    public string TrayText => IsActive
        ? $"Advanced Auto Clicker – {StateTitle} · {ActualCpsText} CPS"
        : $"Advanced Auto Clicker – {StateTitle}";

    private string FormatCps(double cps) => cps switch
    {
        >= 100 => cps.ToString("N0", Loc.Instance.Culture),
        >= 10 => cps.ToString("N1", Loc.Instance.Culture),
        _ => cps.ToString("N2", Loc.Instance.Culture),
    };

    private void Update()
    {
        _snapshot = _clicker.Engine.GetSnapshot();
        _meter.Add(Stopwatch.GetTimestamp(), _snapshot.TotalClicks);
        _tick++;

        // Slower refresh when idle keeps CPU usage of the UI negligible.
        _timer.Interval = TimeSpan.FromMilliseconds(IsActive ? 100 : 250);

        if (_tick % (IsActive ? 3 : 1) == 0)
        {
            _history.Dequeue();
            _history.Enqueue(IsActive ? _meter.Current : 0);
            BuildSparkline();
        }

        if (_tick % (IsActive ? 10 : 4) == 0)
        {
            var sample = _performance.Sample();
            SystemCpuText = $"{sample.SystemCpu * 100:0} %";
            ProcessCpuText = $"{sample.ProcessCpu * 100:0.0} %";
            MemoryText = $"{sample.WorkingSetBytes / 1024.0 / 1024.0:0} MB";
        }

        RefreshAll();
    }

    private void BuildSparkline()
    {
        var values = _history.ToArray();
        var max = Math.Max(values.Max(), Math.Max(_clicker.Settings.Click.ResolveTargetCps(), 1)) * 1.15;
        var line = new PointCollection(values.Length);
        var area = new PointCollection(values.Length + 2) { new Point(0, SparkHeight) };
        for (var i = 0; i < values.Length; i++)
        {
            var p = new Point(i * SparkWidth / (values.Length - 1), SparkHeight - values[i] / max * (SparkHeight - 4));
            line.Add(p);
            area.Add(p);
        }

        area.Add(new Point(SparkWidth, SparkHeight));
        line.Freeze();
        area.Freeze();
        SparkLine = line;
        SparkArea = area;
        SparkMaxText = FormatCps(max / 1.15);
    }
}
