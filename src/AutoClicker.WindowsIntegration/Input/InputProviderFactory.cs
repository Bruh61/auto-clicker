using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;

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
}
