using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using System;

namespace BacktestApp.Controls;

/// <summary>
/// Compact command that opens a light-dismiss panel next to itself (a toolbar group, a selector, a
/// « ⋯ » menu). The panel is a <see cref="Popup"/> kept in the logical tree, so its commands exist
/// while it is closed (keyboard access, automation and tests reach them). A click on a control of
/// class <c>menu-item</c> inside the panel closes it, unless it also has <c>keep-open</c>; other controls
/// (check boxes, inputs) keep it open. Escape closes it.
/// </summary>
internal sealed class MenuButton : Panel
{
    internal const string ItemClass = "menu-item";

    /// <summary>An item that keeps the panel open (a first click asking for confirmation).</summary>
    internal const string KeepOpenClass = "keep-open";

    private readonly Popup _popup;
    private readonly Border _surface;

    internal MenuButton(string label, object content, Control panel, PlacementMode placement = PlacementMode.BottomEdgeAlignedLeft,
        string? name = null)
    {
        Trigger = new Button { Name = name, Content = content };
        AutomationProperties.SetName(Trigger, label);
        ToolTip.SetTip(Trigger, label);
        _surface = new Border { Child = panel };
        _surface.Classes.Add("menu-surface");
        _popup = new Popup
        {
            Child = _surface, PlacementTarget = Trigger, Placement = placement, IsLightDismissEnabled = true,
            HorizontalOffset = placement is PlacementMode.RightEdgeAlignedTop ? 4 : 0,
            VerticalOffset = placement is PlacementMode.RightEdgeAlignedTop ? 0 : 4
        };
        Trigger.Click += (_, _) => IsOpen = !IsOpen;
        _popup.Opened += (_, _) => { Trigger.Classes.Add("open"); Opened?.Invoke(); };
        _popup.Closed += (_, _) => Trigger.Classes.Remove("open");
        _surface.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Control { Classes: var classes } && classes.Contains(ItemClass) && !classes.Contains(KeepOpenClass))
                IsOpen = false;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        Trigger.KeyDown += CloseOnEscape;
        _surface.KeyDown += CloseOnEscape;
        Children.Add(Trigger);
        Children.Add(_popup);
    }

    private void CloseOnEscape(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !IsOpen) return;
        IsOpen = false;
        e.Handled = true;
    }

    /// <summary>The visible command; its style classes are those of the toolbar it belongs to.</summary>
    internal Button Trigger { get; }

    /// <summary>Content of the panel (built by the owner, possibly refreshed before each opening).</summary>
    internal Control MenuPanel => (Control)_surface.Child!;

    /// <summary>Raised when the panel opens, so that the owner can refresh what it shows.</summary>
    internal event Action? Opened;

    internal bool IsOpen
    {
        get => _popup.IsOpen;
        set
        {
            // A panel can only open from a button shown in a window.
            if (value && TopLevel.GetTopLevel(Trigger) == null) return;
            _popup.IsOpen = value;
        }
    }
}
