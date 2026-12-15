using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Windowing;
using MarketData.Core.PriceAction;
using System;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Modeless editor of the mathematical presets. Each successful change is applied to the
/// shared library at once and announced through <see cref="Changing"/> and <see cref="Changed"/>.
/// </summary>
internal sealed class PatternPresetWindow : PopupWindow
{
    private readonly PatternPresetLibrary _library;
    private readonly CandleSequencePreview _sequence;
    private TextBlock _error = null!;

    private readonly Func<Guid, bool>? _usedByRectangle;

    /// <summary>Raised before a change is attempted, so the owner can capture an undo snapshot.</summary>
    internal event Action? Changing;

    /// <summary>Raised after a change was applied to the library.</summary>
    internal event Action? Changed;
    internal PatternPresetWindow(PatternPresetLibrary library, CandleSequencePreview sequence,
        Func<Guid, bool>? usedByRectangle = null)
    {
        _usedByRectangle = usedByRectangle;
        _library = library;
        _sequence = sequence;
        Title = "Presets mathématiques";
        Width = 820;
        Height = 580;
        MinWidth = 540;
        MinHeight = 360;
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
        _error = new TextBlock { Classes = { "popup-error" } };
        var footer = new StackPanel { Spacing = 6, Children = { _error, actions } };
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(18), Children = { header, footer, body } };
    }

    private void TryChange(Action change, Guid? selection = null)
    {
        try
        {
            Changing?.Invoke();
            change();
            Changed?.Invoke();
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
            var value = new PatternPreviewEvaluator(_sequence, _library).Number(preset.Expression, 0);
            description.Text = $"{preset.Name} = {_library.Describe(preset)}\nValeur sur N · {value.Label}";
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
                    ActionButton("Confirmer", () => TryChange(() =>
                    {
                        if (_usedByRectangle?.Invoke(preset.Id) == true)
                            throw new InvalidOperationException("Preset utilisé par un dessin.");
                        _library.Remove(preset.Id);
                    }))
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
        var read = new PatternTermEditor(_library).AddTerm(editor, preset.Expression, preset.Id);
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
}
