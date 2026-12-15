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
    private bool _applyingLimit;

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

    // Per-chart display preference: it hides older occurrences with all their
    // drawings but never limits detection.
    private Control LimitEditor(Guid id, int? maximum)
    {
        var mode = new ComboBox { ItemsSource = new[] { "Illimité", "Limité" }, SelectedIndex = maximum == null ? 0 : 1,
            MinHeight = 28, Width = 104 };
        var count = new NumericUpDown { Minimum = 1, Increment = 1, FormatString = "0", Value = maximum ?? 3,
            Width = 110, MinHeight = 28, IsVisible = maximum != null };
        AutomationProperties.SetName(mode, "Occurrences affichées");
        AutomationProperties.SetName(count, "Nombre maximum d'occurrences affichées");
        void Apply()
        {
            int? value = mode.SelectedIndex == 1 ? Math.Max(1, (int)Math.Round(count.Value ?? 1)) : null;
            count.IsVisible = value != null;
            _applyingLimit = true;
            try { _chart.SetMaxOccurrences(id, value); }
            finally { _applyingLimit = false; }
        }
        mode.SelectionChanged += (_, _) => Apply();
        count.ValueChanged += (_, _) => Apply();
        var panel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6,
            Margin = new Thickness(0, 2, 0, 4) };
        panel.Children.Add(new TextBlock { Text = "Occurrences affichées", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        panel.Children.Add(mode);
        panel.Children.Add(count);
        Grid.SetRow(panel, 1);
        Grid.SetColumnSpan(panel, 3);
        return panel;
    }

    private void RenderRows()
    {
        // A limit edit must not rebuild the field being edited.
        if (_applyingLimit) return;
        _rows.Children.Clear();
        var query = _search.Text?.Trim() ?? "";
        foreach (var (id, name) in _catalog.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            var row = new Grid { ColumnDefinitions = new("*,Auto,Auto"), RowDefinitions = new("Auto,Auto"), Tag = id };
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
            if (item != null) row.Children.Add(LimitEditor(id, item.MaxOccurrences));
            _rows.Children.Add(row);
        }
        _status.Text = _chart.Error ?? (_rows.Children.Count == 0
            ? query.Length > 0 ? "Aucun résultat." : "Enregistrez un pattern avec un rectangle pour le retrouver ici."
            : $"{_chart.Instances.Count} sur le graphique · {_catalog.Count} disponibles");
        if (_invalid != 0) _status.Text += $" · {_invalid} définition(s) invalide(s)";
    }
}
