using AutoClicker.Core.Abstractions;
using AutoClicker.WindowsIntegration.Input;
using AutoClicker.WindowsIntegration.Windows;
using static AutoClicker.WindowsIntegration.Native.NativeMethods;

namespace AutoClicker.WindowsIntegration.Tests;

/// <summary>
/// Global Mode uses real system input and therefore moves the user's cursor. These tests only run when
/// AUTOCLICKER_INTERACTIVE_TESTS=1, and they only click after verifying that the topmost window under the target
/// point is the test window itself. The cursor position is restored afterwards.
/// </summary>
[Collection(DesktopCollection.Name)]
public class GlobalModeTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static bool Enabled => Environment.GetEnvironmentVariable("AUTOCLICKER_INTERACTIVE_TESTS") == "1";

    [Fact]
    public void SendInput_click_at_fixed_position_reaches_window_under_cursor()
    {
        if (!Enabled) return;
        var original = WindowManager.GetCursorPosition();
        using var window = new TestWindow("AC Global", 300, 300, 400, 300, topmost: true);
        try
        {
            var screen = WindowManager.ClientToScreenPoint(window.Handle, new PixelPoint(50, 50))!.Value;
            Thread.Sleep(200);
            if (WindowManager.GetRootWindowFromPoint(screen) != window.Handle) { output.WriteLine("SKIPPED: test window covered"); return; } // never click elsewhere

            using var provider = new GlobalInputProvider(screen, failSafe: true, skipOwnWindows: false);
            provider.Prepare();
            Assert.Equal(ClickStatus.Ok, provider.Click(MouseButton.Left));
            Assert.Equal(ClickStatus.Ok, provider.Click(MouseButton.Left));
            Assert.True(window.WaitFor(w => w.Count(WM_LBUTTONUP) >= 2), "window did not receive the injected clicks");
            var down = window.Messages.First(m => m.Message == WM_LBUTTONDOWN);
            Assert.Equal((50, 50), (down.X, down.Y));

            // Fail-safe: the "user" moves the mouse away -> next click aborts.
            SetCursorPos(screen.X + 150, screen.Y + 100);
            Assert.Equal(ClickStatus.UserAborted, provider.Click(MouseButton.Left));
            output.WriteLine("EXECUTED: real SendInput clicks verified");
        }
        finally
        {
            SetCursorPos(original.X, original.Y);
        }
    }

    [Fact]
    public void Clicks_over_own_windows_are_skipped()
    {
        if (!Enabled) return;
        var original = WindowManager.GetCursorPosition();
        using var window = new TestWindow("AC Global skip", 300, 300, 400, 300, topmost: true);
        try
        {
            var screen = WindowManager.ClientToScreenPoint(window.Handle, new PixelPoint(60, 60))!.Value;
            Thread.Sleep(200);
            if (WindowManager.GetRootWindowFromPoint(screen) != window.Handle) { output.WriteLine("SKIPPED: test window covered"); return; }

            using var provider = new GlobalInputProvider(screen, failSafe: false, skipOwnWindows: true);
            Assert.Equal(ClickStatus.Skipped, provider.Click(MouseButton.Left));
            Thread.Sleep(100);
            Assert.Equal(0, window.Count(WM_LBUTTONDOWN));
        }
        finally
        {
            SetCursorPos(original.X, original.Y);
        }
    }
}

/// <summary>
/// Tests that place topmost windows or move the real cursor run one after another, so they cannot cover or
/// disturb each other.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DesktopCollection
{
    public const string Name = "Desktop";
}
