using Avalonia.Controls;
using Avalonia.Layout;
using BacktestApp.Strategy;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Compact inputs placed directly in the context menus of the scenario chart (refonte §16 and §18): a value becomes
/// an input, a choice a segmented selector, a quantity a numeric input, instead of repeated commands or cascading
/// sub-menus. They reuse the controls and the classes of the Strategy Builder's charter (<c>sb-segments</c>,
/// <c>sb-segment</c>, <c>active</c>, the application's <see cref="NumericUpDown"/>), and every change goes through
/// the same business command as before (undoable, same checks and limits).
/// </summary>
internal sealed partial class StrategyBuilderView
{
    /// <summary>A labelled input row kept open when used, so that the effect of each change can be seen.</summary>
    private static MenuItem MenuInput(string label, Control input)
    {
        var text = Muted(label);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.MinWidth = 110;
        return new MenuItem
        {
            Header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { text, input } },
            StaysOpenOnClick = true
        };
    }

    /// <summary>A segmented selector: one button per option, the current one marked « active ».</summary>
    private static Border Segments<T>(string name, IReadOnlyList<(T Value, string Label)> options, T selected, Action<T> pick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var host = new Border { Name = name, Child = row };
        host.Classes.Add("sb-segments");
        foreach (var (value, label) in options)
        {
            var button = new Button { Content = label, Tag = value };
            button.Classes.Add("sb-segment");
            if (EqualityComparer<T>.Default.Equals(value, selected)) button.Classes.Add("active");
            button.Click += (_, e) =>
            {
                e.Handled = true;
                foreach (var other in row.Children.OfType<Button>()) other.Classes.Remove("active");
                button.Classes.Add("active");
                pick(value);
            };
            row.Children.Add(button);
        }
        return host;
    }

    /// <summary>A whole number within limits; the business command keeps its own checks (it may refuse and explain).</summary>
    private static NumericUpDown Count(string name, int value, int minimum, int maximum, Action<int> set)
    {
        var input = new NumericUpDown
        {
            Name = name, Minimum = minimum, Maximum = maximum, Value = value, Increment = 1, FormatString = "0", Width = 110,
            ShowButtonSpinner = true
        };
        input.ValueChanged += (_, e) =>
        {
            if (e.NewValue is decimal changed && (int)changed != value)
            {
                value = (int)changed;
                set(value);
            }
        };
        return input;
    }

    /// <summary>A choice among labelled values (order of execution…).</summary>
    private static ComboBox Choice<T>(string name, IReadOnlyList<(T Value, string Label)> options, T selected, Action<T> pick)
    {
        var box = new ComboBox
        {
            Name = name, ItemsSource = options.Select(o => o.Label).ToArray(), MinWidth = 180,
            SelectedIndex = Math.Max(0, options.Select(o => o.Value).ToList().FindIndex(v => EqualityComparer<T>.Default.Equals(v, selected)))
        };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0 && !EqualityComparer<T>.Default.Equals(options[box.SelectedIndex].Value, selected))
            {
                selected = options[box.SelectedIndex].Value;
                pick(selected);
            }
        };
        return box;
    }

    /// <summary>Every operator supported by the strategy comparisons, never a reduced set.</summary>
    private static IReadOnlyList<(string, string)> OperatorOptions => StrategyComparison.Operators.Select(o => (o, o)).ToArray();

    private static readonly IReadOnlyList<(bool, string)> ConditionRoles = [(false, "Validation"), (true, "Invalidation")];
}
