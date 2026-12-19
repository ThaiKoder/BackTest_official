using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using LucideAvalonia;
using LucideAvalonia.Enum;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>A tool of a family: its control name, its icon, its label and its tooltip.</summary>
internal sealed record ToolFamilyItem(string Name, LucideIconNames Icon, string Label, string Tip);

/// <summary>
/// One toolbar button for a family of tools. Its tools are toggles of a <see cref="MenuButton"/> panel: they take no
/// permanent place, and adding one never changes the toolbar. Choosing a tool closes the panel; the button then shows the
/// icon of the active tool. What a tool does belongs to the owner, through <see cref="ToggleButton.IsChecked"/>.
/// </summary>
internal sealed class ToolFamily
{
    private readonly List<(ToggleButton Button, ToolFamilyItem Item)> _tools = [];
    private readonly StackPanel _panel = new() { MinWidth = 150 };
    private readonly Lucide _icon;
    private readonly LucideIconNames _familyIcon;
    private readonly string _label;

    internal ToolFamily(string name, string label, LucideIconNames icon)
    {
        _familyIcon = icon;
        _label = label;
        _icon = new Lucide { Icon = icon, Width = 17, Height = 17, StrokeThickness = 1.6 };
        Menu = new MenuButton(label, _icon, _panel, PlacementMode.RightEdgeAlignedTop, name);
        Menu.Trigger.Classes.Add("sb-tool");
        _icon[!Lucide.StrokeBrushProperty] = Menu.Trigger[!TemplatedControl.ForegroundProperty];
    }

    /// <summary>The single control placed in the toolbar.</summary>
    internal MenuButton Menu { get; }

    /// <summary>Icon shown by the toolbar button: the active tool's, otherwise the family's.</summary>
    internal LucideIconNames ShownIcon => _icon.Icon;

    internal IEnumerable<ToggleButton> Tools => _tools.Select(t => t.Button);

    internal ToggleButton Add(ToolFamilyItem item)
    {
        var glyph = new Lucide { Icon = item.Icon, Width = 15, Height = 15, StrokeThickness = 1.6 };
        var button = new ToggleButton
        {
            Name = item.Name,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children = { glyph, new TextBlock { Text = item.Label, VerticalAlignment = VerticalAlignment.Center } }
            }
        };
        button.Classes.Add(MenuButton.ItemClass);
        glyph[!Lucide.StrokeBrushProperty] = button[!TemplatedControl.ForegroundProperty];
        ToolTip.SetTip(button, item.Tip);
        AutomationProperties.SetName(button, item.Label);
        button.IsCheckedChanged += (_, _) => ShowActive();
        _tools.Add((button, item));
        _panel.Children.Add(button);
        return button;
    }

    private void ShowActive()
    {
        var active = _tools.FirstOrDefault(t => t.Button.IsChecked == true).Item;
        _icon.Icon = active?.Icon ?? _familyIcon;
        Menu.Trigger.Classes.Set("active", active != null);
        string label = active == null ? _label : $"{_label} : {active.Label}";
        AutomationProperties.SetName(Menu.Trigger, label);
        ToolTip.SetTip(Menu.Trigger, label);
    }
}
