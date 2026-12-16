using Avalonia;
using Avalonia.Media;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>Sizes of the annotation drawing; only the scale differs between the editor chart and thumbnails.</summary>
internal sealed record PatternAnnotationStyle(
    double PointRadius,
    double LineThickness,
    double Dash,
    double MeasureGap,
    double CapWidth,
    double FontSize,
    double MaxSpacing,
    double BodyRatio)
{
    internal static readonly PatternAnnotationStyle Chart = new(4.5, 1.6, 4, 7, 4, 11, 74, 0.34);
    internal static readonly PatternAnnotationStyle Thumbnail = new(3.2, 1.3, 3, 5, 2.5, 9, 34, 0.36);
}

/// <summary>
/// Placement of illustrative candles: oldest on the left, N on the right, a free strip to the right of
/// each candle for its measures and one price scale for the whole drawing.
/// </summary>
internal sealed class PatternChartLayout
{
    internal PatternChartLayout(Rect plot, int oldest, decimal minimum, decimal maximum, PatternAnnotationStyle style)
    {
        Plot = plot;
        Oldest = Math.Max(0, oldest);
        Style = style;
        Spacing = Math.Min(style.MaxSpacing, plot.Width / (Oldest + 1));
        BodyWidth = Math.Max(3, Spacing * style.BodyRatio);
        decimal padding = Math.Max(1m, (maximum - minimum) * 0.08m);
        Minimum = minimum - padding;
        Maximum = maximum + padding;
    }

    internal Rect Plot { get; }
    internal int Oldest { get; }
    internal double Spacing { get; }
    internal double BodyWidth { get; }
    internal decimal Minimum { get; }
    internal decimal Maximum { get; }
    internal PatternAnnotationStyle Style { get; }

    private double Left => Plot.Center.X - Spacing * (Oldest + 1) / 2;

    internal Rect Slot(int barsAgo) => new(Left + Spacing * (Oldest - barsAgo), Plot.Top, Spacing, Plot.Height);

    // Candles sit left of their slot centre so that measures fit on their right.
    internal double X(int barsAgo) => Slot(barsAgo).X + Spacing * 0.42;

    internal double Y(decimal price) =>
        Plot.Top + (double)((Maximum - price) / Math.Max(0.0001m, Maximum - Minimum)) * Plot.Height;

    internal double MeasureX(int barsAgo, int column) =>
        X(barsAgo) + BodyWidth / 2 + Style.MeasureGap * (column + 0.8);

    internal static PatternChartLayout For(Rect plot, IReadOnlyList<CandlePreviewConfiguration> candles,
        IEnumerable<PatternAnnotation> annotations, PatternAnnotationStyle style)
    {
        var prices = candles.SelectMany(c => new[] { c.High, c.Low })
            .Concat(annotations.SelectMany(a => new[] { a.Top, a.Bottom })).DefaultIfEmpty(0m).ToArray();
        return new PatternChartLayout(plot, candles.Count == 0 ? 0 : candles.Max(c => c.BarsAgo),
            prices.Min(), prices.Max(), style);
    }
}

/// <summary>
/// Common drawing of preview candles and of their mathematical annotations: blue points for price
/// levels, blue dashed horizontal lines and blue vertical measures with end caps. Used by the Pattern
/// Builder candles, the expression chart and the preset thumbnails so that a characteristic always
/// looks the same.
/// </summary>
internal static class PatternAnnotationRenderer
{
    internal const double MinimumBodyHeight = 2;

    /// <summary>Same candle as the main chart: 1 px wick and a solid body of at least 2 px.</summary>
    internal static void DrawCandle(DrawingContext context, Color color, double centerX, double highY, double lowY, Rect body)
    {
        var brush = new SolidColorBrush(color);
        context.DrawLine(new Pen(brush, 1), new Point(centerX, highY), new Point(centerX, lowY));
        double bodyHeight = Math.Max(MinimumBodyHeight, body.Height);
        context.FillRectangle(brush, new Rect(body.X, body.Center.Y - bodyHeight / 2, body.Width, bodyHeight));
    }

    internal static Color DirectionColor(CandleDirectionConstraint direction) => direction switch
    {
        CandleDirectionConstraint.Bullish => ChartPalette.Positive,
        CandleDirectionConstraint.Bearish => ChartPalette.Negative,
        _ => ChartPalette.CandleBoth
    };

    internal static Rect Body(PatternChartLayout layout, CandlePreviewConfiguration candle)
    {
        double top = layout.Y(Math.Max(candle.Open, candle.Close));
        double bottom = layout.Y(Math.Min(candle.Open, candle.Close));
        double x = layout.X(candle.BarsAgo);
        return new Rect(x - layout.BodyWidth / 2, top, layout.BodyWidth, bottom - top);
    }

    internal static void DrawCandle(DrawingContext context, PatternChartLayout layout, CandlePreviewConfiguration candle)
    {
        double x = layout.X(candle.BarsAgo);
        DrawCandle(context, DirectionColor(candle.Direction), x, layout.Y(candle.High), layout.Y(candle.Low),
            Body(layout, candle));
    }

    /// <summary>Measure columns per candle, packing non-overlapping measures (wicks, body) together.</summary>
    internal static Dictionary<PatternAnnotation, int> Columns(IEnumerable<PatternAnnotation> annotations)
    {
        var columns = new Dictionary<PatternAnnotation, int>(ReferenceEqualityComparer.Instance);
        foreach (var bar in annotations.Where(a => a.Kind == PatternAnnotationKind.Measure).GroupBy(a => a.BarsAgo))
        {
            var used = new List<List<PatternAnnotation>>();
            foreach (var measure in bar.OrderBy(a => a.Top - a.Bottom).ThenByDescending(a => a.Top))
            {
                int column = used.FindIndex(c => c.All(o => o.Top <= measure.Bottom || o.Bottom >= measure.Top));
                if (column < 0)
                {
                    used.Add([]);
                    column = used.Count - 1;
                }
                used[column].Add(measure);
                columns[measure] = column;
            }
        }
        return columns;
    }

    private static Pen Dashed(PatternChartLayout layout, Color color, double opacity) =>
        new(new SolidColorBrush(color, opacity), layout.Style.LineThickness,
            new DashStyle([layout.Style.Dash / layout.Style.LineThickness, layout.Style.Dash / layout.Style.LineThickness], 0));

    internal static void DrawPoint(DrawingContext context, PatternChartLayout layout, Point point, bool filled = true,
        double opacity = 1) => DrawPoint(context, point, layout.Style.PointRadius, filled, opacity);

    /// <summary>Width of the dark ring that separates a point from the candle under it (blue Both candles included).</summary>
    internal const double PointRing = 1.6;

    /// <summary>
    /// Blue point of a characteristic. A dark ring always surrounds it so that it stays legible on a
    /// candle of any colour, including a blue Both candle; a hollow point is a secondary hint.
    /// </summary>
    internal static void DrawPoint(DrawingContext context, Point point, double radius, bool filled = true, double opacity = 1)
    {
        var ring = new SolidColorBrush(ChartPalette.Background, opacity);
        var accent = new SolidColorBrush(ChartPalette.AnnotationAccent, opacity);
        if (filled)
        {
            context.DrawEllipse(accent, new Pen(ring, PointRing), point, radius, radius);
            return;
        }
        context.DrawEllipse(ring, new Pen(ring, PointRing), point, radius + PointRing / 2, radius + PointRing / 2);
        context.DrawEllipse(null, new Pen(accent, 1.2), point, radius, radius);
    }

    /// <summary>Draws one annotation; <paramref name="opacity"/> lowers secondary hints.</summary>
    internal static void Draw(DrawingContext context, PatternChartLayout layout, PatternAnnotation annotation,
        CandlePreviewConfiguration? candle, int column = 0, double opacity = 1, bool label = false)
    {
        var accent = ChartPalette.AnnotationAccent;
        var solid = new Pen(new SolidColorBrush(accent, opacity), layout.Style.LineThickness);
        var dashed = Dashed(layout, accent, opacity * 0.9);
        double x = layout.X(annotation.BarsAgo);
        double half = layout.Spacing * 0.46;
        Rect? body = candle is null ? null : Body(layout, candle);

        if (annotation.Kind == PatternAnnotationKind.Level)
        {
            double y = layout.Y(annotation.Price);
            double left = annotation.Wide ? layout.Plot.Left : x - half;
            double right = annotation.Wide ? layout.Plot.Right : x + half;
            context.DrawLine(dashed, new Point(left, y), new Point(right, y));
            if (body is { } edges && (Math.Abs(y - edges.Top) < 0.01 || Math.Abs(y - edges.Bottom) < 0.01) &&
                edges.Height >= MinimumBodyHeight)
            {
                // Body levels highlight the matching border of the body.
                context.DrawLine(new Pen(new SolidColorBrush(accent, opacity), layout.Style.LineThickness * 2),
                    new Point(edges.Left, y), new Point(edges.Right, y));
            }
            foreach (var source in annotation.Sources ?? [])
                DrawPoint(context, layout, new Point(layout.X(source.BarsAgo), layout.Y(source.Price)), false, opacity);
            DrawPoint(context, layout, new Point(x, y), true, opacity);
            if (label) DrawLabel(context, layout, annotation.Label, new Point(x + half, y), opacity, above: true);
            return;
        }

        double top = layout.Y(annotation.Top), bottom = layout.Y(annotation.Bottom);
        double mx = layout.MeasureX(annotation.BarsAgo, column);
        var sources = annotation.Sources ?? [];
        double reach = sources.Count == 0 ? x - layout.BodyWidth / 2 - 2 : sources.Min(s => layout.X(s.BarsAgo)) - 3;
        context.DrawLine(dashed, new Point(reach, top), new Point(mx + layout.Style.CapWidth, top));
        context.DrawLine(dashed, new Point(reach, bottom), new Point(mx + layout.Style.CapWidth, bottom));
        if (body is { } outline && Math.Abs(top - outline.Top) < 0.01 && Math.Abs(bottom - outline.Bottom) < 0.01)
            context.DrawRectangle(null, new Pen(new SolidColorBrush(accent, opacity), layout.Style.LineThickness), outline.Inflate(1));
        context.DrawLine(solid, new Point(mx, top), new Point(mx, bottom));
        double cap = layout.Style.CapWidth;
        context.DrawLine(solid, new Point(mx - cap, top), new Point(mx + cap, top));
        context.DrawLine(solid, new Point(mx - cap, bottom), new Point(mx + cap, bottom));
        foreach (var source in sources)
            DrawPoint(context, layout, new Point(layout.X(source.BarsAgo), layout.Y(source.Price)), true, opacity);
        if (label) DrawLabel(context, layout, annotation.Label, new Point(mx + cap + 2, (top + bottom) / 2), opacity, above: false);
    }

    internal static FormattedText Text(string text, double size, Color color, double opacity = 1) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), size,
            new SolidColorBrush(color, opacity));

    internal static void DrawLabel(DrawingContext context, PatternChartLayout layout, string text, Point anchor,
        double opacity, bool above)
    {
        var formatted = Text(text, layout.Style.FontSize, ChartPalette.OnAccent, opacity);
        double x = Math.Min(anchor.X, layout.Plot.Right - formatted.Width - 4);
        double y = above ? anchor.Y - formatted.Height - 3 : anchor.Y - formatted.Height / 2;
        var box = new Rect(x, y, formatted.Width + 6, formatted.Height).Inflate(new Thickness(0, 1));
        context.DrawRectangle(new SolidColorBrush(ChartPalette.Accent, 0.92 * opacity), null, box, 3, 3);
        context.DrawText(formatted, new Point(x + 3, y));
    }
}
