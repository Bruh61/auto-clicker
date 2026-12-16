using System.Diagnostics;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.Core.Engine;
using AutoClicker.WindowsIntegration.Input;
using AutoClicker.WindowsIntegration.Timing;
using AutoClicker.WindowsIntegration.Windows;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Tests;

/// <summary>Integration tests against real Win32 windows. None of them moves the system cursor.</summary>
public class WindowModeTests
{
    private static TargetSettings At(int x, int y, WindowDeliveryMethod delivery = WindowDeliveryMethod.PostMessage, bool move = false)
        => new() { ClientX = x, ClientY = y, Delivery = delivery, SendMouseMove = move };

    [Fact]
    public void Window_manager_lists_and_describes_window()
    {
        using var window = new TestWindow("AC Integration " + Guid.NewGuid().ToString("N")[..8]);
        var manager = new WindowManager();
        var all = manager.GetTopLevelWindows(new WindowEnumerationOptions { IncludeOwnProcess = true });
        var info = Assert.Single(all, w => w.Handle == window.Handle);

        Assert.Equal(window.Title, info.Title);
        Assert.StartsWith("ACTestWindow_", info.ClassName);
        Assert.Equal(Environment.ProcessId, info.ProcessId);
        Assert.Equal(Process.GetCurrentProcess().ProcessName, info.ProcessName, ignoreCase: true);
        Assert.True(info.ClientWidth > 300 && info.ClientHeight > 200);
        Assert.False(info.IsMinimized);

        // Own-process windows are hidden by default (the app must not target itself).
        Assert.DoesNotContain(manager.GetTopLevelWindows(), w => w.Handle == window.Handle);

        // Re-acquire by descriptor.
        var resolved = manager.Resolve(info.ToDescriptor(), includeOwnProcess: true);
        Assert.NotNull(resolved);
        Assert.Equal(window.Handle, resolved!.Handle);
    }

    [Fact]
    public void Deepest_child_is_resolved_with_local_coordinates()
    {
        using var window = new TestWindow("AC Child");
        var (target, point) = WindowManager.ResolveDeepestChild(window.Handle, new PixelPoint(230, 50));
        Assert.Equal(window.Child, target);
        Assert.Equal(new PixelPoint(30, 30), point);

        var (outside, outsidePoint) = WindowManager.ResolveDeepestChild(window.Handle, new PixelPoint(10, 10));
        Assert.Equal(window.Handle, outside);
        Assert.Equal(new PixelPoint(10, 10), outsidePoint);
    }

    [Theory]
    [InlineData(MouseButton.Left, WM_LBUTTONDOWN, WM_LBUTTONUP, 0x01)]
    [InlineData(MouseButton.Right, WM_RBUTTONDOWN, WM_RBUTTONUP, 0x02)]
    [InlineData(MouseButton.Middle, WM_MBUTTONDOWN, WM_MBUTTONUP, 0x10)]
    public void PostMessage_delivers_clicks_with_correct_button_and_position(MouseButton button, uint down, uint up, int mk)
    {
        using var window = new TestWindow("AC Post");
        using var provider = new WindowMessageInputProvider(window.Handle, At(40, 60), synchronous: false);
        provider.Prepare();
        for (var i = 0; i < 25; i++) Assert.Equal(ClickStatus.Ok, provider.Click(button));

        Assert.True(window.WaitFor(w => w.Count(up) == 25));
        Assert.Equal(25, window.Count(down));
        var first = window.Messages.First(m => m.Message == down);
        Assert.Equal(window.Handle, first.Window);
        Assert.Equal((40, 60), (first.X, first.Y));
        Assert.Equal((nint)mk, first.WParam);
    }

    [Fact]
    public void Mouse_move_precedes_button_down_when_enabled()
    {
        using var window = new TestWindow("AC Move");
        using var provider = new WindowMessageInputProvider(window.Handle, At(40, 60, move: true), synchronous: false);
        provider.Prepare();
        provider.Click(MouseButton.Left);
        Assert.True(window.WaitFor(w => w.Count(WM_LBUTTONUP) == 1));
        var sequence = window.Messages.Where(m => (m.X, m.Y) == (40, 60)).Select(m => m.Message).ToArray(); // ignore real mouse moves
        Assert.Equal([WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP], sequence);
    }

    [Fact]
    public void Clicks_inside_child_go_to_child()
    {
        using var window = new TestWindow("AC ChildClick");
        using var provider = new WindowMessageInputProvider(window.Handle, At(250, 70), synchronous: true);
        provider.Prepare();
        Assert.Equal(ClickStatus.Ok, provider.Click(MouseButton.Left));

        // Synchronous delivery: already processed when Click returns.
        var down = Assert.Single(window.Messages, m => m.Message == WM_LBUTTONDOWN);
        Assert.Equal(window.Child, down.Window);
        Assert.Equal((50, 50), (down.X, down.Y));
    }

    [Fact]
    public void PostMessage_click_activates_a_real_win32_button()
    {
        using var window = new TestWindow("AC Button");
        using var provider = new WindowMessageInputProvider(window.Handle, At(60, 220, move: true), synchronous: false);
        provider.Prepare();
        Assert.Equal(window.Button, provider.ReceivingWindow);
        provider.Click(MouseButton.Left);
        Assert.True(window.WaitFor(w => w.Count(TestWindow.WM_COMMAND) == 1), "button did not report BN_CLICKED");
    }

    [Fact]
    public void Ui_automation_invokes_a_real_button_without_mouse()
    {
        using var window = new TestWindow("AC UIA");
        using var provider = new UiAutomationInputProvider(window.Handle, At(60, 220), MouseButton.Left);
        provider.Prepare();
        Assert.Contains("Button", provider.ElementDescription);
        Assert.Contains("Invoke", provider.ElementDescription);

        for (var i = 0; i < 5; i++) Assert.Equal(ClickStatus.Ok, provider.Click(MouseButton.Left));
        Assert.True(window.WaitFor(w => w.Count(TestWindow.WM_COMMAND) == 5), $"got {window.Count(TestWindow.WM_COMMAND)} commands");
    }

    [Fact]
    public void Ui_automation_rejects_non_actionable_position_and_other_buttons()
    {
        using var window = new TestWindow("AC UIA none");
        using var empty = new UiAutomationInputProvider(window.Handle, At(400, 300), MouseButton.Left);
        Assert.Throws<InputPreparationException>(empty.Prepare);

        using var right = new UiAutomationInputProvider(window.Handle, At(60, 220), MouseButton.Right);
        Assert.Throws<InputPreparationException>(right.Prepare);
    }

    [Fact]
    public void Closed_window_is_reported_as_lost()
    {
        var window = new TestWindow("AC Closed");
        using var provider = new WindowMessageInputProvider(window.Handle, At(10, 10), synchronous: false);
        provider.Prepare();
        window.Close();

        Assert.Equal(InputHealth.TargetLost, provider.CheckHealth());
        Thread.Sleep(250); // let the cached geometry expire
        Assert.Equal(ClickStatus.TargetLost, provider.Click(MouseButton.Left));
        Assert.Throws<InputPreparationException>(() => new WindowMessageInputProvider(window.Handle, At(1, 1), false).Prepare());
        Assert.Equal(WindowResponsiveness.Closed, WindowManager.ProbeResponsiveness(window.Handle));
    }

    [Fact]
    public void Hung_window_is_detected_and_synchronous_delivery_backs_off()
    {
        using var window = new TestWindow("AC Hung");
        using var provider = new WindowMessageInputProvider(window.Handle, At(10, 10), synchronous: true, sendTimeoutMs: 100);
        provider.Prepare();
        Assert.Equal(InputHealth.Healthy, provider.CheckHealth());

        window.Hang(1500);
        Thread.Sleep(50);
        Assert.Equal(WindowResponsiveness.NotResponding, WindowManager.ProbeResponsiveness(window.Handle, 100));
        Assert.Equal(InputHealth.Unresponsive, provider.CheckHealth());
        Assert.Equal(ClickStatus.Backpressure, provider.Click(MouseButton.Left));
    }

    [Fact]
    public async Task Engine_clicks_a_background_window_at_target_rate()
    {
        using var window = new TestWindow("AC Engine");
        using var engine = new ClickEngine(new HighResolutionWaiterFactory());
        var provider = new WindowMessageInputProvider(window.Handle, At(30, 30), synchronous: false);
        Assert.True(engine.Start(provider, new EngineRunOptions { TargetCps = 200, LoadProtectionEnabled = false }));
        await Task.Delay(1000);
        await engine.StopAsync();

        var s = engine.GetSnapshot();
        var rate = s.TotalClicks / s.Elapsed.TotalSeconds;
        Assert.InRange(rate, 180, 210);
        Assert.True(window.WaitFor(w => w.Count(WM_LBUTTONUP) == s.TotalClicks), $"window got {window.Count(WM_LBUTTONUP)} of {s.TotalClicks}");
        Assert.Equal(window.Count(WM_LBUTTONDOWN), window.Count(WM_LBUTTONUP));
    }

    [Fact]
    public void Sequence_clicks_each_step_position_in_order()
    {
        using var window = new TestWindow("AC Sequence");
        var target = At(0, 0);
        target.SequenceEnabled = true;
        target.Sequence = [new() { ClientX = 20, ClientY = 30 }, new() { ClientX = 350, ClientY = 200 }, new() { ClientX = 60, ClientY = 300 }];

        using var provider = InputProviderFactory.CreateForTarget(window.Handle, target, MouseButton.Left);
        var sequence = Assert.IsType<SequenceInputProvider>(provider);
        sequence.Prepare();
        for (var i = 0; i < 6; i++) Assert.Equal(ClickStatus.Ok, sequence.Click(MouseButton.Left));

        Assert.True(window.WaitFor(w => w.Count(WM_LBUTTONUP) == 6));
        var points = window.Messages.Where(m => m.Message == WM_LBUTTONDOWN).Select(m => (m.X, m.Y)).ToArray();
        Assert.Equal([(20, 30), (350, 200), (60, 300), (20, 30), (350, 200), (60, 300)], points);
    }

    [Fact]
    public void Disabled_or_empty_sequence_uses_the_single_click_point()
    {
        using var window = new TestWindow("AC NoSequence");
        var target = At(5, 5);
        target.Sequence = [new() { ClientX = 20, ClientY = 30 }];
        using (var provider = InputProviderFactory.CreateForTarget(window.Handle, target, MouseButton.Left))
            Assert.IsNotType<SequenceInputProvider>(provider);

        target.SequenceEnabled = true;
        target.Sequence = [];
        using (var provider = InputProviderFactory.CreateForTarget(window.Handle, target, MouseButton.Left))
            Assert.IsNotType<SequenceInputProvider>(provider);
    }

    [Fact]
    public async Task Engine_stops_when_target_window_closes()
    {
        var window = new TestWindow("AC Engine close");
        using var engine = new ClickEngine(new HighResolutionWaiterFactory());
        engine.Start(new WindowMessageInputProvider(window.Handle, At(30, 30), synchronous: false),
            new EngineRunOptions { TargetCps = 100, LoadProtectionEnabled = false, WatchdogInterval = TimeSpan.FromMilliseconds(50) });
        await Task.Delay(200);
        window.Close();

        var sw = Stopwatch.StartNew();
        while (engine.IsActive && sw.ElapsedMilliseconds < 2000) await Task.Delay(10);
        Assert.False(engine.IsActive);
        Assert.Equal(StopReason.TargetLost, engine.GetSnapshot().LastStopReason);
    }

    [Fact]
    public async Task Engine_pauses_while_target_hangs_and_resumes()
    {
        using var window = new TestWindow("AC Engine hang");
        using var engine = new ClickEngine(new HighResolutionWaiterFactory());
        engine.Start(new WindowMessageInputProvider(window.Handle, At(30, 30), synchronous: false),
            new EngineRunOptions { TargetCps = 100, LoadProtectionEnabled = false, WatchdogInterval = TimeSpan.FromMilliseconds(50) });
        await Task.Delay(150);
        window.Hang(1200);

        var sw = Stopwatch.StartNew();
        while (engine.GetSnapshot().State != EngineState.Paused && sw.ElapsedMilliseconds < 1000) await Task.Delay(10);
        Assert.Equal(PauseReason.TargetUnresponsive, engine.GetSnapshot().PauseReason);

        sw.Restart();
        while (engine.GetSnapshot().State != EngineState.Running && sw.ElapsedMilliseconds < 3000) await Task.Delay(10);
        Assert.Equal(EngineState.Running, engine.GetSnapshot().State);
        await engine.StopAsync();
    }
}
