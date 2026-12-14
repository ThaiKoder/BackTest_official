using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using System;
using System.Linq;

namespace BacktestApp.Views;

internal sealed class PatternTermEditor(PatternPresetLibrary library, bool tracking = false, bool line = false)
{
    internal Func<bool, PatternTerm> AddTerm(StackPanel parent, PatternTerm initial, Guid owner, bool period = false)
    {
        var kind = new ComboBox
        {
            ItemsSource = period
                ? new[] { PatternTermKind.Parameter, PatternTermKind.Constant }
                : Enum.GetValues<PatternTermKind>().Where(k => k < PatternTermKind.RectangleTop ||
                    tracking && line == (k == PatternTermKind.LinePrice)).ToArray(),
            SelectedItem = initial.Kind, Width = 138
        };
        var options = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 3) };
        if (period) row.Children.Add(new TextBlock { Text = "Période", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(kind);
        row.Children.Add(options);
        parent.Children.Add(row);
        var children = new StackPanel { Margin = new Thickness(24, 0, 0, 0) };
        parent.Children.Add(children);

        var anchor = new ComboBox { ItemsSource = new[] { tracking ? "M" : "Entrée", "N" }, SelectedIndex = initial.FromN ? 1 : 0 };
        var offset = new NumericUpDown { Minimum = 0, Maximum = int.MaxValue, Value = initial.Offset, Width = 110 };
        var parameter = new TextBox { Text = initial.ParameterName, Watermark = "Paramètre", Width = 140 };
        var value = new NumericUpDown { Value = initial.Value, Width = 145 };
        var targets = library.Items.Where(p => p.Id != owner).ToArray();
        var reference = new ComboBox
        {
            ItemsSource = targets, SelectedItem = targets.FirstOrDefault(p => p.Id == initial.Reference),
            PlaceholderText = "Choisir un preset", MinWidth = 160
        };
        Func<bool, PatternTerm>? left = null, right = null;
        PatternTermKind? previous = null;
        void Refresh()
        {
            if (kind.SelectedItem is not PatternTermKind selected) return;
            options.Children.Clear();
            if (selected == PatternTermKind.Preset) options.Children.Add(reference);
            if (selected is PatternTermKind.Open or PatternTermKind.High or PatternTermKind.Low
                or PatternTermKind.Close or PatternTermKind.Preset)
            {
                options.Children.Add(anchor);
                options.Children.Add(new TextBlock { Text = "−", VerticalAlignment = VerticalAlignment.Center });
                options.Children.Add(offset);
            }
            if (selected == PatternTermKind.Parameter) options.Children.Add(parameter);
            if (selected is PatternTermKind.Parameter or PatternTermKind.Constant or PatternTermKind.Percent) options.Children.Add(value);

            if (selected == PatternTermKind.Percent)
                options.Children.Add(new TextBlock { Text = "%  (30 % = 0,30)", VerticalAlignment = VerticalAlignment.Center });

            int arity = PatternTerm.Arity(selected);
            if (previous is { } old && PatternTerm.Arity(old) == arity &&
                old != PatternTermKind.Average && selected != PatternTermKind.Average) return;
            var first = left?.Invoke(false) ?? initial.Left;
            var second = right?.Invoke(false) ?? initial.Right;
            children.Children.Clear();
            left = arity > 0 ? AddTerm(children, first ?? new(PatternTermKind.Close), owner) : null;
            bool average = selected == PatternTermKind.Average;
            if (average && second?.Kind is not (PatternTermKind.Parameter or PatternTermKind.Constant))
                second = new(PatternTermKind.Parameter, Value: 14, ParameterName: "period");
            right = arity == 2 ? AddTerm(children, second ?? new(PatternTermKind.Open), owner, average) : null;
            previous = selected;
        }
        Refresh();
        kind.SelectionChanged += (_, _) => Refresh();
        return validate =>
        {
            var selected = (PatternTermKind)kind.SelectedItem!;
            if (selected >= PatternTermKind.RectangleTop) return new PatternTerm(selected);
            if (selected is PatternTermKind.Constant or PatternTermKind.Parameter or PatternTermKind.Percent)
            {
                if (validate && value.Value == null)
                    throw new InvalidOperationException("Renseignez la valeur numérique.");
                return new PatternTerm(selected, Value: value.Value ?? 0, ParameterName:
                    selected == PatternTermKind.Parameter ? parameter.Text?.Trim() ?? "" : "");
            }
            if (PatternTerm.Arity(selected) > 0)
                return new PatternTerm(selected, left?.Invoke(validate), right?.Invoke(validate));

            if (validate && (offset.Value is not decimal bars || decimal.Truncate(bars) != bars))
                throw new InvalidOperationException("Le décalage doit être un nombre entier de bougies.");
            return new PatternTerm(selected,
                Reference: selected == PatternTermKind.Preset ? (reference.SelectedItem as PatternPreset)?.Id : null,
                FromN: anchor.SelectedIndex == 1, Offset: (int)(offset.Value ?? 0));
        };
    }
}
