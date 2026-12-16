using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>
/// Read-only drawing of a <see cref="PatternIllustration"/>: the candles it reads and their annotations,
/// a count when only part of a long window is drawn, and the formula when no candle is read.
/// </summary>
internal sealed class PatternIllustrationControl : Control
{
    private PatternIllustration _illustration = PatternIllustration.Empty;

    internal PatternIllustrationControl(PatternAnnotationStyle style)
    {
        Style = style;
        ClipToBounds = true;
    }

    internal PatternAnnotationStyle Style { get; }

    internal PatternIllustration Illustration
    {
        get => _illustration;
        set
        {
            _illustration = value ?? PatternIllustration.Empty;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        var illustration = _illustration;
        if (illustration.Candles.Count == 0)
        {
            // Presets without candle (constants, parameters) keep the same tile with their formula.
            string formula = string.IsNullOrWhiteSpace(illustration.Note) ? "ƒ" : "ƒ  " + illustration.Note;
            var text = PatternAnnotationRenderer.Text(formula, Style.FontSize + 1, ChartPalette.AnnotationAccent);
            text.MaxTextWidth = Math.Max(1, bounds.Width - 8);
            text.MaxLineCount = 3;
            text.Trimming = TextTrimming.CharacterEllipsis;
            text.TextAlignment = TextAlignment.Center;
            context.DrawText(text, new Point(4, Math.Max(2, (bounds.Height - text.Height) / 2)));
            return;
        }

        double top = illustration.IsCondensed || illustration.Note != null ? Style.FontSize + 4 : 4;
        var plot = new Rect(bounds.X + 4, bounds.Y + top, Math.Max(1, bounds.Width - 8), Math.Max(1, bounds.Height - top - 4));
        var layout = PatternChartLayout.For(plot, illustration.Candles, illustration.Annotations, Style);
        foreach (var candle in illustration.Candles) PatternAnnotationRenderer.DrawCandle(context, layout, candle);
        var columns = PatternAnnotationRenderer.Columns(illustration.Annotations);
        foreach (var annotation in illustration.Annotations)
        {
            var candle = illustration.Candles.FirstOrDefault(c => c.BarsAgo == annotation.BarsAgo);
            PatternAnnotationRenderer.Draw(context, layout, annotation, candle, columns.GetValueOrDefault(annotation));
        }

        var muted = ChartPalette.Text;
        if (illustration.IsCondensed)
        {
            // The real window is longer than the drawing: show how many candles are read.
            var count = PatternAnnotationRenderer.Text($"… {illustration.CandleCount} bougies", Style.FontSize, muted);
            context.DrawText(count, new Point(4, 1));
        }
        if (illustration.Note != null)
        {
            var badge = PatternAnnotationRenderer.Text("ƒ(x)", Style.FontSize, ChartPalette.AnnotationAccent);
            context.DrawText(badge, new Point(bounds.Width - badge.Width - 4, 1));
        }
    }
}
