using Avalonia;
using Avalonia.Media;
using BacktestApp.IndicatorPresets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>
/// Drawing of one Indicator Preset output (line, histogram, area, scatter, candlesticks, level, fill) with its
/// colour, conditional colour, thickness, opacity and style. Shared by the editor preview (bars evenly spaced)
/// and the main chart and its panel (bars placed by time): the caller gives the X of a bar and the Y of a value.
/// </summary>
internal static class IndicatorSeriesRenderer
{
    internal static void DrawCandle(DrawingContext context, double x, double width, double open, double high, double low,
        double close, IBrush brush, double opacity)
    {
        using var _ = context.PushOpacity(opacity);
        context.DrawLine(new Pen(brush, 1), new Point(x, high), new Point(x, low));
        double top = Math.Min(open, close);
        context.FillRectangle(brush, new Rect(x - width / 2, top, width, Math.Max(1, Math.Abs(close - open))));
    }

    internal static void Draw(DrawingContext context, IndicatorSeries series, int first, int last, Func<int, double> X, Func<double, double> y,
        Rect plot, double barWidth)
    {
        var definition = series.Definition;
        var color = ParseColor(definition.Color, ChartPalette.Accent);
        var alternate = ParseColor(definition.AlternateColor, ChartPalette.Negative);
        Color ColorAt(int i) => series.Alternate is { } flags && i < flags.Count && flags[i] ? alternate : color;
        int end = Math.Min(last, series.Values.Count - 1);
        double opacity = Math.Clamp(definition.Opacity, 0, 1);
        switch (definition.Kind)
        {
            case IndicatorPlotKind.Candlestick when series.Open != null && series.High != null && series.Low != null:
            {
                double body = Math.Max(1, barWidth * 0.7);
                for (int i = first; i <= end; i++)
                {
                    double o = series.Open[i], h = series.High[i], l = series.Low[i], c = series.Values[i];
                    if (!double.IsFinite(o) || !double.IsFinite(c)) continue;
                    var brush = series.Alternate != null
                        ? new SolidColorBrush(ColorAt(i))
                        : new SolidColorBrush(c >= o ? ChartPalette.Positive : ChartPalette.Negative);
                    DrawCandle(context, X(i), body, y(o), y(double.IsFinite(h) ? h : Math.Max(o, c)),
                        y(double.IsFinite(l) ? l : Math.Min(o, c)), y(c), brush, opacity);
                }
                break;
            }
            case IndicatorPlotKind.Histogram:
            {
                double zero = y(0);
                double width = Math.Max(1, barWidth * 0.7);
                for (int i = first; i <= end; i++)
                {
                    double v = series.Values[i];
                    if (!double.IsFinite(v)) continue;
                    double top = Math.Min(zero, y(v));
                    context.FillRectangle(new SolidColorBrush(ColorAt(i), opacity),
                        new Rect(X(i) - width / 2, top, width, Math.Max(1, Math.Abs(y(v) - zero))));
                }
                break;
            }
            case IndicatorPlotKind.Scatter:
            {
                double radius = Math.Max(1.5, definition.Thickness * 1.2);
                for (int i = first; i <= end; i++)
                {
                    double v = series.Values[i];
                    if (double.IsFinite(v))
                        context.DrawEllipse(new SolidColorBrush(ColorAt(i), opacity), null, new Point(X(i), y(v)), radius, radius);
                }
                break;
            }
            case IndicatorPlotKind.HorizontalLine:
            {
                double v = Enumerable.Range(first, Math.Max(0, end - first + 1)).Select(i => series.Values[i])
                    .LastOrDefault(double.IsFinite, double.NaN);
                if (double.IsFinite(v))
                    context.DrawLine(Pen(color, definition, opacity), new Point(plot.Left, y(v)), new Point(plot.Right, y(v)));
                break;
            }
            case IndicatorPlotKind.FillBetween when series.FillTo != null:
                FillBetween(context, series.Values, series.FillTo, first, end, X, y, new SolidColorBrush(color, opacity * 0.35));
                break;
            case IndicatorPlotKind.Area:
            {
                // The area fills down to zero when zero is in view, otherwise to the nearest edge of the pane.
                double zero = Math.Clamp(y(0), plot.Top, plot.Bottom);
                FillBetween(context, series.Values, null, first, end, X, y, new SolidColorBrush(color, opacity * 0.3), zero);
                DrawLine(context, series, first, end, X, y, definition, opacity, ColorAt);
                break;
            }
            default:
                DrawLine(context, series, first, end, X, y, definition, opacity, ColorAt);
                break;
        }
    }

    private static void DrawLine(DrawingContext context, IndicatorSeries series, int first, int end, Func<int, double> X, Func<double, double> y,
        IndicatorOutput definition, double opacity, Func<int, Color> colorAt)
    {
        // Segments are drawn per colour run; NaN breaks the line.
        int start = Math.Max(first - 1, 0);
        Point? previous = null;
        for (int i = start; i <= end; i++)
        {
            double v = series.Values[i];
            if (!double.IsFinite(v))
            {
                previous = null;
                continue;
            }
            var point = new Point(X(i), y(v));
            if (previous is { } p) context.DrawLine(Pen(colorAt(i), definition, opacity), p, point);
            previous = point;
        }
    }

    private static void FillBetween(DrawingContext context, IReadOnlyList<double> upper, IReadOnlyList<double>? lower, int first, int end,
        Func<int, double> X,
        Func<double, double> y, IBrush brush, double baseline = double.NaN)
    {
        int i = first;
        while (i <= end)
        {
            while (i <= end && !Valid(i)) i++;
            int runStart = i;
            while (i <= end && Valid(i)) i++;
            int runEnd = i - 1;
            if (runEnd <= runStart) continue;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(X(runStart), y(upper[runStart])), true);
                for (int k = runStart + 1; k <= runEnd; k++) g.LineTo(new Point(X(k), y(upper[k])));
                for (int k = runEnd; k >= runStart; k--) g.LineTo(new Point(X(k), Lower(k)));
                g.EndFigure(true);
            }
            context.DrawGeometry(brush, null, geometry);
        }

        bool Valid(int k) => k < upper.Count && double.IsFinite(upper[k]) && (lower == null || (k < lower.Count && double.IsFinite(lower[k])));
        double Lower(int k) => lower == null ? baseline : y(lower[k]);
    }

    internal static Pen Pen(Color color, IndicatorOutput definition, double opacity) => new(
        new SolidColorBrush(color, opacity), Math.Clamp(definition.Thickness, 0.5, 8),
        definition.LineStyle switch
        {
            IndicatorLineStyle.Dashed => new DashStyle([4, 3], 0),
            IndicatorLineStyle.Dotted => new DashStyle([1, 2], 0),
            _ => null
        });

    internal static Color ParseColor(string? text, Color fallback) =>
        !string.IsNullOrWhiteSpace(text) && Color.TryParse(text.Trim(), out var color) ? color : fallback;

}
