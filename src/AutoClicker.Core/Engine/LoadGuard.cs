namespace AutoClicker.Core.Engine;

/// <summary>
/// Adaptive overload protection. Fed with CPU samples; lowers the throttle factor while the system is saturated,
/// recovers gradually, and requests a pause when the system stays overloaded even at minimum speed.
/// Pure logic: deterministic and unit-testable.
/// </summary>
public sealed class LoadGuard(double cpuThreshold, int overloadSamplesBeforePause = 12)
{
    public const double MinThrottle = 0.1;

    private int _overloadedAtMinimum;

    public double Threshold { get; } = Math.Clamp(cpuThreshold, 0.5, 1.0);

    public double ThrottleFactor { get; private set; } = 1;

    public bool PauseRequested { get; private set; }

    public void Update(double systemCpu)
    {
        if (!double.IsFinite(systemCpu)) return;

        if (systemCpu >= Threshold)
        {
            ThrottleFactor = Math.Max(MinThrottle, ThrottleFactor * 0.7);
            if (ThrottleFactor <= MinThrottle + 1e-9)
            {
                _overloadedAtMinimum++;
                if (_overloadedAtMinimum >= overloadSamplesBeforePause) PauseRequested = true;
            }
        }
        else
        {
            _overloadedAtMinimum = 0;
            if (systemCpu < Threshold - 0.1)
            {
                PauseRequested = false;
                ThrottleFactor = Math.Min(1, ThrottleFactor * 1.2 + 0.02);
            }
        }
    }

    public void Reset()
    {
        ThrottleFactor = 1;
        PauseRequested = false;
        _overloadedAtMinimum = 0;
    }
}
