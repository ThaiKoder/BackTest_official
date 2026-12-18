using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using BacktestApp.Controls;
using BacktestApp.Windowing;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BacktestApp.Views;

/// <summary>
/// A saved pattern as shown in the library: its definition, candle count, category and a thumbnail
/// of its candles (blue: either direction, green: bullish, red: bearish). <see cref="Problem"/>
/// explains why a definition cannot be read.
/// </summary>
internal sealed record PatternLibraryEntry(SavedPatternDefinition Definition, int CandleCount, string Category,
    PatternIllustration Thumbnail, int Conditions, int Drawings, string? Problem, bool IsCurrent)
{
    internal string Count => CandleCount switch { 0 => "?", 1 => "1 bougie", var n => $"{n} bougies" };

    internal string Caption => Category == Count ? Count : $"{Count}   ·   {Category}";

    public override string ToString() => $"{Definition.Name}   ·   {Caption}";
}

/// <summary>
/// Modeless library of saved patterns, shown as a searchable gallery of thumbnails generated from
/// the saved candles. The current pattern and its unsaved state are read live from the builder,
/// which may change while the window stays open.
/// </summary>
internal sealed class PatternLibraryWindow : PopupWindow<PatternDocument>
{
    internal const double TileWidth = 168;
    private const double ThumbnailHeight = 92;
    private const int ThumbnailCandles = 12;

    private readonly PatternDefinitionStore _storage;
    private readonly Func<PatternDocument> _current;
    private readonly Func<bool> _isDirty;
    internal Func<Guid, bool>? IsPatternActive { get; init; }
    internal Action<Guid>? RemoveActive { get; init; }
    private readonly ListBox _list;
    private readonly WrapPanel _actions = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private PatternLibraryEntry[] _entries = [];
    private PatternLibraryEntry[] _all = [];
    private Dictionary<string, List<Guid>> _categories = [];
    private readonly TextBox _search = new() { Watermark = "Rechercher un pattern", Name = "PatternSearch", MinWidth = 220 };
    private readonly ComboBox _filter = new() { MinWidth = 180 };
    private readonly ComboBox _target = new() { MinWidth = 180 };
    private readonly TextBox _name = new() { Watermark = "Nom de catégorie", Width = 180 };
    private readonly CheckBox _byCount = new() { Content = "Trier par nombre de bougies" };
    private readonly TextBlock _detail = new() { TextWrapping = TextWrapping.Wrap, MaxHeight = 62 };
    private readonly TextBlock _empty = new() { Classes = { "popup-hint" }, IsVisible = false, Margin = new Thickness(0, 0, 0, 8) };
    // Definitions are parsed once per saved version.
    private readonly Dictionary<(Guid, DateTimeOffset, string), (int Count, PatternIllustration Thumbnail, int Conditions, int Drawings, string? Problem)> _parsed = [];

    internal bool CurrentDeleted { get; private set; }

    internal PatternLibraryWindow(PatternDefinitionStore storage, Func<PatternDocument> current, Func<bool> isDirty)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(isDirty);
        _storage = storage;
        _current = current;
        _isDirty = isDirty;
        Title = "Patterns enregistrés";
        Width = 980;
        Height = 680;
        MinWidth = 420;
        MinHeight = 340;
        GalleryTile.AddStyles(Styles);
        var item = new Style(x => x.OfType<ListBoxItem>());
        item.Setters.Add(new Setter(ListBoxItem.PaddingProperty, new Thickness(0)));
        item.Setters.Add(new Setter(ListBoxItem.MarginProperty, new Thickness(0, 0, 8, 8)));
        Styles.Add(item);
        var header = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
        WrapPanel Row(params Control[] controls)
        {
            var row = new WrapPanel();
            foreach (var control in controls)
            {
                control.Margin = new Thickness(0, 0, 8, 4);
                row.Children.Add(control);
            }
            return row;
        }
        Button Command(string text, Action action)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => Run(action);
            return button;
        }
        header.Children.Add(Row(_search, _filter, _byCount));
        header.Children.Add(Row(_name, Command("Créer une catégorie", () => SaveCategory(false)),
            Command("Renommer la catégorie filtrée", () => SaveCategory(true))));
        var assignment = Row(_target, Command("Classer la sélection", () => Classify(
            _target.SelectedIndex > 0 ? (string?)_target.SelectedItem : null)));
        var footer = new StackPanel { Spacing = 8, Children = { _detail, assignment, _message, _actions } };
        // Tiles keep their own width: a filtered-out pattern leaves no hole in the grid.
        _list = new ListBox
        {
            Name = "PatternGallery",
            Margin = new Thickness(0, 0, 0, 12),
            Background = Brushes.Transparent,
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { Orientation = Orientation.Horizontal }),
            ItemTemplate = new FuncDataTemplate<PatternLibraryEntry>((entry, _) => entry == null ? new Border() : CreateTile(entry))
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        DockPanel.SetDock(_empty, Avalonia.Controls.Dock.Top);
        Content = new DockPanel { Margin = new Thickness(16), Children = { header, footer, _empty, _list } };
        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) Filter();
        };
        _filter.SelectionChanged += (_, _) => Filter();
        _byCount.IsCheckedChanged += (_, _) => Filter();
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedIndex < 0 || _list.SelectedIndex >= _entries.Length) return;
            var entry = Selected();
            _target.SelectedItem = entry.Category;
            _detail.Text = entry.Problem ?? entry.Definition.Description;
            ToolTip.SetTip(_detail, string.IsNullOrEmpty(_detail.Text) ? null : _detail.Text);
        };
        // A double click loads the pattern, as « Charger ».
        _list.DoubleTapped += (_, e) =>
        {
            if (!_list.IsEnabled || _list.SelectedItem is not PatternLibraryEntry) return;
            e.Handled = true;
            Run(Load);
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || _list.SelectedItem is not PatternLibraryEntry) return;
            e.Handled = true;
            Run(Load);
        };
        _list.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsEnabledProperty) header.IsEnabled = assignment.IsEnabled = _list.IsEnabled;
        };
        Run(() => Refresh());
    }

    /// <summary>Patterns shown by the current filter, search and order.</summary>
    internal IReadOnlyList<PatternLibraryEntry> VisibleEntries => _entries;

    internal PatternLibraryEntry? SelectedEntry => _list.SelectedItem as PatternLibraryEntry;

    internal string Search
    {
        get => _search.Text ?? "";
        set => _search.Text = value;
    }

    private void Run(Action operation)
    {
        try { operation(); }
        catch (Exception e) when (IsDocumentError(e))
        {
            _message.Text = e.Message;
        }
    }

    internal static bool IsDocumentError(Exception e) => PatternDefinitionStore.IsDefinitionError(e);

    private void Add(string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6) };
        button.Click += (_, _) => Run(action);
        _actions.Children.Add(button);
    }

    private string Category(Guid id) =>
        _categories.FirstOrDefault(pair => pair.Value.Contains(id)).Key ?? "Sans catégorie";

    private void SaveCategory(bool rename)
    {
        if (rename && _filter.SelectedIndex < 2)
            throw new InvalidOperationException("Filtrez d’abord la catégorie à renommer.");
        var name = (_name.Text ?? "").Trim();
        _storage.SavePatternCategory(name, rename ? (string?)_filter.SelectedItem : null);
        _name.Text = "";
        Refresh(rename ? name : "Toutes les catégories");
        _target.SelectedItem = name;
        _message.Text = rename ? "Catégorie renommée." : "Catégorie créée. Sélectionnez un pattern à classer.";
    }

    private void Classify(string? category)
    {
        var id = Selected().Definition.Id;
        _storage.ClassifyPattern(id, category);
        Refresh();
        _message.Text = "Classement enregistré.";
    }

    private void Refresh(string? filter = null)
    {
        filter ??= _filter.SelectedItem as string;
        _categories = _storage.LoadPatternCategories();
        Guid currentId = _current().Sequence.Id;
        _all = _storage.LoadAll().Select(definition =>
        {
            var key = (definition.Id, definition.UpdatedAtUtc, definition.Json);
            if (!_parsed.TryGetValue(key, out var parsed)) _parsed[key] = parsed = Parse(definition);
            return new PatternLibraryEntry(definition, parsed.Count, Category(definition.Id), parsed.Thumbnail,
                parsed.Conditions, parsed.Drawings, parsed.Problem, definition.Id == currentId);
        }).ToArray();
        string[] names = ["Sans catégorie", .. _categories.Keys.Order(StringComparer.OrdinalIgnoreCase)];
        _target.ItemsSource = names;
        _filter.ItemsSource = new[] { "Toutes les catégories" }.Concat(names).ToArray();
        _filter.SelectedItem = filter != null && names.Contains(filter) ? filter : "Toutes les catégories";
        Filter();
    }

    // The thumbnail draws the saved candles, green and red ones with the wick and body proportions of the
    // « Presets mathématiques » as long as the pattern's conditions stay true.
    private static (int, PatternIllustration, int, int, string?) Parse(SavedPatternDefinition definition)
    {
        try
        {
            var document = PatternDocument.Load(definition);
            var candles = document.Sequence.Candles;
            var library = PatternPresetLibrary.FromDefinitions(document.Presets, document.Conditions);
            var drawn = PatternIllustrationBuilder.Proportioned(document.Sequence, library).Candles
                .Where(c => c.BarsAgo < ThumbnailCandles).ToArray();
            return (candles.Count, new PatternIllustration(drawn, [], candles.Count, null),
                document.Conditions.Leaves().Count(), document.Rectangles.Length, null);
        }
        catch (Exception e) when (IsDocumentError(e) || e is KeyNotFoundException)
        {
            int count = 0;
            try
            {
                using var json = JsonDocument.Parse(definition.Json);
                count = json.RootElement.GetProperty("sequence").GetProperty("candles").GetArrayLength();
            }
            catch (Exception inner) when (IsDocumentError(inner) || inner is KeyNotFoundException) { }
            return (count, PatternIllustration.Empty, 0, 0,
                "Indisponible · " + e.Message);
        }
    }

    private void Filter()
    {
        if (_filter.SelectedIndex < 0) return;
        string query = Search.Trim();
        _entries = _all.Where(e => _filter.SelectedIndex == 0 || e.Category == (string?)_filter.SelectedItem)
            .Where(e => query.Length == 0 || e.Definition.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.Category.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                e.Definition.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => _byCount.IsChecked == true ? e.CandleCount : 0).ToArray();
        _detail.Text = "";
        _list.SelectedIndex = -1;
        _list.ItemsSource = _entries;
        _empty.Text = _all.Length == 0 ? "Aucun pattern enregistré." :
            query.Length > 0 ? "Aucun pattern ne correspond à la recherche." : "Aucun pattern dans cette catégorie.";
        _empty.IsVisible = _entries.Length == 0;
        int selected = Array.FindIndex(_entries, e => e.IsCurrent);
        if (_entries.Length > 0) _list.SelectedIndex = Math.Max(0, selected);
        Actions();
    }

    private void Actions()
    {
        _list.IsEnabled = true;
        _message.Text = _all.Length == 0 ? "Aucun pattern enregistré." :
            _entries.Length == 0 ? _empty.Text : "Sélectionnez un pattern.";
        _actions.Children.Clear();
        Add("Nouveau", () => Switch(() => PatternDocument.New(_current().Presets)));
        if (_entries.Length > 0)
        {
            Add("Charger", Load);
            Add("Dupliquer", Duplicate);
            Add("Supprimer", Delete);
        }
        Add("Fermer", Close);
    }

    private void Load()
    {
        var document = PatternDocument.Load(Selected().Definition);
        Switch(() => document);
    }

    private void Duplicate()
    {
        var source = PatternDocument.Load(Selected().Definition);
        string name = source.Name + " (copie)";
        for (int i = 2; _all.Any(e => string.Equals(e.Definition.Name, name, StringComparison.OrdinalIgnoreCase)); i++)
            name = $"{source.Name} (copie {i})";
        var copy = source.Duplicate(name);
        copy.Save(_storage);
        if (_categories.ContainsKey(Category(source.Sequence.Id)))
            _storage.ClassifyPattern(copy.Sequence.Id, Category(source.Sequence.Id));
        Refresh();
        _list.SelectedIndex = Array.FindIndex(_entries, e => e.Definition.Id == copy.Sequence.Id);
        _message.Text = $"« {name} » enregistré. Charger pour modifier la copie.";
    }

    private void Delete()
    {
        var entry = Selected().Definition;
        bool active = IsPatternActive?.Invoke(entry.Id) == true;
        Confirm($"Supprimer définitivement « {entry.Name} » ?" +
            (active ? " Ses dessins seront aussi retirés du graphique principal et de tous les graphiques associés." : ""), () =>
        {
            if (_storage.Delete(entry.Id))
            {
                if (active) RemoveActive?.Invoke(entry.Id);
                if (entry.Id == _current().Sequence.Id) CurrentDeleted = true;
            }
            Refresh();
        });
    }

    private PatternLibraryEntry Selected() => _list.SelectedItem as PatternLibraryEntry
        ?? throw new InvalidOperationException("Sélectionnez un pattern.");

    private void Switch(Func<PatternDocument> next)
    {
        if (_isDirty() || CurrentDeleted)
            Confirm("Remplacer le pattern en cours et abandonner les modifications non enregistrées ?", () => CloseWith(next()));
        else CloseWith(next());
    }

    private void Confirm(string question, Action action)
    {
        _list.IsEnabled = false;
        _message.Text = question;
        _actions.Children.Clear();
        Add("Annuler", Actions);
        Add("Confirmer", action);
    }

    private Border CreateTile(PatternLibraryEntry entry)
    {
        Control drawing = entry.Problem == null
            ? new PatternIllustrationControl(PatternAnnotationStyle.Thumbnail) { Illustration = entry.Thumbnail, Height = ThumbnailHeight }
            : new TextBlock
            {
                Text = "Définition illisible",
                Classes = { "popup-error" },
                Height = ThumbnailHeight,
                TextAlignment = TextAlignment.Center,
                Padding = new Thickness(0, ThumbnailHeight / 2 - 8, 0, 0)
            };
        var tile = GalleryTile.Create(drawing, entry.Definition.Name, TileWidth, entry.Caption.Replace("   ·   ", " · "));
        // The pattern open in the builder is marked under its caption.
        if (entry.IsCurrent && tile.Child is StackPanel content)
            content.Children.Add(new TextBlock
            {
                Text = "En cours d'édition",
                FontSize = 10,
                Foreground = new SolidColorBrush(ChartPalette.AnnotationAccent),
                HorizontalAlignment = HorizontalAlignment.Center
            });
        tile.Margin = new Thickness(0);
        tile.Tag = entry.Problem;
        if (entry.Problem != null) tile.Opacity = 0.5;
        // The enlarged preview is built on first hover only.
        tile.PointerEntered += (_, _) =>
        {
            if (ToolTip.GetTip(tile) == null) ToolTip.SetTip(tile, Details(entry));
        };
        tile.ContextMenu = Menu(entry);
        return tile;
    }

    // The menu acts on its tile: it selects it first, then runs the same command as the buttons.
    private ContextMenu Menu(PatternLibraryEntry entry)
    {
        MenuItem Command(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) =>
            {
                if (!_list.IsEnabled) return;
                _list.SelectedItem = _entries.FirstOrDefault(e => e.Definition.Id == entry.Definition.Id);
                Run(action);
            };
            return item;
        }
        var categories = new MenuItem { Header = "Classer dans" };
        categories.ItemsSource = new[] { "Sans catégorie" }.Concat(_categories.Keys.Order(StringComparer.OrdinalIgnoreCase))
            .Select(name =>
            {
                var item = Command(name == entry.Category ? "✓ " + name : name,
                    () => Classify(name == "Sans catégorie" ? null : name));
                return item;
            }).ToArray();
        return new ContextMenu
        {
            ItemsSource = new[] { Command("Charger", Load), Command("Dupliquer", Duplicate), categories, Command("Supprimer", Delete) }
        };
    }

    // Name, candles and their direction, rules, drawings and an enlarged preview, shown on hover only.
    private static Control Details(PatternLibraryEntry entry)
    {
        var panel = new StackPanel
        {
            Spacing = 4,
            MaxWidth = 380,
            Children =
            {
                new TextBlock { Text = entry.Definition.Name, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = $"{entry.Count}   ·   {entry.Category}", Classes = { "popup-hint" } }
            }
        };
        if (entry.Problem != null)
            panel.Children.Add(new TextBlock { Text = entry.Problem, Classes = { "popup-error" }, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(entry.Definition.Description))
            panel.Children.Add(new TextBlock { Text = entry.Definition.Description, TextWrapping = TextWrapping.Wrap });
        if (entry.Thumbnail.Candles.Count > 0)
        {
            panel.Children.Add(new PatternIllustrationControl(PatternAnnotationStyle.Chart) { Illustration = entry.Thumbnail, Width = 360, Height = 160 });
            panel.Children.Add(Legend(entry.Thumbnail.Candles));
            panel.Children.Add(new TextBlock
            {
                Text = $"{Plural(entry.Conditions, "condition")}   ·   {Plural(entry.Drawings, "dessin")}",
                Classes = { "popup-hint" }
            });
        }
        panel.Children.Add(new TextBlock
        {
            Text = "Modifié le " + entry.Definition.UpdatedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            Classes = { "popup-hint" }
        });
        return panel;
    }

    private static string Plural(int count, string word) => count switch
    {
        0 => $"Aucun{(word == "condition" ? "e" : "")} {word}",
        1 => $"1 {word}",
        _ => $"{count} {word}s"
    };

    /// <summary>Direction of every drawn candle, in the colours of the thumbnail.</summary>
    internal static Control Legend(IEnumerable<CandlePreviewConfiguration> candles)
    {
        var row = new WrapPanel();
        foreach (var candle in candles.OrderByDescending(c => c.BarsAgo))
        {
            var (word, color) = candle.Direction switch
            {
                CandleDirectionConstraint.Bullish => ("haussière", PatternAnnotationRenderer.DirectionColor(candle.Direction)),
                CandleDirectionConstraint.Bearish => ("baissière", PatternAnnotationRenderer.DirectionColor(candle.Direction)),
                _ => ("indifférente", PatternAnnotationRenderer.DirectionColor(candle.Direction))
            };
            row.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Margin = new Thickness(0, 0, 10, 2),
                Children =
                {
                    new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = $"{(candle.BarsAgo == 0 ? "N" : $"N-{candle.BarsAgo}")} {word}", FontSize = 11 }
                }
            });
        }
        return row;
    }
}
