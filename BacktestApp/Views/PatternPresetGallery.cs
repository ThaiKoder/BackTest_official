using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using BacktestApp.Controls;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>An entry of the preset gallery: an OHLC price or a preset of the library.</summary>
internal sealed record PatternGalleryItem(string Name, PatternTerm Expression, Guid? PresetId)
{
    internal bool IsPrice => PresetId is null;
}

/// <summary>
/// Searchable grid of thumbnails generated from the preset definitions (prices first, then every
/// preset, custom ones included). A click invokes an item; its context menu offers the library commands.
/// Thumbnails are cached per preset and rebuilt only for the changed presets and their dependents.
/// </summary>
internal sealed class PatternPresetGallery : UserControl
{
    internal const double TileWidth = 140;
    private const double ThumbnailHeight = 86;

    private readonly TextBox _search;
    private readonly WrapPanel _panel;
    private readonly TextBlock _empty;
    private readonly Dictionary<string, PatternIllustration> _thumbnails = new();
    private readonly List<(PatternGalleryItem Item, Border Tile)> _tiles = [];
    private PatternPresetLibrary _library;
    private PatternExpressionSyntax _syntax;
    private Guid? _current;
    private string _currentName = "";

    internal PatternPresetGallery(PatternPresetLibrary library)
    {
        _library = library;
        _syntax = new PatternExpressionSyntax(library);
        _search = new TextBox { Watermark = "Rechercher un preset", Name = "PresetSearch", Margin = new Thickness(0, 0, 0, 8) };
        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) ApplyFilter();
        };
        // Tiles have their own width: hidden tiles must not keep a slot in the grid.
        _panel = new WrapPanel { Orientation = Orientation.Horizontal };
        _empty = new TextBlock { Text = "Aucun preset ne correspond à la recherche.", Classes = { "popup-hint" }, IsVisible = false };
        var scroll = new ScrollViewer
        {
            Content = new StackPanel { Children = { _empty, _panel } },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        DockPanel.SetDock(_search, Avalonia.Controls.Dock.Top);
        Content = new DockPanel { Children = { _search, scroll } };
        // States come from styles only: a local value would override them.
        Styles.Add(TileStyle("preset-tile", new SolidColorBrush(ChartPalette.Surface), Brushes.Transparent));
        Styles.Add(TileStyle(":pointerover", new SolidColorBrush(ChartPalette.Accent, 0.16), null));
        Styles.Add(TileStyle("selected", new SolidColorBrush(ChartPalette.Accent, 0.24), new SolidColorBrush(ChartPalette.AnnotationAccent)));
        Rebuild();
    }

    /// <summary>A click on an available tile.</summary>
    internal event Action<PatternGalleryItem>? ItemInvoked;

    /// <summary>A library command from a tile menu: Modifier, Dupliquer, Restaurer or Supprimer.</summary>
    internal event Action<string, PatternGalleryItem>? CommandRequested;

    internal IEnumerable<PatternGalleryItem> VisibleItems => _tiles.Where(t => t.Tile.IsVisible).Select(t => t.Item);

    internal string Search
    {
        get => _search.Text ?? "";
        set => _search.Text = value;
    }

    internal Border Tile(string name) => _tiles.First(t => t.Item.Name == name).Tile;

    internal int ThumbnailCount => _thumbnails.Count;

    internal PatternIllustration Thumbnail(string name) => _thumbnails[Key(_tiles.Single(t => t.Item.Name == name).Item)];

    private static string Key(PatternGalleryItem item) => item.PresetId?.ToString() ?? "price:" + item.Name;

    internal static string? Unavailable(Control tile) => tile.Tag as string;

    /// <summary>The preset being edited: highlighted, and unavailable with every preset that depends on it.</summary>
    internal void SetCurrent(Guid? id, string name)
    {
        _current = id;
        _currentName = name;
        foreach (var (item, tile) in _tiles) UpdateState(item, tile);
    }

    /// <summary>Reloads the library; thumbnails are recomputed only for <paramref name="changed"/> and their dependents.</summary>
    internal void Refresh(PatternPresetLibrary library, params Guid[] changed)
    {
        _library = library;
        _syntax = new PatternExpressionSyntax(library);
        var stale = new HashSet<Guid>(changed);
        bool grown;
        do
        {
            grown = false;
            foreach (var preset in library.Items.Where(p => !stale.Contains(p.Id) &&
                         p.Expression.Nodes().Any(t => t.Reference is Guid r && stale.Contains(r))))
                grown |= stale.Add(preset.Id);
        }
        while (grown);
        // Removed presets and stale definitions are dropped; prices never change.
        var present = library.Items.Select(p => p.Id.ToString()).ToHashSet();
        foreach (var key in _thumbnails.Keys.ToArray())
        {
            if (!key.StartsWith("price:") && (!present.Contains(key) || stale.Contains(Guid.Parse(key))))
                _thumbnails.Remove(key);
        }
        Rebuild();
    }

    private static Style TileStyle(string state, IBrush background, IBrush? border)
    {
        var style = new Style(x => state == "preset-tile"
            ? x.OfType<Border>().Class(state)
            : x.OfType<Border>().Class("preset-tile").Class(state));
        style.Setters.Add(new Setter(Border.BackgroundProperty, background));
        if (border != null) style.Setters.Add(new Setter(Border.BorderBrushProperty, border));
        return style;
    }

    private void Rebuild()
    {
        var builder = new PatternIllustrationBuilder(_library);
        var items = PatternExpressionSyntax.PriceKinds.Select(k => new PatternGalleryItem(k.ToString(), new PatternTerm(k), null))
            .Concat(_library.Items.Select(p => new PatternGalleryItem(p.Name, p.Expression, p.Id))).ToArray();
        _tiles.Clear();
        _panel.Children.Clear();
        foreach (var item in items)
        {
            if (!_thumbnails.TryGetValue(Key(item), out var thumbnail))
                _thumbnails[Key(item)] = thumbnail = builder.Illustrate(item.Expression, Formula(item));
            var tile = CreateTile(item, thumbnail);
            _tiles.Add((item, tile));
            _panel.Children.Add(tile);
            UpdateState(item, tile);
        }
        ApplyFilter();
    }

    private string Formula(PatternGalleryItem item)
    {
        try { return item.IsPrice ? item.Name : _syntax.Format(item.Expression); }
        catch (InvalidOperationException exception) { return exception.Message; }
    }

    private Border CreateTile(PatternGalleryItem item, PatternIllustration thumbnail)
    {
        var drawing = new PatternIllustrationControl(PatternAnnotationStyle.Thumbnail)
        {
            Illustration = thumbnail,
            Height = ThumbnailHeight
        };
        var name = new TextBlock
        {
            Text = item.Name,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 4, 0, 0)
        };
        var tile = new Border
        {
            Classes = { "preset-tile" },
            Width = TileWidth,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(6, 6, 6, 5),
            CornerRadius = Application.Current?.FindResource("Radius.Control") is CornerRadius radius ? radius : new CornerRadius(5),
            BorderThickness = new Thickness(2),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel { Children = { drawing, name } }
        };
        tile.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left || Unavailable(tile) != null) return;
            e.Handled = true;
            ItemInvoked?.Invoke(item);
        };
        // The enlarged preview is built on first hover only.
        tile.PointerEntered += (_, _) =>
        {
            if (ToolTip.GetTip(tile) == null) ToolTip.SetTip(tile, Details(item, Unavailable(tile)));
        };
        tile.ContextMenu = Menu(item);
        return tile;
    }

    private ContextMenu Menu(PatternGalleryItem item)
    {
        MenuItem Command(string label, string command)
        {
            var entry = new MenuItem { Header = label };
            entry.Click += (_, _) =>
            {
                if (command == "Insérer") ItemInvoked?.Invoke(item);
                else CommandRequested?.Invoke(command, item);
            };
            return entry;
        }
        var entries = new List<MenuItem> { Command("Insérer dans l'expression", "Insérer") };
        if (!item.IsPrice)
        {
            entries.Add(Command("Modifier", "Modifier"));
            entries.Add(Command("Dupliquer", "Dupliquer"));
            if (_library.IsDefault(item.PresetId!.Value)) entries.Add(Command("Restaurer", "Restaurer"));
            entries.Add(Command("Supprimer", "Supprimer"));
        }
        return new ContextMenu { ItemsSource = entries };
    }

    // Name, formula, candles read and an enlarged preview, shown on hover only.
    private Control Details(PatternGalleryItem item, string? unavailable)
    {
        var large = new PatternIllustrationBuilder(_library, 10).Illustrate(item.Expression, Formula(item));
        var candles = large.CandleCount switch
        {
            0 => "Aucune bougie",
            1 => "Bougie : N",
            var count when count <= 6 => "Bougies : " + string.Join(", ",
                Enumerable.Range(0, count).Reverse().Select(b => b == 0 ? "N" : $"N-{b}")),
            var count => $"{count} bougies (N-{count - 1} … N)"
        };
        var panel = new StackPanel
        {
            Spacing = 4,
            MaxWidth = 340,
            Children =
            {
                new TextBlock { Text = item.Name, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = item.IsPrice ? $"Prix {item.Name} de la bougie" : $"= {Formula(item)}", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = candles, Classes = { "popup-hint" } },
                new PatternIllustrationControl(PatternAnnotationStyle.Chart) { Illustration = large, Width = 320, Height = 150 }
            }
        };
        if (item.Expression.Nodes().FirstOrDefault(t => t.Kind == PatternTermKind.Parameter) is { } parameter)
            panel.Children.Insert(2, new TextBlock { Text = $"Paramètre {parameter.ParameterName} = {parameter.Value}" });
        if (unavailable != null)
            panel.Children.Insert(1, new TextBlock { Text = unavailable, Classes = { "popup-error" }, TextWrapping = TextWrapping.Wrap });
        return panel;
    }

    private void UpdateState(PatternGalleryItem item, Border tile)
    {
        bool selected = item.PresetId is Guid id && id == _current;
        string? diagnostic = null;
        if (item.PresetId is Guid reference)
        {
            try
            {
                // Inserting a preset into the edited one must not create a cycle (existing validation).
                _library.ValidateTerms(_current, _currentName.Length == 0 ? "ce preset" : _currentName,
                    new PatternTerm(PatternTermKind.Preset, Reference: reference));
            }
            catch (InvalidOperationException exception)
            {
                diagnostic = "Indisponible · " + exception.Message;
            }
        }
        tile.Classes.Set("selected", selected);
        tile.Tag = diagnostic;
        tile.Opacity = diagnostic != null && !selected ? 0.45 : 1;
        ToolTip.SetTip(tile, null);
    }

    private void ApplyFilter()
    {
        string query = Search.Trim();
        foreach (var (item, tile) in _tiles)
            tile.IsVisible = query.Length == 0 || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
        _empty.IsVisible = _tiles.All(t => !t.Tile.IsVisible);
    }
}
