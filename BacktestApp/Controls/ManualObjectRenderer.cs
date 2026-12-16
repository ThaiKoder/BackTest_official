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
    private const int TextCacheLimit = 256;   // plusieurs Fibonacci : un libellé par niveau

    private static readonly Pen SnapPen = new(new SolidColorBrush(Color.FromRgb(0xFF, 0xD1, 0x4D)), 2);

    private static readonly Color LockedPointColor = Color.FromRgb(0x9A, 0xA5, 0xB1);

    // Clés par valeur (aucune allocation à la recherche) : style et opacité.
    private readonly Dictionary<(ManualStroke Stroke, double Opacity), Pen> _pens = new();
    private readonly Dictionary<(Color Color, double Opacity), IBrush> _fills = new();
    private readonly Dictionary<(Color Halo, double Thickness), Pen> _halos = new();
    private readonly Dictionary<(string Text, Color Color), FormattedText> _texts = new();

    public void Draw(
        DrawingContext ctx,
        ManualDrawingController manual,
        Func<ChartPoint, Point> toPixel,
        CandleSnapHit? snap,
        bool snapVisible,
        Rect plot = default)
    {
        IReadOnlyList<ManualObject> objects = manual.Objects;
        for (int i = 0; i < objects.Count; i++)
            DrawObject(ctx, objects[i], toPixel, ReferenceEquals(objects[i], manual.Selected), plot);

        if (manual.Selected is { } selected)
        {
            Color pointColor = selected is IManualLockable { IsLocked: true }
                ? LockedPointColor
                : (selected as IManualStroked)?.Stroke.Color ?? ManualStroke.Default.Color;
            for (int i = 0; i < selected.ControlPointCount; i++)
                DrawControlPoint(ctx, toPixel(selected.ControlPoint(i)), pointColor);
        }

        if (manual.PreviewObject is { } preview)
        {
            DrawObject(ctx, preview, toPixel, false, plot);
            if (manual.PendingFirst is ChartPoint first)
                DrawControlPoint(ctx, toPixel(first), ManualStroke.Default.Color);
        }

        if (manual.CreationRefusal is { } refusal)
            ctx.DrawText(TextFor(new ManualText(refusal, Color.FromRgb(0xFF, 0x8A, 0x3D))), new Point(plot.Left + 12, plot.Top + 10));

        if (snapVisible && snap is CandleSnapHit hit) DrawSnapIndicator(ctx, hit);
    }

    private void DrawObject(DrawingContext ctx, ManualObject obj, Func<ChartPoint, Point> toPixel, bool selected, Rect plot)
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
                DrawCustomText(ctx, rectangle.Text, rect, rectangle.Stroke.Thickness);
                break;
            }
            case ManualRiskReward rr:
                DrawRiskReward(ctx, rr, toPixel, selected);
                break;
            case ManualFibonacci fib:
                DrawFibonacci(ctx, fib, toPixel, selected, plot);
                break;
        }
    }

    /// <summary>Distance de prolongement hors zone de tracé connue (le rendu est découpé par le graphique).</summary>
    private const double UnboundedExtensionPx = 10_000;

    /// <summary>
    /// Bandes de remplissage entre niveaux consécutifs, niveaux, libellés puis ligne de tendance.
    /// Les ordonnées sont recalculées à chaque image depuis les prix métier (zoom, défilement,
    /// échelle) ; ordre des niveaux et libellés viennent des caches de l'objet.
    /// </summary>
    private void DrawFibonacci(
        DrawingContext ctx, ManualFibonacci fib, Func<ChartPoint, Point> toPixel, bool selected, Rect plot)
    {
        FibonacciStyle style = fib.Style;
        System.Collections.Immutable.ImmutableArray<FibonacciLevel> levels = style.Levels;
        Point a = toPixel(fib.First), b = toPixel(fib.Second);
        double left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X);
        bool bounded = plot.Width > 0;
        double x0 = style.Extension.HasFlag(FibonacciExtension.Left)
            ? (bounded ? Math.Min(plot.Left, left) : left - UnboundedExtensionPx) : left;
        double x1 = style.Extension.HasFlag(FibonacciExtension.Right)
            ? (bounded ? Math.Max(plot.Right, right) : right + UnboundedExtensionPx) : right;
        long t = fib.First.TimestampNs;
        ReadOnlySpan<int> order = fib.EnabledLevelOrder;

        if (style.FillBetweenLevels && style.FillOpacity > 0)
        {
            for (int k = 1; k < order.Length; k++)
            {
                double y0 = toPixel(new ChartPoint(t, fib.PriceFixedAt(levels[order[k - 1]].Ratio))).Y;
                double y1 = toPixel(new ChartPoint(t, fib.PriceFixedAt(levels[order[k]].Ratio))).Y;
                var band = new Rect(x0, Math.Min(y0, y1), Math.Max(0, x1 - x0), Math.Abs(y1 - y0));
                ctx.FillRectangle(FillFor(levels[order[k]].Stroke.Color, style.FillOpacity), band);
            }
        }

        for (int k = 0; k < order.Length; k++)
        {
            FibonacciLevel level = levels[order[k]];
            double y = toPixel(new ChartPoint(t, fib.PriceFixedAt(level.Ratio))).Y;
            var p0 = new Point(x0, y);
            var p1 = new Point(x1, y);
            if (selected) ctx.DrawLine(Halo(level.Stroke), p0, p1);
            if (level.Opacity > 0) ctx.DrawLine(PenFor(level.Stroke, level.Opacity), p0, p1);

            string label = fib.LevelLabel(order[k]);
            if (label.Length == 0) continue;
            FormattedText text = TextFor(label, level.Stroke.Color);
            ctx.DrawText(text, FibonacciLabelOrigin(style, x0, x1, y, text.Width, text.Height));
        }

        if (style.ShowTrendLine)
            ctx.DrawLine(PenFor(style.TrendLineStroke), a, b);
    }

    /// <summary>Position d'un libellé de niveau, dérivée du segment affiché et des réglages globaux.</summary>
    internal static Point FibonacciLabelOrigin(
        FibonacciStyle style, double x0, double x1, double y, double width, double height)
    {
        double x = style.LabelHorizontal switch
        {
            FibonacciLabelHorizontal.Center => (x0 + x1 - width) / 2,
            FibonacciLabelHorizontal.Right => x1 - width - TextGap,
            _ => x0 + TextGap
        };
        double top = style.LabelVertical switch
        {
            FibonacciLabelVertical.Middle => y - height / 2,
            FibonacciLabelVertical.Below => y + 1,
            _ => y - height - 1
        };
        return new Point(x, top);
    }

    /// <summary>Texte personnalisé facultatif : position dérivée de la géométrie (centré, sous la bordure basse).</summary>
    private void DrawCustomText(DrawingContext ctx, ManualText content, Rect rect, double strokeThickness)
    {
        if (!content.HasContent) return;
        FormattedText text = TextFor(content);
        ctx.DrawText(text, TextOrigin(rect, strokeThickness, text.Width));
    }

    private void DrawRiskReward(DrawingContext ctx, ManualRiskReward rr, Func<ChartPoint, Point> toPixel, bool selected)
    {
        RiskRewardLayout layout = RiskRewardLayout.Compute(rr, toPixel);
        Rect outer = layout.Outer;
        double entryY = layout.EntryY;

        // Deux zones partageant exactement la ligne d'entrée : haut = objectif (Long) ou stop (Short).
        var upper = new Rect(outer.Left, outer.Top, outer.Width, Math.Max(0, entryY - outer.Top));
        var lower = new Rect(outer.Left, entryY, outer.Width, Math.Max(0, outer.Bottom - entryY));
        bool isLong = rr.Direction == RiskRewardDirection.Long;
        ManualFill upperFill = isLong ? rr.GainFill : rr.LossFill;
        ManualFill lowerFill = isLong ? rr.LossFill : rr.GainFill;
        if (upperFill.Opacity > 0) ctx.DrawRectangle(FillFor(upperFill), null, upper);
        if (lowerFill.Opacity > 0) ctx.DrawRectangle(FillFor(lowerFill), null, lower);

        if (selected) ctx.DrawLine(Halo(rr.EntryStroke), new Point(outer.Left, entryY), new Point(outer.Right, entryY));
        ctx.DrawLine(PenFor(rr.EntryStroke), new Point(outer.Left, entryY), new Point(outer.Right, entryY));

        ctx.DrawText(TextFor(new ManualText(string.Join('\n', layout.Lines), rr.LabelColor)), layout.Label.TopLeft);
        DrawLockButton(ctx, layout.LockButton, rr.IsRiskRewardLocked, rr.LabelColor);
        DrawCustomText(ctx, rr.Text, outer, 0);
    }

    private static readonly IBrush ButtonBackground = new SolidColorBrush(Color.FromArgb(200, 0x1B, 0x20, 0x28));

    /// <summary>Cadenas fermé (verrouillé) ou ouvert (déverrouillé), dessiné avec des primitives.</summary>
    private static void DrawLockButton(DrawingContext ctx, Rect button, bool locked, Color color)
    {
        var pen = new Pen(new SolidColorBrush(color), 1.5);
        ctx.DrawRectangle(ButtonBackground, null, button, 4, 4);
        double cx = button.Center.X;
        var body = new Rect(cx - 5, button.Center.Y - 1, 10, 7.5);
        ctx.DrawRectangle(locked ? pen.Brush : null, pen, body, 1.5, 1.5);
        double top = body.Top - 5.5;
        var shackle = new StreamGeometry();
        using (StreamGeometryContext g = shackle.Open())
        {
            double lift = locked ? 0 : 3;
            g.BeginFigure(new Point(cx - 3.2, body.Top), false);
            g.LineTo(new Point(cx - 3.2, top + 2));
            g.ArcTo(new Point(cx + 3.2, top + 2), new Size(3.2, 3.2), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(cx + 3.2, body.Top - lift));
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, shackle);
    }

    /// <summary>Texte centré horizontalement, sous la bordure basse : dérivé de la géométrie du rectangle.</summary>
    internal static Point TextOrigin(Rect rectangle, double strokeThickness, double textWidth) =>
        new(rectangle.Center.X - textWidth / 2, rectangle.Bottom + strokeThickness / 2 + TextGap);

    private Pen PenFor(ManualStroke stroke, double opacity = 1)
    {
        var key = (stroke, opacity);
        if (_pens.TryGetValue(key, out Pen? pen)) return pen;
        pen = new Pen(new SolidColorBrush(stroke.Color, opacity), stroke.Thickness, stroke.Pattern.ToDashStyle(),
            stroke.Pattern == StrokePattern.Dotted ? PenLineCap.Round : PenLineCap.Flat);
        _pens[key] = pen;
        return pen;
    }

    private IBrush FillFor(ManualFill fill) => FillFor(fill.Color, fill.Opacity);

    private IBrush FillFor(Color color, double opacity)
    {
        var key = (color, opacity);
        if (_fills.TryGetValue(key, out IBrush? brush)) return brush;
        brush = new SolidColorBrush(color, opacity);
        _fills[key] = brush;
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

    private FormattedText TextFor(ManualText text) => TextFor(text.Content, text.Color);

    private FormattedText TextFor(string content, Color color)
    {
        var key = (content, color);
        if (_texts.TryGetValue(key, out FormattedText? cached)) return cached;
        if (_texts.Count >= TextCacheLimit) _texts.Clear();
        var formatted = new FormattedText(
            content,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            TextSize,
            new SolidColorBrush(color));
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
