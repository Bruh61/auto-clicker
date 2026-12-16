using System.Diagnostics;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.Core.Engine;

namespace AutoClicker.Core.Tests;

public class SequenceTests
{
    private static (SequenceInputProvider Sequence, FakeInputProvider[] Steps) Build(params int[] delaysMs)
    {
        var fakes = delaysMs.Select(_ => new FakeInputProvider()).ToArray();
        var sequence = new SequenceInputProvider(fakes.Select((f, i) => ((IInputProvider)f, TimeSpan.FromMilliseconds(delaysMs[i]))).ToList());
        return (sequence, fakes);
    }

    [Fact]
    public void Steps_are_clicked_in_order_and_wrap_around()
    {
        var (sequence, steps) = Build(0, 0, 0);
        for (var i = 0; i < 7; i++) Assert.Equal(ClickStatus.Ok, sequence.Click(MouseButton.Left));

        Assert.Equal([3, 2, 2], steps.Select(s => s.Clicks));
        Assert.Equal(1, sequence.CurrentStep);
        Assert.Equal(3, sequence.StepCount);
    }

    [Theory]
    [InlineData(ClickStatus.Skipped)]
    [InlineData(ClickStatus.Backpressure)]
    [InlineData(ClickStatus.Failed)]
    public void Unfinished_click_repeats_the_same_step(ClickStatus status)
    {
        var (sequence, steps) = Build(0, 500);
        steps[0].ClickBehavior = n => n <= 3 ? status : ClickStatus.Ok;

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(status, sequence.Click(MouseButton.Left));
            Assert.Equal(0, sequence.CurrentStep);
        }

        Assert.Equal(ClickStatus.Ok, sequence.Click(MouseButton.Left));
        Assert.Equal(1, sequence.CurrentStep);
        Assert.Equal(0, steps[1].Clicks);
    }

    [Fact]
    public void Delay_is_handed_out_once_after_a_finished_step()
    {
        var (sequence, steps) = Build(0, 250);
        steps[1].ClickBehavior = n => n == 1 ? ClickStatus.Skipped : ClickStatus.Ok;
        Assert.Equal(TimeSpan.Zero, sequence.TakePendingDelay());

        sequence.Click(MouseButton.Left); // step 1, no delay
        Assert.Equal(TimeSpan.Zero, sequence.TakePendingDelay());

        sequence.Click(MouseButton.Left); // step 2 skipped -> no delay
        Assert.Equal(TimeSpan.Zero, sequence.TakePendingDelay());

        sequence.Click(MouseButton.Left); // step 2 done
        Assert.Equal(TimeSpan.FromMilliseconds(250), sequence.TakePendingDelay());
        Assert.Equal(TimeSpan.Zero, sequence.TakePendingDelay());
    }

    [Fact]
    public void Hold_mode_releases_on_the_pressed_step_then_advances()
    {
        var (sequence, steps) = Build(0, 0);
        Assert.Equal(ClickStatus.Ok, sequence.Press(MouseButton.Left));
        Assert.Equal(0, sequence.CurrentStep);
        Assert.Equal(ClickStatus.Ok, sequence.Release(MouseButton.Left));
        Assert.Equal(1, sequence.CurrentStep);
        Assert.Equal((1, 1), (steps[0].Presses, steps[0].Releases));
        Assert.Equal((0, 0), (steps[1].Presses, steps[1].Releases));
    }

    [Fact]
    public void Prepare_and_dispose_reach_every_step()
    {
        var prepared = 0;
        var (sequence, steps) = Build(0, 0, 0);
        foreach (var s in steps) s.OnPrepare = () => prepared++;
        sequence.Prepare();
        sequence.Dispose();
        Assert.Equal(3, prepared);
        Assert.All(steps, s => Assert.True(s.Disposed));
    }

    [Fact]
    public void Empty_sequence_is_rejected()
        => Assert.Throws<ArgumentException>(() => new SequenceInputProvider([]));

    [Fact]
    public async Task Engine_honors_step_delay()
    {
        using var engine = new ClickEngine(new SleepSpinWaiterFactory());
        var (sequence, steps) = Build(0, 300);
        Assert.True(engine.Start(sequence, new EngineRunOptions { TargetCps = 100, LoadProtectionEnabled = false }));
        await Task.Delay(1000);
        await engine.StopAsync();

        // Without the pause this would be ~100 clicks; with it a cycle takes ~310 ms.
        var total = engine.GetSnapshot().TotalClicks;
        Assert.InRange(total, 4, 10);
        Assert.InRange(steps[0].Clicks - steps[1].Clicks, 0, 1);
        Assert.True(steps[0].Disposed && steps[1].Disposed);
    }

    [Fact]
    public async Task Stop_during_a_long_step_delay_is_fast()
    {
        using var engine = new ClickEngine(new SleepSpinWaiterFactory());
        var (sequence, _) = Build(60_000);
        Assert.True(engine.Start(sequence, new EngineRunOptions { TargetCps = 10, LoadProtectionEnabled = false }));
        await Task.Delay(150);

        var sw = Stopwatch.StartNew();
        await engine.StopAsync();
        Assert.True(sw.ElapsedMilliseconds < 500, $"stop took {sw.ElapsedMilliseconds} ms");
        Assert.Equal(1, engine.GetSnapshot().TotalClicks);
    }

    [Fact]
    public void ForStep_takes_position_and_color_and_drops_the_sequence()
    {
        var target = new TargetSettings
        {
            ClientX = 1, ClientY = 2, ColorCheckEnabled = true, ColorCheckRgb = 0x123456, ColorTolerance = 30,
            SequenceEnabled = true, Delivery = WindowDeliveryMethod.RealCursor,
            Sequence = [new() { ClientX = 50, ClientY = 60 }, new() { ClientX = 70, ClientY = 80, ColorRgb = 0xABCDEF }],
        };

        var first = target.ForStep(target.Sequence[0]);
        Assert.Equal((50, 60), (first.ClientX, first.ClientY));
        Assert.False(first.ColorCheckEnabled);
        Assert.False(first.UsesSequence);
        Assert.Equal(WindowDeliveryMethod.RealCursor, first.Delivery);

        var second = target.ForStep(target.Sequence[1]);
        Assert.True(second.ColorCheckEnabled);
        Assert.Equal(0xABCDEF, second.ColorCheckRgb);
        Assert.Equal(30, second.ColorTolerance);
        Assert.Equal((1, 2), (target.ClientX, target.ClientY)); // original untouched
    }

    [Fact]
    public void Clone_copies_steps_deeply_and_normalize_clamps_them()
    {
        var target = new TargetSettings
        {
            Sequence = [new() { Name = new string('x', 60), DelayAfterMs = -5, ColorRgb = 0x1000000, ClientX = 99999 }],
        };
        var copy = target.Clone();
        copy.Sequence[0].ClientX = 1;
        Assert.Equal(99999, target.Sequence[0].ClientX);

        target.Sequence.AddRange(Enumerable.Range(0, 80).Select(_ => new ClickSequenceStep()));
        target.Sequence.Add(null!);
        target.Normalize();
        Assert.Equal(TargetSettings.MaxSequenceSteps, target.Sequence.Count);
        var step = target.Sequence[0];
        Assert.Equal(ClickSequenceStep.MaxNameLength, step.Name.Length);
        Assert.Equal(0, step.DelayAfterMs);
        Assert.Null(step.ColorRgb);
        Assert.Equal(32767, step.ClientX);
    }
}
