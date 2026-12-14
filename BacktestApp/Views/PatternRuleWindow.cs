using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Views;

internal sealed class PatternRuleWindow : Window
{
    private readonly PatternPresetLibrary _library;
    private readonly CandleSequencePreview _sequence;
    private readonly PatternPreviewEvaluator _preview;
    private readonly CandlePreviewConfiguration _owner;
    private PatternRule _root;
    private readonly StackPanel _body = new() { Spacing = 8 };
    private readonly WrapPanel _actions = new();
    private readonly TextBlock _error = new() { Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap };

    private readonly bool _tracking;
    private readonly bool _line;
    private readonly bool _geometry;
    internal PatternRuleWindow(PatternPresetLibrary library, CandleSequencePreview sequence,
        Guid candleId, PatternRule root, bool create, bool tracking = false, bool geometry = false, bool line = false)
    {
        _line = line;
        _tracking = tracking;
        _geometry = geometry;
        _library = library;
        _sequence = sequence;
        _preview = new PatternPreviewEvaluator(sequence, library);
        _owner = sequence.Candles.Single(c => c.Id == candleId);
        _root = root;
        Title = tracking ? (line ? "Suivi de la ligne" : "Suivi du rectangle") :
            geometry ? "Condition géométrique" : "Conditions du pattern";
        Width = 940;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var footer = new StackPanel { Spacing = 8, Children = { _error, _actions } };
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                footer,
                new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto }
            }
        };
        if (create) Edit(root, null);
        else Browse();
    }

    private static Button ButtonFor(string label, Action click)
    {
        var button = new Button { Content = label, Margin = new Thickness(3) };
        button.Click += (_, _) => click();
        return button;
    }

    private void Reset()
    {
        _body.Children.Clear();
        _actions.Children.Clear();
        _error.Text = "";
    }

    private void Browse()
    {
        Reset();
        if (_tracking)
            _body.Children.Add(new TextBlock { Text = _line
                ? "N fixe · M en suivi après clôture · LinePrice = prix de la ligne"
                : "N fixe · M en suivi après clôture · Initial = avant prolongement · Rectangle = niveau effectif" });
        else
        {
            var result = _geometry ? _preview.EvaluateCondition(_root) : _preview.Evaluate(_root);
            _body.Children.Add(new TextBlock { Text = $"Prévisualisation · {result.Label}", FontWeight = FontWeight.SemiBold });
        }
        _body.Children.Add(new TextBlock
        {
            Text = "Cochez deux éléments ou plus du même niveau pour les regrouper. NOT inverse le résultat."
        });
        RenderRule(_body, _root, null);
        _actions.Children.Add(ButtonFor("Annuler", () => Close()));
        _actions.Children.Add(ButtonFor("Appliquer", () => Close(_root)));
    }

    private void Change(PatternRule rule)
    {
        _root = _root.Replace(rule);
        Browse();
    }

    private void RenderRule(StackPanel parent, PatternRule rule, CheckBox? selection)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        parent.Children.Add(row);
        if (selection != null) row.Children.Add(selection);
        var not = new CheckBox { Content = "NOT", IsChecked = rule.Negated };
        not.Click += (_, _) => Change(rule with { Negated = not.IsChecked == true });
        row.Children.Add(not);
        row.Children.Add(new TextBlock
        {
            Text = _tracking ? "Suivi" : _preview.ResultFor(rule.Id).Label,
            VerticalAlignment = VerticalAlignment.Center, MaxWidth = 210, TextWrapping = TextWrapping.Wrap
        });
        if (rule.Comparison is { } comparison)
        {
            var owner = _sequence.Candles.Single(c => c.Id == comparison.CandleId);
            row.Children.Add(new TextBlock
            {
                Text = _tracking ? comparison.Describe(_library).Replace("entrée", "M") :
                    $"{owner.ReferenceLabel} · {comparison.Describe(_library)}",
                VerticalAlignment = VerticalAlignment.Center, MaxWidth = 480, TextWrapping = TextWrapping.Wrap
            });
            row.Children.Add(ButtonFor("Modifier", () => Edit(rule, comparison)));
            row.Children.Add(ButtonFor("Supprimer", () =>
            {
                _root = _root.Remove(rule.Id);
                if (_root.Children.IsEmpty) _root = PatternRule.Group([]);
                Browse();
            }));
            return;
        }

        var operation = new ComboBox { ItemsSource = new[] { "AND", "OR" }, SelectedIndex = rule.UseOr ? 1 : 0 };
        operation.SelectionChanged += (_, _) => Change(rule with { UseOr = operation.SelectedIndex == 1 });
        row.Children.Add(operation);
        row.Children.Add(ButtonFor($"+ Filtre · {_owner.ReferenceLabel}", () => Edit(rule, null)));
        var choices = new Dictionary<Guid, CheckBox>();
        row.Children.Add(ButtonFor("Grouper", () =>
        {
            var selected = rule.Children.Where(c => choices[c.Id].IsChecked == true).ToImmutableArray();
            if (selected.Length < 2)
            {
                _error.Text = "Sélectionnez au moins deux éléments dans ce groupe.";
                return;
            }
            var children = rule.Children.RemoveRange(selected).Insert(rule.Children.IndexOf(selected[0]),
                PatternRule.Group(selected) with { UseOr = rule.UseOr });
            Change(rule with { Children = children });
        }));
        if (selection != null)
            row.Children.Add(ButtonFor("Dégrouper", () =>
            {
                if (rule.Negated)
                {
                    _error.Text = "Désactivez NOT avant de dégrouper.";
                    return;
                }
                Change(Flatten(_root, rule));
            }));
        var panel = new StackPanel { Spacing = 4 };
        parent.Children.Add(new Border
        {
            BorderBrush = Brushes.SlateGray, BorderThickness = new Thickness(2, 0, 0, 1),
            Padding = new Thickness(16, 4), Child = panel
        });
        foreach (var child in rule.Children)
        {
            var check = new CheckBox { Content = "Inclure" };
            choices.Add(child.Id, check);
            RenderRule(panel, child, check);
        }
    }

    private static PatternRule Flatten(PatternRule parent, PatternRule group) => parent with
    {
        Children = parent.Children.SelectMany(child => child.Id == group.Id
            ? group.Children : ImmutableArray.Create(Flatten(child, group))).ToImmutableArray()
    };

    private void Edit(PatternRule target, PatternComparison? existing)
    {
        Reset();
        var owner = existing == null ? _owner : _sequence.Candles.Single(c => c.Id == existing.CandleId);
        var editor = new PatternTermEditor(_library, _tracking, _line);
        _body.Children.Add(new TextBlock
        {
            Text = _tracking ? "M = bougie de suivi · N = détection · Décalage vers le passé" :
                $"Entrée = {owner.ReferenceLabel} · N = bougie courante · Décalage vers le passé"
        });
        _body.Children.Add(new TextBlock { Text = "Expression gauche" });
        var left = editor.AddTerm(_body, existing?.Left ?? new(PatternTermKind.Close), Guid.Empty);
        var op = new ComboBox
        {
            ItemsSource = PatternComparison.Operators, SelectedItem = existing?.Operator ?? ">", Width = 100
        };
        var tolerance = new NumericUpDown { Width = 150, Value = existing?.Tolerance ?? 0 };
        var toleranceRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = Equals(op.SelectedItem, "≈"),
            Children = { new TextBlock { Text = "Tolérance absolue ±" }, tolerance }
        };
        op.SelectionChanged += (_, _) => toleranceRow.IsVisible = Equals(op.SelectedItem, "≈");
        _body.Children.Add(op);
        _body.Children.Add(toleranceRow);
        _body.Children.Add(new TextBlock { Text = "Expression droite" });
        var right = editor.AddTerm(_body, existing?.Right ?? new(PatternTermKind.Open), Guid.Empty);
        _actions.Children.Add(ButtonFor("Retour", Browse));
        _actions.Children.Add(ButtonFor("Valider la comparaison", () =>
        {
            try
            {
                var comparison = new PatternComparison(owner.Id, left(true), (string)op.SelectedItem!, right(true),
                    Equals(op.SelectedItem, "≈") ? tolerance.Value ?? -1 : 0);
                if (comparison.Tolerance < 0)
                    throw new InvalidOperationException("Indiquez une tolérance positive ou nulle.");
                _library.ValidateExpressions(null, "", _tracking, comparison.Left, comparison.Right);
                if (_tracking ? comparison.Terms().Any(t => t.FromN && t.Offset > _sequence.PreviousCandleCount)
                    : comparison.RequiredHistory(_sequence) > _sequence.PreviousCandleCount)
                    throw new InvalidOperationException("Référence hors séquence. Ajoutez les bougies nécessaires sur N.");
                Change(existing == null
                    ? target with { Children = target.Children.Add(new PatternRule(Guid.NewGuid(), comparison, [])) }
                    : target with { Comparison = comparison });
            }
            catch (InvalidOperationException exception)
            {
                _error.Text = exception.Message;
            }
        }));
    }
}
