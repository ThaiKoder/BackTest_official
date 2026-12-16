using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using BacktestApp.Controls;

namespace BacktestApp.Views;

/// <summary>
/// Tile shared by the preset and pattern galleries: a drawing above a centred name and an optional
/// caption. Its rest, hover and selected states come from styles only (a local value would override them).
/// </summary>
internal static class GalleryTile
{
    internal const string Class = "preset-tile";

    /// <summary>Adds the tile states; a tile is selected by its own class or by its selected list item.</summary>
    internal static void AddStyles(Styles styles)
    {
        var selected = new SolidColorBrush(ChartPalette.Accent, 0.24);
        var accent = new SolidColorBrush(ChartPalette.AnnotationAccent);
        styles.Add(Style(x => x.OfType<Border>().Class(Class), new SolidColorBrush(ChartPalette.Surface), Brushes.Transparent));
        styles.Add(Style(x => x.OfType<Border>().Class(Class).Class(":pointerover"), new SolidColorBrush(ChartPalette.Accent, 0.16), null));
        styles.Add(Style(x => x.OfType<Border>().Class(Class).Class("selected"), selected, accent));
        styles.Add(Style(x => x.OfType<ListBoxItem>().Class(":selected").Descendant().OfType<Border>().Class(Class), selected, accent));
        styles.Add(Style(x => x.OfType<ListBoxItem>().Class(":focus-visible").Descendant().OfType<Border>().Class(Class), null, accent));
        // The list item itself stays transparent: the tile shows the states.
        foreach (var state in new[] { "", ":pointerover", ":pressed", ":selected", ":selected:pointerover", ":selected:pressed", ":selected:focus" })
        {
            var item = new Style(x =>
            {
                var selector = x.OfType<ListBoxItem>();
                foreach (var part in state.Split(':', System.StringSplitOptions.RemoveEmptyEntries))
                    selector = selector.Class(":" + part);
                return selector.Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>();
            });
            item.Setters.Add(new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, Brushes.Transparent));
            styles.Add(item);
        }
    }

    private static Style Style(System.Func<Selector?, Selector> selector, IBrush? background, IBrush? border)
    {
        var style = new Style(selector);
        if (background != null) style.Setters.Add(new Setter(Border.BackgroundProperty, background));
        if (border != null) style.Setters.Add(new Setter(Border.BorderBrushProperty, border));
        return style;
    }

    internal static Border Create(Control drawing, string name, double width, string? caption = null)
    {
        var content = new StackPanel { Children = { drawing, Text(name, 11, new Thickness(0, 4, 0, 0)) } };
        if (!string.IsNullOrEmpty(caption))
        {
            var detail = Text(caption, 10, new Thickness(0, 1, 0, 0));
            detail.Classes.Add("popup-hint");
            content.Children.Add(detail);
        }
        return new Border
        {
            Classes = { Class },
            Width = width,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(6, 6, 6, 5),
            CornerRadius = Application.Current?.FindResource("Radius.Control") is CornerRadius radius ? radius : new CornerRadius(5),
            BorderThickness = new Thickness(2),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = content
        };
    }

    private static TextBlock Text(string text, double size, Thickness margin) => new()
    {
        Text = text,
        FontSize = size,
        HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = margin
    };
}
