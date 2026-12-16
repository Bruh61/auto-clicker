using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.Core.Engine;

namespace AutoClicker.WindowsIntegration.Input;

/// <summary>Chooses the input technique for a configuration.</summary>
public static class InputProviderFactory
{
    public static IInputProvider CreateGlobal(ClickSettings click)
    {
        PixelPoint? fixedPosition = click.FixedPositionEnabled ? new PixelPoint(click.FixedX, click.FixedY) : null;
        return new GlobalInputProvider(fixedPosition, failSafe: click.FailSafeEnabled && click.FixedPositionEnabled, skipOwnWindows: click.SkipOwnWindows);
    }

    public static IInputProvider CreateWindow(nint window, TargetSettings target, MouseButton button) => target.Delivery switch
    {
        WindowDeliveryMethod.SendMessage => new WindowMessageInputProvider(window, target, synchronous: true),
        WindowDeliveryMethod.UiAutomation => new UiAutomationInputProvider(window, target, button),
        WindowDeliveryMethod.RealCursor => new WindowCursorInputProvider(window, target),
        _ => new WindowMessageInputProvider(window, target, synchronous: false),
    };

    /// <summary>
    /// Window Mode provider for the configured target: a click sequence when <see cref="TargetSettings.UsesSequence"/>,
    /// otherwise the single click point.
    /// </summary>
    public static IInputProvider CreateForTarget(nint window, TargetSettings target, MouseButton button)
    {
        if (!target.UsesSequence) return CreateWindow(window, target, button);

        var steps = new List<(IInputProvider Provider, TimeSpan DelayAfter)>(target.Sequence.Count);
        try
        {
            foreach (var step in target.Sequence)
            {
                steps.Add((CreateWindow(window, target.ForStep(step), button), TimeSpan.FromMilliseconds(step.DelayAfterMs)));
            }
        }
        catch
        {
            foreach (var (provider, _) in steps) provider.Dispose();
            throw;
        }

        return new SequenceInputProvider(steps);
    }
}
