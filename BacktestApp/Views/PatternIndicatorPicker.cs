using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Media;
using BacktestApp.Controls;
using LucideAvalonia;
using LucideAvalonia.Enum;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

internal sealed class PatternIndicatorPicker : StackPanel
{
    private readonly TextBox _search = new() { Watermark = "Rechercher un pattern…" };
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
        Width = 304;
        Spacing = 4;
        var header = new Grid { ColumnDefinitions = new("*,Auto") };
        var title = new TextBlock { Text = "PATTERN BUILDER", Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        title.Classes.Add("indicator-picker-section");
        header.Children.Add(title);
        header.Children.Add(Command("Créer…", 1, () => _edit(null)));
        Children.Add(header);
        Children.Add(_search);
        Children.Add(_rows);
        _status.Classes.Add("indicator-picker-section");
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

    private Button Command(string text, int column, Action action, LucideIconNames? icon = null)
    {
        var button = new Button { Content = text, MinHeight = 28, Padding = new Thickness(7, 3) };
        if (icon.HasValue)
        {
            button.Content = new Lucide
            {
                Icon = icon.Value, Width = 14, Height = 14, StrokeThickness = 1.5,
                StrokeBrush = new SolidColorBrush(ChartPalette.Text)
            };
            button.Classes.Add("terminal-icon");
            AutomationProperties.SetName(button, text);
            ToolTip.SetTip(button, text);
        }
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
        foreach (var (id, name) in _catalog.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            var row = new Grid { ColumnDefinitions = new("*,Auto,Auto"), Tag = id };
            var active = _chart.Instances.TryGetValue(id, out var item);
            var toggle = new ToggleButton
            {
                Content = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis },
                IsChecked = active,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(toggle, name);
            toggle.Classes.Add("indicator-choice");
            ToolTip.SetTip(toggle, name);
            toggle.Click += (_, _) =>
            {
                try
                {
                    if (toggle.IsChecked == true) _chart.Add(id);
                    else _chart.Remove(id);
                }
                catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex))
                {
                    toggle.IsChecked = _chart.Instances.ContainsKey(id);
                    _status.Text = ex.Message;
                }
            };
            row.Children.Add(toggle);
            if (item != null)
                row.Children.Add(Command(item.Visible ? "Masquer" : "Afficher", 1,
                    () => _chart.SetVisible(id, !item.Visible), item.Visible ? LucideIconNames.Eye : LucideIconNames.EyeOff));
            row.Children.Add(Command("Modifier", 2, () => _edit(_store.LoadIndicator(id)), LucideIconNames.Pencil));
            _rows.Children.Add(row);
        }
        _status.Text = _chart.Error ?? (_rows.Children.Count == 0
            ? query.Length > 0 ? "Aucun résultat." : "Enregistrez un pattern avec un rectangle pour le retrouver ici."
            : $"{_chart.Instances.Count} sur le graphique · {_catalog.Count} disponibles");
        if (_invalid != 0) _status.Text += $" · {_invalid} définition(s) invalide(s)";
    }
}
