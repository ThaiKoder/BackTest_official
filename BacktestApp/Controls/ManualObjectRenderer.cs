using Avalonia;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace BacktestApp.Controls;

/// <summary>
/// Rendu des objets manuels : représente l'état fourni par le contrôleur sans
/// jamais le modifier. Les pinceaux, stylos et textes sont mis en cache par
/// valeur de style (records immuables) pour éviter les allocations par image.
/// </summary>
internal sealed class ManualObjectRenderer
{
    private const double TextSize = 11;
    private const double TextGap = 4;
    private const int TextCacheLimit = 64;

    private static readonly Pen SnapPen = new(new SolidColorBrush(Color.FromRgb(0xFF, 0xD1, 0x4D)), 2);

    private readonly Dictionary<ManualStroke, Pen> _pens = new();
    private readonly Dictionary<ManualFill, IBrush> _fills = new();
    private readonly Dictionary<(Color Halo, double Thickness), Pen> _halos = new();
    private readonly Dictionary<(string Text, Color Color), FormattedText> _texts = new();

    public void Draw(
        DrawingContext ctx,
        ManualDrawingController manual,
        Func<ChartPoint, Point> toPixel,
        CandleSnapHit? snap,
        bool snapVisible)
    {
        IReadOnlyList<ManualObject> objects = manual.Objects;
        for (int i = 0; i < objects.Count; i++)
            DrawObject(ctx, objects[i], toPixel, ReferenceEquals(objects[i], manual.Selected));

        if (manual.Selected is { } selected)
        {
            for (int i = 0; i < selected.ControlPointCount; i++)
                DrawControlPoint(ctx, toPixel(selected.ControlPoint(i)),
                    (selected as IManualStroked)?.Stroke.Color ?? ManualStroke.Default.Color);
        }

        if (manual.PreviewObject is { } preview && manual.PendingFirst is ChartPoint first)
        {
            DrawObject(ctx, preview, toPixel, false);
            DrawControlPoint(ctx, toPixel(first), ManualStroke.Default.Color);
        }

        if (snapVisible && snap is CandleSnapHit hit) DrawSnapIndicator(ctx, hit);
    }

    private void DrawObject(DrawingContext ctx, ManualObject obj, Func<ChartPoint, Point> toPixel, bool selected)
    {
        Pen? pen = obj is IManualStroked stroked ? PenFor(stroked.Stroke) : null;
        switch (obj)
        {
            case ManualLine line:
            {
                Point a = toPixel(line.First), b = toPixel(line.Second);
                if (selected) ctx.DrawLine(Halo(line.Stroke), a, b);
                ctx.DrawLine(pen!, a, b);
                break;
            }
            case ManualRectangle rectangle:
            {
                var rect = new Rect(
                    toPixel(rectangle.ControlPoint(ManualRectangle.TopLeft)),
                    toPixel(rectangle.ControlPoint(ManualRectangle.BottomRight)));
                IBrush? fill = rectangle.Fill.Opacity > 0 ? FillFor(rectangle.Fill) : null;
                if (selected) ctx.DrawRectangle(null, Halo(rectangle.Stroke), rect);
                ctx.DrawRectangle(fill, pen, rect);
                if (rectangle.Text.HasContent)
                {
                    // Position dérivée de la géométrie : centre horizontal, sous la bordure basse.
                    FormattedText text = TextFor(rectangle.Text);
                    ctx.DrawText(text, TextOrigin(rect, rectangle.Stroke.Thickness, text.Width));
                }
                break;
            }
        }
    }

    /// <summary>Texte centré horizontalement, sous la bordure basse : dérivé de la géométrie du rectangle.</summary>
    internal static Point TextOrigin(Rect rectangle, double strokeThickness, double textWidth) =>
        new(rectangle.Center.X - textWidth / 2, rectangle.Bottom + strokeThickness / 2 + TextGap);

    private Pen PenFor(ManualStroke stroke)
    {
        if (_pens.TryGetValue(stroke, out Pen? pen)) return pen;
        pen = new Pen(new SolidColorBrush(stroke.Color), stroke.Thickness, stroke.Pattern.ToDashStyle(),
            stroke.Pattern == StrokePattern.Dotted ? PenLineCap.Round : PenLineCap.Flat);
        _pens[stroke] = pen;
        return pen;
    }

    private IBrush FillFor(ManualFill fill)
    {
        if (_fills.TryGetValue(fill, out IBrush? brush)) return brush;
        brush = new SolidColorBrush(fill.Color, fill.Opacity);
        _fills[fill] = brush;
        return brush;
    }

    private Pen Halo(ManualStroke stroke)
    {
        var key = (stroke.Color, stroke.Thickness + 6);
        if (_halos.TryGetValue(key, out Pen? pen)) return pen;
        Color c = stroke.Color;
        pen = new Pen(new SolidColorBrush(Color.FromArgb(70, c.R, c.G, c.B)), key.Item2);
        _halos[key] = pen;
        return pen;
    }

    private FormattedText TextFor(ManualText text)
    {
        var key = (text.Content, text.Color);
        if (_texts.TryGetValue(key, out FormattedText? cached)) return cached;
        if (_texts.Count >= TextCacheLimit) _texts.Clear();
        var formatted = new FormattedText(
            text.Content,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            TextSize,
            new SolidColorBrush(text.Color));
        _texts[key] = formatted;
        return formatted;
    }

    private static void DrawControlPoint(DrawingContext ctx, Point center, Color color) =>
        ctx.DrawEllipse(
            new SolidColorBrush(Colors.White),
            new Pen(new SolidColorBrush(color), 2),
            center,
            ChartInteractionMetrics.ControlPointDrawRadiusPx,
            ChartInteractionMetrics.ControlPointDrawRadiusPx);

    private static void DrawSnapIndicator(DrawingContext ctx, CandleSnapHit snap)
    {
        if (snap.IsBodyBorder)
            ctx.DrawLine(SnapPen, new Point(snap.BodyLeft, snap.Anchor.Y), new Point(snap.BodyRight, snap.Anchor.Y));
        else
            ctx.DrawEllipse(null, SnapPen, snap.Anchor, 6, 6);
    }
}
