using System.Diagnostics;
using AutoClicker.Core.Abstractions;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.SystemInfo;

/// <summary>System and process CPU usage between consecutive samples (GetSystemTimes / process times). Thread-safe.</summary>
public sealed class PerformanceMonitor : ILoadSource, IDisposable
{
    private readonly object _gate = new();
    private readonly Process _process = Process.GetCurrentProcess();
    private ulong _lastIdle, _lastKernel, _lastUser;
    private TimeSpan _lastProcessCpu;
    private long _lastTimestamp;

    public PerformanceMonitor()
    {
        Sample();
    }

    public LoadSample Last { get; private set; }

    public LoadSample Sample()
    {
        lock (_gate)
        {
            GetSystemTimes(out var idleFt, out var kernelFt, out var userFt);
            var idle = idleFt.Value;
            var kernel = kernelFt.Value;
            var user = userFt.Value;

            _process.Refresh();
            var processCpu = _process.TotalProcessorTime;
            var now = Stopwatch.GetTimestamp();

            double system = 0, own = 0;
            if (_lastTimestamp != 0)
            {
                var total = (kernel - _lastKernel) + (user - _lastUser); // kernel time includes idle time
                var idleDelta = idle - _lastIdle;
                if (total > 0) system = Math.Clamp(1 - idleDelta / (double)total, 0, 1);

                var wall = Stopwatch.GetElapsedTime(_lastTimestamp, now).TotalSeconds;
                if (wall > 0) own = Math.Clamp((processCpu - _lastProcessCpu).TotalSeconds / wall / Environment.ProcessorCount, 0, 1);
            }

            _lastIdle = idle;
            _lastKernel = kernel;
            _lastUser = user;
            _lastProcessCpu = processCpu;
            _lastTimestamp = now;

            Last = new LoadSample(system, own, _process.WorkingSet64);
            return Last;
        }
    }

    public void Dispose() => _process.Dispose();
}
