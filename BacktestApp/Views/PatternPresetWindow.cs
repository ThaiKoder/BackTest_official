using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using System;
using System.Linq;

namespace BacktestApp.Views;

internal sealed class PatternPresetWindow : Window
{
    private readonly PatternPresetLibrary _library;
    private TextBlock _error = null!;

    internal PatternPresetWindow(PatternPresetLibrary library)
    {
        _library = library;
        Title = "Presets mathématiques";
        Width = 820;
        Height = 580;
        MinWidth = 540;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Browse();
    }

    private static Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 6) };
        button.Click += (_, _) => action();
        return button;
    }

    private void Display(Control header, Control body, Control actions)
    {
        _error = new TextBlock { Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap };
        var footer = new StackPanel { Spacing = 6, Children = { _error, actions } };
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(18), Children = { header, footer, body } };
    }

    private void TryChange(Action change, Guid? selection = null)
    {
        try
        {
            change();
            Browse(selection);
        }
        catch (InvalidOperationException exception)
        {
            _error.Text = exception.Message;
        }
    }

    private void Browse(Guid? selection = null)
    {
        var items = _library.Items.ToArray();
        var list = new ListBox { ItemsSource = items, Margin = new Thickness(0, 8) };
        var description = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8) };
        var buttons = new WrapPanel();
        list.SelectionChanged += (_, _) =>
        {
            _error.Text = "";
            buttons.Children.Clear();
            if (list.SelectedItem is not PatternPreset preset) return;
            description.Text = $"{preset.Name} = {_library.Describe(preset)}";
            buttons.Children.Add(ActionButton("Modifier", () => Edit(preset)));
            buttons.Children.Add(ActionButton("Dupliquer", () =>
                Edit(preset with { Id = Guid.NewGuid(), Name = preset.Name + " (copie)" })));
            if (_library.IsDefault(preset.Id))
                buttons.Children.Add(ActionButton("Restaurer", () =>
                    TryChange(() => _library.Restore(preset.Id), preset.Id)));
            buttons.Children.Add(ActionButton("Supprimer", () => ConfirmRemoval(preset)));
        };
        var toolbar = new WrapPanel();
        toolbar.Children.Add(ActionButton("Nouveau", () =>
            Edit(new PatternPreset(Guid.NewGuid(), "", new(PatternTermKind.Close)))));
        var missing = _library.MissingDefaults.ToArray();
        if (missing.Length > 0)
        {
            var choices = new ComboBox { ItemsSource = missing, SelectedIndex = 0 };
            toolbar.Children.Add(choices);
            toolbar.Children.Add(ActionButton("Rétablir le preset supprimé", () =>
            {
                if (choices.SelectedItem is PatternPreset original)
                    TryChange(() => _library.Restore(original.Id), original.Id);
            }));
        }
        toolbar.Children.Add(ActionButton("Fermer", Close));
        Display(toolbar, list, new StackPanel
        {
            Children = { new ScrollViewer { Content = description, MaxHeight = 120 }, buttons }
        });
        list.SelectedItem = items.FirstOrDefault(p => p.Id == selection) ?? items.FirstOrDefault();
        if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
    }

    private void ConfirmRemoval(PatternPreset preset)
    {
        Display(new TextBlock { Text = $"Supprimer « {preset.Name} » ?", TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = _library.Describe(preset), TextWrapping = TextWrapping.Wrap },
            new WrapPanel
            {
                Children =
                {
                    ActionButton("Annuler", () => Browse(preset.Id)),
                    ActionButton("Confirmer", () => TryChange(() => _library.Remove(preset.Id)))
                }
            });
    }

    private void Edit(PatternPreset preset)
    {
        var name = new TextBox { Text = preset.Name, Watermark = "Nom du preset" };
        var header = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                name,
                new TextBlock
                {
                    Text = "Entrée désigne la bougie reçue par le preset. N désigne la bougie courante du pattern. " +
                           "Le décalage se compte en bougies vers le passé.",
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };
        var editor = new StackPanel { Margin = new Thickness(0, 12) };
        var read = AddTerm(editor, preset.Expression, preset.Id);
        Display(header, new ScrollViewer
        {
            Content = editor,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
        }, new WrapPanel
        {
            Children =
            {
                ActionButton("Annuler", () => Browse(preset.Id)),
                ActionButton("Enregistrer", () => TryChange(() =>
                    _library.Save(preset with { Name = name.Text ?? "", Expression = read(true) }), preset.Id))
            }
        });
    }

    private Func<bool, PatternTerm> AddTerm(StackPanel parent, PatternTerm initial, Guid owner, bool period = false)
    {
        var kind = new ComboBox
        {
            ItemsSource = period
                ? new[] { PatternTermKind.Parameter, PatternTermKind.Constant }
                : Enum.GetValues<PatternTermKind>(),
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

        var anchor = new ComboBox { ItemsSource = new[] { "Entrée", "N" }, SelectedIndex = initial.FromN ? 1 : 0 };
        var offset = new NumericUpDown { Minimum = 0, Maximum = int.MaxValue, Value = initial.Offset, Width = 110 };
        var parameter = new TextBox { Text = initial.ParameterName, Watermark = "Paramètre", Width = 140 };
        var value = new NumericUpDown { Value = initial.Value, Width = 145 };
        var targets = _library.Items.Where(p => p.Id != owner).ToArray();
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
            if (selected is PatternTermKind.Parameter or PatternTermKind.Constant) options.Children.Add(value);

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
            if (selected is PatternTermKind.Constant or PatternTermKind.Parameter)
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
