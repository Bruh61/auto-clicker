using System.Windows.Threading;
using AutoClicker.Core.Configuration;
using AutoClicker.Infrastructure;

namespace AutoClicker.App.Services;

/// <summary>Holds the live settings and saves them shortly after the last change (debounced), and on exit.</summary>
public sealed class SettingsService
{
    private readonly SettingsManager _manager;
    private readonly DispatcherTimer _timer;

    public SettingsService(SettingsManager manager, AppSettings settings)
    {
        _manager = manager;
        Settings = settings;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _timer.Tick += (_, _) => SaveNow();
    }

    public AppSettings Settings { get; }

    public void MarkDirty()
    {
        _timer.Stop();
        _timer.Start();
    }

    public void SaveNow()
    {
        _timer.Stop();
        _manager.Save(Settings);
    }
}
