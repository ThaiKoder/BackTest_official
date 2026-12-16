using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.IndicatorPresets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Catalogue grid of the Indicator Preset editor, with the tiles of the Math Preset gallery
/// (<see cref="GalleryTile"/>, same width): engine primitives, indicator presets (built-in and custom) and the
/// Math Presets usable in formulas. A search field and a category filter narrow the grid; hovering a tile
/// shows its signature, parameters, return type and example; a click inserts it; the context menu of a preset
/// offers the library commands. Preset thumbnails are drawn from the preset itself, computed by the engine on
/// a fixed synthetic market, and cached until the preset changes.
/// </summary>
internal sealed class IndicatorCatalogGallery : UserControl
{
    internal const string AllCategories = "Toutes les catégories";
    private const double ThumbnailHeight = 86;

    private readonly TextBox _search;
    private readonly ComboBox _category;
    private readonly WrapPanel _panel;
    private readonly TextBlock _empty;
    private readonly List<(IndicatorCatalogEntry Entry, Border Tile)> _tiles = [];
    private readonly Dictionary<string, double[]> _thumbnails = new();
    private IndicatorPresetLibrary _library;
    private Guid? _current;
    private bool _rebuilding;

    internal IndicatorCatalogGallery(IndicatorPresetLibrary library)
    {
        _library = library;
        _search = new TextBox { Watermark = "Rechercher une fonction, une donnée ou un preset", Name = "IndicatorCatalogSearch" };
        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) ApplyFilter();
        };
        _category = new ComboBox { Name = "IndicatorCatalogCategory", MinWidth = 180, Margin = new Thickness(8, 0, 0, 0) };
        _category.SelectionChanged += (_, _) =>
        {
            if (!_rebuilding) ApplyFilter();
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        Grid.SetColumn(_category, 1);
        header.Children.Add(_search);
        header.Children.Add(_category);
        _panel = new WrapPanel { Orientation = Orientation.Horizontal };
        _empty = new TextBlock { Text = "Aucun élément ne correspond à la recherche.", Classes = { "popup-hint" }, IsVisible = false };
        var scroll = new ScrollViewer
        {
            Content = new StackPanel { Children = { _empty, _panel } },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        Content = new DockPanel { Children = { header, scroll } };
        GalleryTile.AddStyles(Styles);
        Rebuild();
    }

    /// <summary>A click on an available tile.</summary>
    internal event Action<IndicatorCatalogEntry>? ItemInvoked;

    /// <summary>A library command from a preset tile: Modifier, Dupliquer, Restaurer or Supprimer.</summary>
    internal event Action<string, IndicatorCatalogEntry>? CommandRequested;

    internal IEnumerable<IndicatorCatalogEntry> VisibleItems => _tiles.Where(t => t.Tile.IsVisible).Select(t => t.Entry);

    internal IEnumerable<IndicatorCatalogEntry> Items => _tiles.Select(t => t.Entry);

    internal string Search
    {
        get => _search.Text ?? "";
        set => _search.Text = value;
    }

    internal string Category
    {
        get => _category.SelectedItem as string ?? AllCategories;
        set => _category.SelectedItem = value;
    }

    internal IReadOnlyList<string> Categories => _category.ItemsSource as IReadOnlyList<string> ?? [];

    internal Border Tile(string name) => _tiles.First(t => string.Equals(t.Entry.Name, name, StringComparison.OrdinalIgnoreCase)).Tile;

    internal static string? Unavailable(Control tile) => tile.Tag as string;

    /// <summary>Same as a click on the tile of <paramref name="entry"/>: ignored when the tile is unavailable.</summary>
    internal bool Invoke(IndicatorCatalogEntry entry)
    {
        var tile = _tiles.FirstOrDefault(t => t.Entry == entry).Tile;
        if (tile != null && Unavailable(tile) != null) return false;
        ItemInvoked?.Invoke(entry);
        return true;
    }

    /// <summary>Entries of the catalogue: primitives, then the presets of the library, then the Math Presets.</summary>
    internal static IReadOnlyList<IndicatorCatalogEntry> Entries(IndicatorPresetLibrary library) =>
        IndicatorCatalog.Primitives
            .Concat(library.Items.Select(IndicatorCatalog.ForPreset))
            .Concat(MathPresetBridge.Definitions
                .Where(p => library.Find(p.Name) == null)
                .Select(p => IndicatorCatalog.ForPreset(p) with { Kind = IndicatorCatalogKind.MathPreset, Category = IndicatorCatalog.MathPresets }))
            .ToArray();

    /// <summary>The preset being edited: highlighted; it and the presets using it cannot be inserted (cycle).</summary>
    internal void SetCurrent(Guid? id)
    {
        _current = id;
        foreach (var (entry, tile) in _tiles) UpdateState(entry, tile);
    }

    /// <summary>Reloads the library; thumbnails are recomputed only for presets whose definition changed.</summary>
    internal void Refresh(IndicatorPresetLibrary library)
    {
        _library = library;
        Rebuild();
    }

    private void Rebuild()
    {
        _rebuilding = true;
        try
        {
            var entries = Entries(_library);
            string selected = Category;
            var categories = new[] { AllCategories }.Concat(entries.Select(e => e.Category).Distinct()).ToArray();
            _category.ItemsSource = categories;
            _category.SelectedItem = categories.Contains(selected) ? selected : AllCategories;
            _tiles.Clear();
            _panel.Children.Clear();
            foreach (var entry in entries)
            {
                var tile = CreateTile(entry);
                _tiles.Add((entry, tile));
                _panel.Children.Add(tile);
                UpdateState(entry, tile);
            }
        }
        finally
        {
            _rebuilding = false;
        }
        ApplyFilter();
    }

    private IndicatorPresetDefinition? PresetOf(IndicatorCatalogEntry entry) => entry.PresetId is Guid id
        ? _library.Get(id) ?? MathPresetBridge.Definitions.FirstOrDefault(p => p.Id == id)
        : null;

    private Border CreateTile(IndicatorCatalogEntry entry)
    {
        Control drawing = PresetOf(entry) is { } preset && Thumbnail(preset) is { } values
            ? new Sparkline(values, IndicatorSeriesRenderer.ParseColor(preset.PrimaryOutput?.Color, ChartPalette.Accent)) { Height = ThumbnailHeight }
            : new Border
            {
                Height = ThumbnailHeight,
                Background = new SolidColorBrush(ChartPalette.Background),
                CornerRadius = new CornerRadius(3),
                Child = new TextBlock
                {
                    Text = entry.Signature,
                    FontFamily = ExpressionTextEditor.Monospace,
                    FontSize = 10,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4),
                    Foreground = new SolidColorBrush(ExpressionTextEditor.TokenColor(entry.Kind switch
                    {
                        IndicatorCatalogKind.Function => PatternExpressionTokenKind.Function,
                        IndicatorCatalogKind.Data => PatternExpressionTokenKind.Price,
                        IndicatorCatalogKind.Constant => PatternExpressionTokenKind.Keyword,
                        _ => PatternExpressionTokenKind.Preset
                    }))
                }
            };
        var tile = GalleryTile.Create(drawing, entry.Name, PatternPresetGallery.TileWidth, entry.Category);
        tile.Name = "IndicatorTile_" + entry.Id;
        tile.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left || Unavailable(tile) != null) return;
            e.Handled = true;
            Invoke(entry);
        };
        tile.PointerEntered += (_, _) =>
        {
            if (ToolTip.GetTip(tile) == null) ToolTip.SetTip(tile, Details(entry, Unavailable(tile)));
        };
        tile.ContextMenu = Menu(entry);
        return tile;
    }

    // Values of the primary output of a preset on the synthetic market, cached per definition.
    private double[]? Thumbnail(IndicatorPresetDefinition preset)
    {
        string key = preset.Id + "|" + preset.Script + "|" + string.Join(";", preset.Outputs.Select(o => o.Expression)) + "|" +
                     string.Join(";", preset.Parameters.Select(p => p.Default));
        if (_thumbnails.TryGetValue(key, out var cached)) return cached.Length == 0 ? null : cached;
        double[] values = [];
        try
        {
            var program = _library.Compile(preset);
            if (!program.ReadsTrades && program.Outputs.FirstOrDefault(o => o.Definition.IsSeries) is { } output)
            {
                var result = IndicatorRuntime.Run(program, IndicatorSessionCalendar.CmeEquityFutures, SyntheticCandles.Value, null,
                    60_000_000_000L);
                values = result[output.Definition.Name].Values.ToArray();
                if (!values.Any(double.IsFinite)) values = [];
            }
        }
        catch (Exception exception) when (exception is IndicatorCompileException or InvalidOperationException)
        {
            values = [];
        }
        _thumbnails[key] = values;
        return values.Length == 0 ? null : values;
    }

    private static readonly Lazy<IReadOnlyList<IndicatorCandle>> SyntheticCandles = new(() =>
    {
        // Deterministic market: trend, oscillation and a reversal, enough to show any indicator's shape.
        var candles = new List<IndicatorCandle>();
        long start = new DateTimeOffset(2026, 1, 5, 15, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000;
        double close = 100;
        for (int i = 0; i < 160; i++)
        {
            double open = close;
            double drift = (i < 70 ? 0.25 : i < 110 ? -0.35 : 0.15) + 1.1 * Math.Sin(i / 5.0) + 0.6 * Math.Sin(i * 1.7);
            close = open + drift;
            double high = Math.Max(open, close) + 0.4 + 0.3 * Math.Abs(Math.Sin(i * 0.9));
            double low = Math.Min(open, close) - 0.4 - 0.3 * Math.Abs(Math.Cos(i * 1.3));
            candles.Add(new(start + i * 60_000_000_000L, open, high, low, close, 100 + 40 * Math.Abs(Math.Sin(i / 3.0))));
        }
        return candles;
    });

    private ContextMenu Menu(IndicatorCatalogEntry entry)
    {
        MenuItem Command(string label, string command)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) =>
            {
                if (command == "Insérer") ItemInvoked?.Invoke(entry);
                else CommandRequested?.Invoke(command, entry);
            };
            return item;
        }
        var entries = new List<MenuItem> { Command("Insérer dans la formule", "Insérer") };
        if (entry.Kind == IndicatorCatalogKind.Preset && entry.PresetId is Guid id)
        {
            entries.Add(Command("Modifier", "Modifier"));
            entries.Add(Command("Dupliquer", "Dupliquer"));
            if (_library.IsDefault(id)) entries.Add(Command("Restaurer", "Restaurer"));
            entries.Add(Command("Supprimer", "Supprimer"));
        }
        return new ContextMenu { ItemsSource = entries };
    }

    private Control Details(IndicatorCatalogEntry entry, string? unavailable)
    {
        var panel = new StackPanel
        {
            Spacing = 4,
            MaxWidth = 360,
            Children =
            {
                new TextBlock { Text = entry.Name, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = entry.Category + " · " + KindLabel(entry.Kind), Classes = { "popup-hint" } },
                new TextBlock { Text = entry.Signature, FontFamily = ExpressionTextEditor.Monospace, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = entry.Description, TextWrapping = TextWrapping.Wrap }
            }
        };
        foreach (var parameter in entry.Parameters)
        {
            string text = $"• {parameter.Name} : {parameter.Type}" +
                          (parameter.Default != null ? $" (défaut {parameter.Default})" : "") +
                          (parameter.Constraint != null ? $" [{parameter.Constraint}]" : "");
            panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        }
        panel.Children.Add(new TextBlock { Text = "Retour : " + entry.ReturnType, Classes = { "popup-hint" } });
        if (!string.IsNullOrWhiteSpace(entry.Example))
            panel.Children.Add(new TextBlock { Text = "Exemple : " + entry.Example, FontFamily = ExpressionTextEditor.Monospace, TextWrapping = TextWrapping.Wrap });
        if (PresetOf(entry) is { } preset && Thumbnail(preset) is { } values)
            panel.Children.Add(new Sparkline(values, IndicatorSeriesRenderer.ParseColor(preset.PrimaryOutput?.Color, ChartPalette.Accent))
                { Width = 340, Height = 120 });
        if (unavailable != null)
            panel.Children.Insert(1, new TextBlock { Text = unavailable, Classes = { "popup-error" }, TextWrapping = TextWrapping.Wrap });
        return panel;
    }

    private static string KindLabel(IndicatorCatalogKind kind) => kind switch
    {
        IndicatorCatalogKind.Function => "fonction",
        IndicatorCatalogKind.Data => "donnée",
        IndicatorCatalogKind.Constant => "constante",
        IndicatorCatalogKind.MathPreset => "Math Preset",
        _ => "preset"
    };

    private void UpdateState(IndicatorCatalogEntry entry, Border tile)
    {
        bool selected = entry.PresetId is Guid id && id == _current;
        string? diagnostic = null;
        if (_current is Guid current && entry.PresetId is Guid reference && entry.Kind == IndicatorCatalogKind.Preset &&
            (reference == current || Uses(reference, current)))
            diagnostic = "Indisponible · ce preset utilise le preset modifié : l'insérer créerait une référence circulaire.";
        tile.Classes.Set("selected", selected);
        tile.Tag = diagnostic;
        tile.Opacity = diagnostic != null && !selected ? 0.45 : 1;
        ToolTip.SetTip(tile, null);
    }

    // True when the preset `user` depends, directly or not, on `used`.
    private bool Uses(Guid user, Guid used)
    {
        var target = _library.Get(used);
        if (target == null) return false;
        var seen = new HashSet<Guid>();
        var pending = new Stack<Guid>([user]);
        while (pending.Count > 0)
        {
            var id = pending.Pop();
            if (!seen.Add(id) || _library.Get(id) is not { } preset) continue;
            foreach (string name in _library.Dependencies(preset))
            {
                if (string.Equals(name, target.Name, StringComparison.OrdinalIgnoreCase)) return true;
                if (_library.Find(name) is { } dependency) pending.Push(dependency.Id);
            }
        }
        return false;
    }

    private void ApplyFilter()
    {
        string query = Search.Trim();
        string category = Category;
        foreach (var (entry, tile) in _tiles)
        {
            bool inCategory = category == AllCategories || entry.Category == category;
            bool matches = query.Length == 0 || entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                           entry.Description.Contains(query, StringComparison.OrdinalIgnoreCase);
            tile.IsVisible = inCategory && matches;
        }
        _empty.IsVisible = _tiles.All(t => !t.Tile.IsVisible);
    }

    /// <summary>Miniature of a series: a polyline scaled to its finite values.</summary>
    private sealed class Sparkline(double[] values, Color color) : Control
    {
        internal double[] Values { get; } = values;

        public override void Render(DrawingContext context)
        {
            var bounds = new Rect(Bounds.Size);
            context.FillRectangle(new SolidColorBrush(ChartPalette.Background), bounds);
            var finite = Values.Where(double.IsFinite).ToArray();
            if (finite.Length < 2) return;
            double min = finite.Min(), max = finite.Max();
            if (max - min < 1e-12) (min, max) = (min - 1, max + 1);
            var pen = new Pen(new SolidColorBrush(color), 1.5);
            Point? previous = null;
            for (int i = 0; i < Values.Length; i++)
            {
                if (!double.IsFinite(Values[i]))
                {
                    previous = null;
                    continue;
                }
                var point = new Point(4 + i * (bounds.Width - 8) / Math.Max(1, Values.Length - 1),
                    bounds.Height - 4 - (Values[i] - min) / (max - min) * (bounds.Height - 8));
                if (previous is { } p) context.DrawLine(pen, p, point);
                previous = point;
            }
        }
    }
}
