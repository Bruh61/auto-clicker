using System.Diagnostics;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Diagnostics;

namespace AutoClicker.Core.Engine;

/// <summary>
/// Runs clicks on exactly one dedicated, high-priority background thread per run, completely independent of any UI.
/// <para>
/// Safety properties:
/// <list type="bullet">
/// <item>At most one engine thread exists at any time; <see cref="Start"/> is refused while a run (or its shutdown) is active.</item>
/// <item>Every stop path (user, limits, errors, exceptions) ends in the same <c>finally</c> block, which releases a pressed mouse button.</item>
/// <item>A watchdog checks target health, system load and stalled input calls, and pauses or stops the run.</item>
/// <item>The scheduler never fires catch-up bursts after the engine fell behind.</item>
/// </list>
/// </para>
/// </summary>
public sealed class ClickEngine : IDisposable
{
    private const string Category = "ClickEngine";

    private readonly IIntervalWaiterFactory _waiterFactory;
    private readonly ILoadSource? _loadSource;
    private readonly IAppLogger _log;
    private readonly object _gate = new();

    private Run? _run;
    private int _state;
    private int _lastStopReason;
    private string? _lastStopDetail;
    private long _totalClicks;
    private long _failedClicks;
    private long _skippedClicks;
    private long _runningSince;
    private long _runEnded;
    private double _lastTargetCps;
    private string? _lastProviderName;
    private bool _disposed;

    public ClickEngine(IIntervalWaiterFactory waiterFactory, ILoadSource? loadSource = null, IAppLogger? logger = null)
    {
        _waiterFactory = waiterFactory;
        _loadSource = loadSource;
        _log = logger ?? NullLogger.Instance;
    }

    /// <summary>Raised on the engine or watchdog thread. Handlers must be quick and must marshal to their UI thread.</summary>
    public event EventHandler<EngineStateChangedEventArgs>? StateChanged;

    public EngineState State => (EngineState)Volatile.Read(ref _state);

    /// <summary>True from <see cref="Start"/> until the engine thread has fully exited.</summary>
    public bool IsActive
    {
        get { lock (_gate) return _run is not null; }
    }

    public long TotalClicks => Interlocked.Read(ref _totalClicks);

    /// <summary>Starts a run. The engine takes ownership of <paramref name="provider"/> and disposes it when the run ends.</summary>
    /// <returns>False when a run is already active (the provider is then NOT owned and not disposed).</returns>
    public bool Start(IInputProvider provider, EngineRunOptions options)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);
        if (!(options.TargetCps > 0) || !double.IsFinite(options.TargetCps))
            throw new ArgumentOutOfRangeException(nameof(options), "TargetCps must be a positive finite number.");

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_run is not null) return false;

            Interlocked.Exchange(ref _totalClicks, 0);
            Interlocked.Exchange(ref _failedClicks, 0);
            Interlocked.Exchange(ref _skippedClicks, 0);
            Interlocked.Exchange(ref _runningSince, 0);
            Interlocked.Exchange(ref _runEnded, 0);
            Volatile.Write(ref _lastStopReason, (int)StopReason.None);
            _lastStopDetail = null;
            _lastTargetCps = options.TargetCps;
            _lastProviderName = provider.Name;

            _run = new Run(this, provider, options);
            Volatile.Write(ref _state, (int)EngineState.Countdown);
            _run.Begin();
        }

        _log.Info(Category, "Engine started", new Dictionary<string, object?>
        {
            ["provider"] = provider.Name,
            ["targetCps"] = options.TargetCps,
            ["button"] = options.Button.ToString(),
            ["jitter"] = options.JitterFraction,
            ["holdMs"] = options.HoldDuration.TotalMilliseconds,
            ["clickLimit"] = options.ClickLimit,
            ["timeLimitS"] = options.TimeLimit.TotalSeconds,
            ["startDelayS"] = options.StartDelay.TotalSeconds,
        });
        return true;
    }

    /// <summary>Non-blocking stop request. The first reason wins.</summary>
    public void RequestStop(StopReason reason, string? detail = null)
    {
        Run? run;
        lock (_gate) run = _run;
        run?.RequestStop(reason, detail);
    }

    /// <summary>Requests a stop and completes when the engine thread has exited.</summary>
    public Task StopAsync(StopReason reason = StopReason.User)
    {
        Run? run;
        lock (_gate) run = _run;
        if (run is null) return Task.CompletedTask;
        run.RequestStop(reason, null);
        return run.Completion;
    }

    /// <summary>Synchronous stop for shutdown paths. Returns false if the thread did not exit in time.</summary>
    public bool Stop(StopReason reason, TimeSpan timeout)
    {
        var task = StopAsync(reason);
        try
        {
            return task.Wait(timeout);
        }
        catch (AggregateException)
        {
            return true;
        }
    }

    public EngineSnapshot GetSnapshot()
    {
        Run? run;
        lock (_gate) run = _run;

        var now = Stopwatch.GetTimestamp();
        var since = Interlocked.Read(ref _runningSince);
        var ended = Interlocked.Read(ref _runEnded);
        var elapsed = since == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(since, ended != 0 ? ended : now);

        return new EngineSnapshot(
            State,
            run?.CurrentPauseReason(now) ?? PauseReason.None,
            (StopReason)Volatile.Read(ref _lastStopReason),
            _lastStopDetail,
            Interlocked.Read(ref _totalClicks),
            Interlocked.Read(ref _failedClicks),
            Interlocked.Read(ref _skippedClicks),
            run?.MissedSlots ?? 0,
            elapsed,
            run?.CountdownRemaining(now) ?? TimeSpan.Zero,
            _lastTargetCps,
            run?.EffectiveCps ?? 0,
            run?.Throttle ?? 1,
            run?.InputLimited ?? false,
            run?.AverageCostMicroseconds ?? 0,
            _lastProviderName);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }

        Stop(StopReason.ApplicationExit, TimeSpan.FromSeconds(2));
    }

    private void SetState(EngineState state, PauseReason pause = PauseReason.None, StopReason stop = StopReason.None, string? detail = null)
    {
        var previous = (EngineState)Interlocked.Exchange(ref _state, (int)state);
        if (previous == state && state != EngineState.Paused) return;
        try
        {
            StateChanged?.Invoke(this, new EngineStateChangedEventArgs(state, pause, stop, detail));
        }
        catch (Exception ex)
        {
            _log.Error(Category, "StateChanged handler threw", ex);
        }
    }

    /// <summary>State of one engine run. Lives from Start until its thread has exited.</summary>
    private sealed class Run
    {
        private readonly ClickEngine _engine;
        private readonly IInputProvider _provider;
        private readonly EngineRunOptions _options;
        private readonly CancellationTokenSource _cts = new();
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Thread _thread;
        private readonly LoadGuard _loadGuard;
        private readonly object _stopGate = new();
        private Timer? _watchdog;
        private volatile bool _finished;

        private ClickScheduler? _scheduler;
        private StopReason _stopReason = StopReason.None;
        private string? _stopDetail;

        private volatile bool _pauseUnresponsive;
        private volatile bool _pauseOverload;
        private long _unresponsiveSince;
        private long _inCallSince;
        private long _lastBackpressure;
        private long _countdownEnd;

        public Run(ClickEngine engine, IInputProvider provider, EngineRunOptions options)
        {
            _engine = engine;
            _provider = provider;
            _options = options;
            _loadGuard = new LoadGuard(options.CpuThreshold);
            _thread = new Thread(ThreadMain)
            {
                IsBackground = true,
                Name = "ClickEngine",
                Priority = ThreadPriority.AboveNormal,
            };
            if (OperatingSystem.IsWindows()) _thread.SetApartmentState(ApartmentState.MTA);
        }

        public Task Completion => _completion.Task;

        public long MissedSlots => _scheduler?.MissedSlots ?? 0;
        public double EffectiveCps => _scheduler?.EffectiveCps ?? _options.TargetCps;
        public double Throttle => _scheduler?.ThrottleFactor ?? 1;
        public bool InputLimited => _scheduler?.InputLimited ?? false;
        public double AverageCostMicroseconds => (_scheduler?.AverageCostTicks ?? 0) * 1_000_000.0 / Stopwatch.Frequency;

        public void Begin()
        {
            _thread.Start();
            var period = _options.WatchdogInterval;
            _watchdog = new Timer(_ => Watchdog(), null, period, Timeout.InfiniteTimeSpan);
        }

        public void RequestStop(StopReason reason, string? detail)
        {
            lock (_stopGate)
            {
                if (_stopReason == StopReason.None)
                {
                    _stopReason = reason;
                    _stopDetail = detail;
                }
            }

            if (!_cts.IsCancellationRequested)
            {
                try
                {
                    _cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        public PauseReason CurrentPauseReason(long now)
        {
            if (_pauseUnresponsive) return PauseReason.TargetUnresponsive;
            if (_pauseOverload) return PauseReason.SystemOverload;
            var bp = Interlocked.Read(ref _lastBackpressure);
            if (bp != 0 && Stopwatch.GetElapsedTime(bp, now) < TimeSpan.FromMilliseconds(500)) return PauseReason.Backpressure;
            return PauseReason.None;
        }

        public TimeSpan CountdownRemaining(long now)
        {
            var end = Interlocked.Read(ref _countdownEnd);
            if (end == 0 || now >= end) return TimeSpan.Zero;
            return Stopwatch.GetElapsedTime(now, end);
        }

        private bool IsPaused => _pauseUnresponsive || _pauseOverload;

        private void ThreadMain()
        {
            var ct = _cts.Token;
            var log = _engine._log;
            IIntervalWaiter? waiter = null;
            var buttonDown = false;

            try
            {
                waiter = _engine._waiterFactory.Create(_options.SpinThreshold);

                try
                {
                    _provider.Prepare();
                }
                catch (InputPreparationException ex)
                {
                    RequestStop(StopReason.PreparationFailed, ex.Message);
                    return;
                }

                // --- Countdown -------------------------------------------------------------
                if (_options.StartDelay > TimeSpan.Zero)
                {
                    var end = Stopwatch.GetTimestamp() + (long)(_options.StartDelay.TotalSeconds * Stopwatch.Frequency);
                    Interlocked.Exchange(ref _countdownEnd, end);
                    _engine.SetState(EngineState.Countdown);
                    if (!waiter.WaitUntil(end, ct)) return;
                    Interlocked.Exchange(ref _countdownEnd, 0);
                }

                // --- Running ---------------------------------------------------------------
                var frequency = Stopwatch.Frequency;
                var random = _options.RandomSeed is { } seed ? new Random(seed) : new Random();
                var scheduler = new ClickScheduler(_options.TargetCps, _options.JitterFraction, frequency, random);
                Volatile.Write(ref _scheduler, scheduler);

                var startTs = Stopwatch.GetTimestamp();
                Interlocked.Exchange(ref _engine._runningSince, startTs);
                _engine.SetState(EngineState.Running);

                var timeLimitEnd = _options.TimeLimit > TimeSpan.Zero
                    ? startTs + (long)(_options.TimeLimit.TotalSeconds * frequency)
                    : long.MaxValue;
                var holdTicks = (long)(_options.HoldDuration.TotalSeconds * frequency);
                var button = _options.Button;
                var consecutiveErrors = 0;
                long backpressureSince = 0;
                var unresponsiveLimitTicks = (long)(_options.UnresponsiveStopAfter.TotalSeconds * frequency);

                var due = scheduler.Start(startTs);

                while (!ct.IsCancellationRequested)
                {
                    if (IsPaused)
                    {
                        _engine.SetState(EngineState.Paused, CurrentPauseReason(Stopwatch.GetTimestamp()));
                        while (IsPaused && !ct.IsCancellationRequested)
                        {
                            ct.WaitHandle.WaitOne(20);
                            if (Stopwatch.GetTimestamp() >= timeLimitEnd)
                            {
                                RequestStop(StopReason.TimeLimitReached, null);
                            }
                        }

                        if (ct.IsCancellationRequested) break;
                        _engine.SetState(EngineState.Running);
                        due = scheduler.Start(Stopwatch.GetTimestamp());
                    }

                    if (!waiter.WaitUntil(Math.Min(due, timeLimitEnd), ct)) break;

                    var t0 = Stopwatch.GetTimestamp();
                    if (t0 >= timeLimitEnd)
                    {
                        RequestStop(StopReason.TimeLimitReached, null);
                        break;
                    }

                    if (IsPaused) continue;

                    // --- One click -------------------------------------------------------
                    Interlocked.Exchange(ref _inCallSince, t0);
                    ClickStatus status;
                    if (holdTicks <= 0)
                    {
                        status = _provider.Click(button);
                    }
                    else
                    {
                        status = _provider.Press(button);
                        if (status == ClickStatus.Ok)
                        {
                            buttonDown = true;
                            var hold = Math.Min(holdTicks, (long)(scheduler.EffectiveIntervalTicks * 0.8));
                            waiter.WaitUntil(Stopwatch.GetTimestamp() + hold, ct);
                            status = _provider.Release(button);
                            if (status == ClickStatus.Ok) buttonDown = false;
                        }
                    }

                    var t1 = Stopwatch.GetTimestamp();
                    Interlocked.Exchange(ref _inCallSince, 0);

                    // --- Evaluate --------------------------------------------------------
                    switch (status)
                    {
                        case ClickStatus.Ok:
                            consecutiveErrors = 0;
                            backpressureSince = 0;
                            var total = Interlocked.Increment(ref _engine._totalClicks);
                            if (_options.ClickLimit > 0 && total >= _options.ClickLimit)
                            {
                                RequestStop(StopReason.ClickLimitReached, null);
                            }

                            break;

                        case ClickStatus.Skipped:
                            Interlocked.Increment(ref _engine._skippedClicks);
                            break;

                        case ClickStatus.Backpressure:
                            Interlocked.Exchange(ref _lastBackpressure, t1);
                            if (backpressureSince == 0) backpressureSince = t1;
                            if (t1 - backpressureSince > unresponsiveLimitTicks)
                            {
                                RequestStop(StopReason.TargetUnresponsive, _provider.LastError);
                                break;
                            }

                            // Give the target time to drain its queue, then re-anchor the timeline (no burst).
                            ct.WaitHandle.WaitOne(25);
                            due = scheduler.Start(Stopwatch.GetTimestamp());
                            continue;

                        case ClickStatus.TargetLost:
                            RequestStop(StopReason.TargetLost, _provider.LastError);
                            break;

                        case ClickStatus.AccessDenied:
                            RequestStop(StopReason.AccessDenied, _provider.LastError);
                            break;

                        case ClickStatus.UserAborted:
                            RequestStop(StopReason.FailSafe, _provider.LastError);
                            break;

                        default:
                            Interlocked.Increment(ref _engine._failedClicks);
                            consecutiveErrors++;
                            if (consecutiveErrors >= _options.MaxConsecutiveErrors)
                            {
                                RequestStop(StopReason.TooManyErrors, _provider.LastError);
                            }

                            break;
                    }

                    if (ct.IsCancellationRequested) break;

                    // A step pause (click sequence): wait cancellably, then continue right away on a fresh timeline.
                    if (_provider is IStepDelaySource steps && steps.TakePendingDelay() is { Ticks: > 0 } pause)
                    {
                        var pauseEnd = t1 + (long)(pause.TotalSeconds * frequency);
                        if (!waiter.WaitUntil(Math.Min(pauseEnd, timeLimitEnd), ct)) break;
                        due = scheduler.Start(Stopwatch.GetTimestamp());
                        continue;
                    }

                    due = scheduler.ScheduleNext(t1, t1 - t0);
                }
            }
            catch (Exception ex)
            {
                log.Error(Category, "Engine thread failed", ex);
                RequestStop(StopReason.Fault, ex.Message);
            }
            finally
            {
                if (buttonDown)
                {
                    try
                    {
                        _provider.Release(_options.Button);
                    }
                    catch (Exception ex)
                    {
                        log.Error(Category, "Releasing the mouse button failed", ex);
                    }
                }

                Finish(waiter);
            }
        }

        private void Finish(IIntervalWaiter? waiter)
        {
            _finished = true;
            Interlocked.Exchange(ref _engine._runEnded, Stopwatch.GetTimestamp());
            _engine.SetState(EngineState.Stopping);

            // Make sure no watchdog callback touches the provider after it is disposed.
            if (_watchdog is { } timer)
            {
                using var done = new ManualResetEvent(false);
                if (timer.Dispose(done)) done.WaitOne(TimeSpan.FromSeconds(2));
            }

            SafeDispose(waiter);
            SafeDispose(_provider);

            StopReason reason;
            string? detail;
            lock (_stopGate)
            {
                if (_stopReason == StopReason.None) _stopReason = StopReason.User;
                reason = _stopReason;
                detail = _stopDetail;
            }

            _engine._lastStopDetail = detail;
            Volatile.Write(ref _engine._lastStopReason, (int)reason);

            lock (_engine._gate)
            {
                if (ReferenceEquals(_engine._run, this)) _engine._run = null;
            }

            _engine._log.Info(Category, "Engine stopped", new Dictionary<string, object?>
            {
                ["reason"] = reason.ToString(),
                ["detail"] = detail,
                ["clicks"] = Interlocked.Read(ref _engine._totalClicks),
                ["failed"] = Interlocked.Read(ref _engine._failedClicks),
                ["missedSlots"] = _scheduler?.MissedSlots ?? 0,
            });

            _engine.SetState(EngineState.Idle, PauseReason.None, reason, detail);
            _cts.Dispose();
            _completion.TrySetResult();
        }

        private void SafeDispose(IDisposable? disposable)
        {
            try
            {
                disposable?.Dispose();
            }
            catch (Exception ex)
            {
                _engine._log.Error(Category, "Dispose failed", ex);
            }
        }

        private void Watchdog()
        {
            if (_finished) return;
            try
            {
                var now = Stopwatch.GetTimestamp();

                // 1) Stalled input call (e.g. a provider blocked inside the target process).
                var inCall = Interlocked.Read(ref _inCallSince);
                if (inCall != 0 && Stopwatch.GetElapsedTime(inCall, now) > _options.StallTimeout)
                {
                    RequestStop(StopReason.EngineStalled, $"Input call blocked for more than {_options.StallTimeout.TotalSeconds:0} s");
                    return;
                }

                // 2) Target health.
                switch (_provider.CheckHealth())
                {
                    case InputHealth.TargetLost:
                        RequestStop(StopReason.TargetLost, _provider.LastError);
                        return;

                    case InputHealth.Unresponsive:
                        if (_unresponsiveSince == 0) _unresponsiveSince = now;
                        if (_options.PauseOnUnresponsive) _pauseUnresponsive = true;
                        if (Stopwatch.GetElapsedTime(_unresponsiveSince, now) > _options.UnresponsiveStopAfter)
                        {
                            RequestStop(StopReason.TargetUnresponsive, null);
                            return;
                        }

                        break;

                    default:
                        _unresponsiveSince = 0;
                        _pauseUnresponsive = false;
                        break;
                }

                // 3) System load.
                if (_options.LoadProtectionEnabled && _engine._loadSource is { } source)
                {
                    var sample = source.Sample();
                    _loadGuard.Update(sample.SystemCpu);
                    if (Volatile.Read(ref _scheduler) is { } scheduler) scheduler.ThrottleFactor = _loadGuard.ThrottleFactor;
                    _pauseOverload = _loadGuard.PauseRequested;
                }
            }
            catch (Exception ex)
            {
                _engine._log.Error(Category, "Watchdog failed", ex);
                RequestStop(StopReason.Fault, ex.Message);
            }
            finally
            {
                if (!_finished)
                {
                    try
                    {
                        _watchdog?.Change(_options.WatchdogInterval, Timeout.InfiniteTimeSpan);
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }
    }
}
