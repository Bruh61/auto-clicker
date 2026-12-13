using System.Windows.Automation;
using AutoClicker.Core.Abstractions;
using AutoClicker.Core.Configuration;
using AutoClicker.WindowsIntegration.Windows;

namespace AutoClicker.WindowsIntegration.Input;

/// <summary>
/// Window Mode via Windows UI Automation: performs the element's own action (Invoke, Toggle, Select, Expand/Collapse)
/// on the control under the configured point. Independent of the cursor, of window focus and even of the window being
/// covered. Works for standard Win32, WinForms, WPF, UWP/WinUI and many web/Electron controls that expose accessibility.
/// <para>
/// It is an <em>action</em>, not a mouse click: only the left button is meaningful, no hold duration, and controls
/// without an accessibility action (canvases, games, custom-drawn surfaces) cannot be used.
/// Each call is a cross-process COM round trip, so the achievable rate depends on the target (typically 100–1000/s).
/// </para>
/// </summary>
public sealed class UiAutomationInputProvider : IInputProvider
{
    private readonly nint _root;
    private readonly TargetSettings _target;
    private readonly MouseButton _button;
    private AutomationElement? _element;
    private Action? _action;

    public UiAutomationInputProvider(nint rootWindow, TargetSettings target, MouseButton button)
    {
        _root = rootWindow;
        _target = target.Clone();
        _button = button;
    }

    public string Name => "UI Automation";

    public string? LastError { get; private set; }

    /// <summary>Human-readable description of the resolved element, e.g. <c>Button "OK" · Invoke</c>.</summary>
    public string? ElementDescription { get; private set; }

    public void Prepare()
    {
        if (_button != MouseButton.Left)
        {
            throw new InputPreparationException("UI Automation only supports the primary action (left button).");
        }

        if (!WindowManager.IsAlive(_root)) throw new InputPreparationException("The target window no longer exists.");
        Resolve();
    }

    public ClickStatus Click(MouseButton button) => Perform(retry: true);

    /// <summary>UI Automation has no button-down state: the action happens on press, release is a no-op.</summary>
    public ClickStatus Press(MouseButton button) => Perform(retry: true);

    public ClickStatus Release(MouseButton button) => ClickStatus.Ok;

    public InputHealth CheckHealth() => WindowManager.ProbeResponsiveness(_root) switch
    {
        WindowResponsiveness.Closed => InputHealth.TargetLost,
        WindowResponsiveness.NotResponding => InputHealth.Unresponsive,
        _ => InputHealth.Healthy,
    };

    public void Dispose()
    {
        _element = null;
        _action = null;
    }

    private ClickStatus Perform(bool retry)
    {
        try
        {
            _action!.Invoke();
            return ClickStatus.Ok;
        }
        catch (ElementNotAvailableException)
        {
            if (!WindowManager.IsAlive(_root))
            {
                LastError = "The target window was closed.";
                return ClickStatus.TargetLost;
            }

            if (retry)
            {
                // The UI was rebuilt: resolve the element again once.
                try
                {
                    Resolve();
                    return Perform(retry: false);
                }
                catch (InputPreparationException ex)
                {
                    LastError = ex.Message;
                    return ClickStatus.Failed;
                }
            }

            LastError = "The UI element is no longer available.";
            return ClickStatus.Failed;
        }
        catch (ElementNotEnabledException)
        {
            LastError = "The UI element is disabled.";
            return ClickStatus.Failed;
        }
        catch (InvalidOperationException ex)
        {
            LastError = ex.Message;
            return ClickStatus.Failed;
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            LastError = $"UI Automation error 0x{ex.HResult:X8}.";
            return ClickStatus.Failed;
        }
        catch (TimeoutException)
        {
            LastError = "UI Automation call timed out.";
            return ClickStatus.Backpressure;
        }
    }

    private void Resolve()
    {
        var (width, height) = WindowManager.GetClientSize(_root);
        var client = _target.ResolveClientPoint(width, height);
        var screen = WindowManager.ClientToScreenPoint(_root, client)
                     ?? throw new InputPreparationException("Could not map the click position to the screen.");

        AutomationElement root;
        try
        {
            root = AutomationElement.FromHandle(_root);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            throw new InputPreparationException("UI Automation cannot access the target window.");
        }

        var point = new System.Windows.Point(screen.X, screen.Y);
        var hit = FindDeepestAt(root, point);

        for (var element = hit; element is not null; element = TreeWalker.ControlViewWalker.GetParent(element))
        {
            var action = ActionFor(element, out var pattern);
            if (action is not null)
            {
                _element = element;
                _action = action;
                var info = element.Current;
                var type = info.ControlType?.ProgrammaticName?.Replace("ControlType.", "") ?? "Element";
                ElementDescription = $"{type} \"{info.Name}\" · {pattern}";
                return;
            }

            if (element == root) break;
        }

        throw new InputPreparationException("No UI element with a click action (Invoke/Toggle/Select/Expand) at this position.");
    }

    private static AutomationElement FindDeepestAt(AutomationElement root, System.Windows.Point point)
    {
        var walker = TreeWalker.ControlViewWalker;
        var current = root;
        for (var depth = 0; depth < 64; depth++)
        {
            AutomationElement? hit = null;
            var siblings = 0;
            for (var child = walker.GetFirstChild(current); child is not null && siblings < 2000; child = walker.GetNextSibling(child), siblings++)
            {
                System.Windows.Rect bounds;
                try
                {
                    bounds = child.Current.BoundingRectangle;
                }
                catch (ElementNotAvailableException)
                {
                    continue;
                }

                if (!bounds.IsEmpty && bounds.Contains(point))
                {
                    hit = child;
                    break;
                }
            }

            if (hit is null) break;
            current = hit;
        }

        return current;
    }

    private static Action? ActionFor(AutomationElement element, out string pattern)
    {
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var p) && p is InvokePattern invoke)
        {
            pattern = "Invoke";
            return invoke.Invoke;
        }

        if (element.TryGetCurrentPattern(TogglePattern.Pattern, out p) && p is TogglePattern toggle)
        {
            pattern = "Toggle";
            return toggle.Toggle;
        }

        if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p) && p is SelectionItemPattern select)
        {
            pattern = "Select";
            return select.Select;
        }

        if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p) && p is ExpandCollapsePattern expand)
        {
            pattern = "Expand/Collapse";
            return () =>
            {
                if (expand.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) expand.Expand();
                else expand.Collapse();
            };
        }

        pattern = "";
        return null;
    }
}
