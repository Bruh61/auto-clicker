using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.WindowsIntegration.Input;
using AutoClicker.WindowsIntegration.Windows;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Tests;

/// <summary>
/// Window Mode with the real mouse (<see cref="WindowCursorInputProvider"/>).
/// The guard tests never move the cursor: every case they cover returns before the cursor is touched.
/// The real-click test moves the cursor and therefore only runs with AUTOCLICKER_INTERACTIVE_TESTS=1.
/// </summary>
[Collection(DesktopCollection.Name)]
public class WindowCursorTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static bool Interactive => Environment.GetEnvironmentVariable("AUTOCLICKER_INTERACTIVE_TESTS") == "1";

    private static TargetSettings At(int x, int y) => new() { Delivery = WindowDeliveryMethod.RealCursor, ClientX = x, ClientY = y };

    [Fact]
    public void Factory_creates_real_cursor_provider()
    {
        using var window = new TestWindow("AC Cursor factory");
        using var provider = InputProviderFactory.CreateWindow(window.Handle, At(10, 10), MouseButton.Left);
        Assert.IsType<WindowCursorInputProvider>(provider);
    }

    [Fact]
    public void Point_outside_client_area_is_skipped_without_moving_cursor()
    {
        using var window = new TestWindow("AC Cursor outside", 300, 300, 400, 300);
        using var provider = new WindowCursorInputProvider(window.Handle, At(5000, 5000));
        provider.Prepare();

        Assert.Equal(ClickStatus.Skipped, provider.Click(MouseButton.Left));
        Assert.Contains("outside", provider.LastError);
        Assert.False(provider.LastClickMovedCursor);
        Assert.Null(provider.LastScreenPoint); // returned before any screen position was computed or used
    }

    [Fact]
    public void Minimized_window_is_skipped()
    {
        using var window = new TestWindow("AC Cursor minimized", 300, 300, 400, 300);
        ShowWindow(window.Handle, 6); // SW_MINIMIZE
        Assert.True(SpinWait.SpinUntil(() => IsIconic(window.Handle), 2000));

        using var provider = new WindowCursorInputProvider(window.Handle, At(50, 50));
        Assert.Equal(ClickStatus.Skipped, provider.Click(MouseButton.Left));
        Assert.Contains("minimized", provider.LastError);
        Assert.Equal(0, window.Count(WM_LBUTTONDOWN));
    }

    [Fact]
    public void Covered_click_point_is_skipped()
    {
        using var target = new TestWindow("AC Cursor covered target", 320, 320, 400, 300);
        using var cover = new TestWindow("AC Cursor cover", 320, 320, 400, 300, topmost: true);
        Thread.Sleep(150);

        using var provider = new WindowCursorInputProvider(target.Handle, At(60, 60));
        Assert.Equal(ClickStatus.Skipped, provider.Click(MouseButton.Left));
        Assert.Contains("covers", provider.LastError);
        Assert.Equal(0, target.Count(WM_LBUTTONDOWN));
        Assert.Equal(0, cover.Count(WM_LBUTTONDOWN));
    }

    [Fact]
    public void Closed_window_is_reported_as_lost()
    {
        var window = new TestWindow("AC Cursor closed");
        using var provider = new WindowCursorInputProvider(window.Handle, At(10, 10));
        provider.Prepare();
        window.Close();
        Assert.True(SpinWait.SpinUntil(() => !WindowManager.IsAlive(window.Handle), 2000));

        Assert.Equal(ClickStatus.TargetLost, provider.Click(MouseButton.Left));
        Assert.Equal(InputHealth.TargetLost, provider.CheckHealth());
    }

    [Fact]
    public void Real_click_moves_cursor_onto_point_and_follows_the_window()
    {
        if (!Interactive) return;
        var original = WindowManager.GetCursorPosition();
        using var window = new TestWindow("AC Cursor real", 300, 300, 400, 300, topmost: true);
        try
        {
            Thread.Sleep(200);
            var screen = WindowManager.ClientToScreenPoint(window.Handle, new PixelPoint(50, 50))!.Value;
            if (WindowManager.GetRootWindowFromPoint(screen) != window.Handle) { output.WriteLine("SKIPPED: test window covered"); return; }

            SetCursorPos(screen.X + 200, screen.Y + 150); // cursor somewhere else inside the window
            using var provider = new WindowCursorInputProvider(window.Handle, At(50, 50));
            provider.Prepare();

            Assert.Equal(ClickStatus.Ok, provider.Click(MouseButton.Left));
            Assert.True(provider.LastClickMovedCursor, "cursor should have been moved onto the click point");
            Assert.Equal(screen, WindowManager.GetCursorPosition());

            Assert.Equal(ClickStatus.Ok, provider.Click(MouseButton.Left));
            Assert.False(provider.LastClickMovedCursor, "cursor was already on the point");

            Assert.True(window.WaitFor(w => w.Count(WM_LBUTTONUP) >= 2), "window did not receive the clicks");
            Assert.All(window.Messages.Where(m => m.Message == WM_LBUTTONDOWN), m => Assert.Equal((50, 50), (m.X, m.Y)));

            // Move the window: the next click must follow it to the same client point.
            SetWindowPos(window.Handle, 0, 420, 360, 0, 0, SWP_NOSIZE | SWP_NOZORDER);
            Thread.Sleep(200);
            var moved = WindowManager.ClientToScreenPoint(window.Handle, new PixelPoint(50, 50))!.Value;
            if (WindowManager.GetRootWindowFromPoint(moved) != window.Handle) { output.WriteLine("SKIPPED (after move): test window covered"); return; }

            Assert.Equal(ClickStatus.Ok, provider.Click(MouseButton.Left));
            Assert.Equal(moved, WindowManager.GetCursorPosition());
            Assert.True(window.WaitFor(w => w.Count(WM_LBUTTONUP) >= 3), "window did not receive the click after moving");
            output.WriteLine("EXECUTED: real-cursor window clicks verified");
        }
        finally
        {
            SetCursorPos(original.X, original.Y);
        }
    }
}
