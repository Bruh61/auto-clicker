using System.Diagnostics;
using System.Runtime.InteropServices;
using AutoClicker.Core.Configuration;
using AutoClicker.WindowsIntegration.Hotkeys;
using AutoClicker.WindowsIntegration.SystemInfo;
using AutoClicker.WindowsIntegration.Timing;

namespace AutoClicker.WindowsIntegration.Tests;

[Collection(DesktopCollection.Name)]
public class TimingTests
{
    [Theory]
    [InlineData(0)]      // efficient: timer only
    [InlineData(250)]    // balanced
    public void High_resolution_waiter_is_precise(int spinMicroseconds)
    {
        using var waiter = new HighResolutionWaiter(TimeSpan.FromMicroseconds(spinMicroseconds));
        Assert.True(waiter.IsHighResolution, "Windows 10 1803+ high-resolution timer expected");

        var interval = Stopwatch.Frequency / 500; // 2 ms
        var deadline = Stopwatch.GetTimestamp();
        var lateness = new List<double>();
        for (var i = 0; i < 250; i++)
        {
            deadline += interval;
            Assert.True(waiter.WaitUntil(deadline, CancellationToken.None));
            lateness.Add((Stopwatch.GetTimestamp() - deadline) * 1000.0 / Stopwatch.Frequency);
        }

        lateness.Sort();
        var median = lateness[lateness.Count / 2];
        Assert.True(lateness[0] >= 0, "never early");
        Assert.True(median < (spinMicroseconds > 0 ? 0.1 : 1.0), $"median lateness {median:0.000} ms");
    }

    [Fact]
    public void Waiter_cancels_quickly()
    {
        using var waiter = new HighResolutionWaiter(TimeSpan.Zero);
        using var cts = new CancellationTokenSource(50);
        var sw = Stopwatch.StartNew();
        var completed = waiter.WaitUntil(Stopwatch.GetTimestamp() + Stopwatch.Frequency * 10, cts.Token);
        Assert.False(completed);
        Assert.InRange(sw.ElapsedMilliseconds, 40, 200);
    }

    [Fact]
    public void Performance_monitor_reports_plausible_values()
    {
        using var monitor = new PerformanceMonitor();
        var end = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 5;
        while (Stopwatch.GetTimestamp() < end) Thread.SpinWait(100); // burn some CPU
        var sample = monitor.Sample();
        Assert.InRange(sample.SystemCpu, 0, 1);
        Assert.InRange(sample.ProcessCpu, 0.0001, 1);
        Assert.True(sample.WorkingSetBytes > 1_000_000);
    }
}

public class HotkeyTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int VK_F24 = 0x87;

    [Fact]
    public async Task Registration_reports_conflicts()
    {
        var hotkey = new Hotkey(VK_F24, HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift);
        using var first = new HotkeyManager();
        using var second = new HotkeyManager();

        var r1 = await first.ApplyAsync([new HotkeyBinding(1, hotkey), new HotkeyBinding(2, Hotkey.None)]);
        Assert.Equal(HotkeyRegistrationStatus.Registered, r1[1]);
        Assert.Equal(HotkeyRegistrationStatus.NotAssigned, r1[2]);

        var r2 = await second.RegisterAsync(new HotkeyBinding(1, hotkey));
        Assert.Equal(HotkeyRegistrationStatus.AlreadyInUse, r2);

        Assert.True(await first.UnregisterAsync(1));
        Assert.Equal(HotkeyRegistrationStatus.Registered, await second.RegisterAsync(new HotkeyBinding(1, hotkey)));
    }

    /// <summary>
    /// Injects F24 (a key no keyboard has) to exercise the real WM_HOTKEY path including release tracking.
    /// Injected input depends on the desktop: Windows silently drops it when the foreground window runs elevated (UIPI),
    /// a low-level keyboard hook of another program swallows it, or a physical modifier key is held. SendInput still
    /// reports success then. The test therefore checks whether the key really went down; only if it did and no hotkey
    /// event arrived is it a failure of the hotkey code. Otherwise it reports SKIPPED with the reason.
    /// </summary>
    [Fact]
    public async Task Pressed_and_released_events_fire_for_real_key_input()
    {
        using var manager = new HotkeyManager();
        var pressed = new SemaphoreSlim(0);
        var released = new SemaphoreSlim(0);
        manager.Pressed += (_, e) => { if (e.Id == 7) pressed.Release(); };
        manager.Released += (_, e) => { if (e.Id == 7) released.Release(); };
        Assert.Equal(HotkeyRegistrationStatus.Registered, await manager.RegisterAsync(new HotkeyBinding(7, new Hotkey(VK_F24, HotkeyModifiers.None), TrackRelease: true)));

        const int attempts = 3;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var heldModifier = Keyboard.HeldModifier();
            if (heldModifier is not null)
            {
                output.WriteLine($"attempt {attempt}: modifier {heldModifier} is held, waiting");
                await Task.Delay(300);
                continue;
            }

            bool keyWentDown;
            try
            {
                Keyboard.Send(VK_F24, up: false);
                if (await pressed.WaitAsync(2000))
                {
                    Assert.False(await released.WaitAsync(150), "Released raised while key is still down");
                    Keyboard.Send(VK_F24, up: true);
                    Assert.True(await released.WaitAsync(2000), "Released not raised");
                    output.WriteLine($"EXECUTED: hotkey pressed/released verified (attempt {attempt})");
                    return;
                }

                keyWentDown = Keyboard.IsDown(VK_F24);
            }
            finally
            {
                Keyboard.Send(VK_F24, up: true);
            }

            Assert.False(keyWentDown, "F24 reached the system (key state down) but no WM_HOTKEY was raised");
            output.WriteLine($"attempt {attempt}: injected F24 never reached the system, foreground: {Keyboard.ForegroundDescription()}");
            await Task.Delay(300);
            while (await released.WaitAsync(0)) { } // drain a late release from this attempt
        }

        output.WriteLine("SKIPPED: injected keyboard input is blocked on this desktop (elevated foreground window, " +
                         "another program's keyboard hook, or a held modifier). Hotkey registration itself is covered by Registration_reports_conflicts.");
    }

    private static class Keyboard
    {
        // INPUT with the KEYBDINPUT union member; the union starts at offset 8 on x64, total size 40.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        private struct KeyboardInput
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public ushort Vk;
            [FieldOffset(10)] public ushort Scan;
            [FieldOffset(12)] public uint Flags;
            [FieldOffset(16)] public uint Time;
            [FieldOffset(24)] public nuint ExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, KeyboardInput[] inputs, int size);

        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

        public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        public static string? HeldModifier()
        {
            foreach (var (vk, name) in new[] { (0x10, "Shift"), (0x11, "Ctrl"), (0x12, "Alt"), (0x5B, "LWin"), (0x5C, "RWin") })
            {
                if (IsDown(vk)) return name;
            }

            return null;
        }

        public static string ForegroundDescription()
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == 0) return "none";
            GetWindowThreadProcessId(hwnd, out var pid);
            try { return $"{Process.GetProcessById((int)pid).ProcessName} (pid {pid})"; }
            catch (Exception) { return $"pid {pid}"; }
        }

        public static void Send(int vk, bool up)
        {
            var input = new KeyboardInput { Type = 1, Vk = (ushort)vk, Flags = up ? 0x2u : 0 };
            Assert.Equal(1u, SendInput(1, [input], Marshal.SizeOf<KeyboardInput>()));
        }
    }
}
