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
        bool snapVisible,
        double plotLeft = 0,
        double plotTop = 0)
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

        if (manual.PreviewObject is { } preview)
        {
            DrawObject(ctx, preview, toPixel, false);
            if (manual.PendingFirst is ChartPoint first)
                DrawControlPoint(ctx, toPixel(first), ManualStroke.Default.Color);
        }

        if (manual.CreationRefusal is { } refusal)
            ctx.DrawText(TextFor(new ManualText(refusal, Color.FromRgb(0xFF, 0x8A, 0x3D))), new Point(plotLeft + 12, plotTop + 10));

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
                DrawCustomText(ctx, rectangle.Text, rect, rectangle.Stroke.Thickness);
                break;
            }
            case ManualRiskReward rr:
                DrawRiskReward(ctx, rr, toPixel, selected);
                break;
        }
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

        if (selected) ctx.DrawRectangle(null, Halo(rr.Stroke), outer);
        ctx.DrawRectangle(null, PenFor(rr.Stroke), outer);
        ctx.DrawLine(PenFor(rr.EntryStroke), new Point(outer.Left, entryY), new Point(outer.Right, entryY));

        ctx.DrawText(TextFor(new ManualText(string.Join('\n', layout.Lines), rr.LabelColor)), layout.Label.TopLeft);
        DrawLockButton(ctx, layout.LockButton, rr.IsRiskRewardLocked, rr.LabelColor);
        DrawCustomText(ctx, rr.Text, outer, rr.Stroke.Thickness);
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
