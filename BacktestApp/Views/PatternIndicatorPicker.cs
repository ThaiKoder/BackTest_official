using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using BacktestApp.Controls;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

internal sealed class PatternIndicatorPicker : StackPanel
{
    private readonly TextBox _search = new() { Watermark = "Rechercher un indicateur…" };
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly PatternDefinitionStore _store;
    private readonly PatternChartIndicators _chart;
    private readonly Action<PatternDocument?> _edit;
    private IReadOnlyList<(Guid Id, string Name)> _catalog = [];
    private int _invalid;

    internal PatternIndicatorPicker(PatternDefinitionStore store, PatternChartIndicators chart,
        Action<PatternDocument?> edit)
    {
        _store = store;
        _chart = chart;
        _edit = edit;
        Width = 390;
        Spacing = 7;
        var header = new Grid { ColumnDefinitions = new("*,Auto") };
        var title = new TextBlock { Text = "INDICATEURS · PATTERN BUILDER",
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        title.Classes.Add("indicator-picker-title");
        header.Children.Add(title);
        header.Children.Add(Command("Créer…", 1, () => _edit(null)));
        Children.Add(header);
        Children.Add(_search);
        Children.Add(new ScrollViewer { MaxHeight = 340, Content = _rows,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Children.Add(_status);
        _search.TextChanged += (_, _) => RenderRows();
        AttachedToVisualTree += (_, _) =>
        {
            _store.CatalogChanged += Reload;
            _chart.Changed += RenderRows;
            Reload();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _store.CatalogChanged -= Reload;
            _chart.Changed -= RenderRows;
        };
    }

    private Button Command(string text, int column, Action action)
    {
        var button = new Button { Content = text, MinHeight = 28, Padding = new Thickness(7, 3) };
        Grid.SetColumn(button, column);
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex)) { _status.Text = ex.Message; }
        };
        return button;
    }

    private void Reload()
    {
        try
        {
            _catalog = _store.Catalog(out _invalid, _chart);
            RenderRows();
        }
        catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex))
        {
            _catalog = [];
            _rows.Children.Clear();
            _status.Text = ex.Message;
        }
    }

    private void RenderRows()
    {
        _rows.Children.Clear();
        var query = _search.Text?.Trim() ?? "";
        foreach (var (id, name) in _catalog.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                     .OrderByDescending(item => _chart.Instances.ContainsKey(item.Id)))
        {
            var row = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto"), ColumnSpacing = 4, Tag = id };
            var label = new TextBlock { Text = name, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(label, name);
            row.Children.Add(label);
            if (_chart.Instances.TryGetValue(id, out var item))
            {
                label.FontWeight = FontWeight.SemiBold;
                row.Children.Add(Command(item.Visible ? "Masquer" : "Afficher", 1,
                    () => _chart.SetVisible(id, !item.Visible)));
                row.Children.Add(Command("Retirer", 3, () =>
                {
                    _chart.Remove(id);
                    Reload();
                }));
            }
            else row.Children.Add(Command("Ajouter", 1, () => _chart.Add(id)));
            row.Children.Add(Command("Modifier", 2, () => _edit(_store.LoadIndicator(id))));
            _rows.Children.Add(row);
        }
        _status.Text = _chart.Error ?? (_rows.Children.Count == 0
            ? query.Length > 0 ? "Aucun résultat." : "Enregistrez un pattern avec un rectangle pour le retrouver ici."
            : $"{_chart.Instances.Count} sur le graphique · {_catalog.Count} disponibles");
        if (_invalid != 0) _status.Text += $" · {_invalid} définition(s) invalide(s)";
    }
}
