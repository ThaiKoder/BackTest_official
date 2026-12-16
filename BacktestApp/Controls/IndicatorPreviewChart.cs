using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BacktestApp.IndicatorPresets;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>
/// Preview chart of the Indicator Preset editor: the candles with the overlay outputs, then one separate panel
/// per <see cref="IndicatorOutput.Pane"/> name. Every pane shares the same horizontal axis (bar index: pan by
/// dragging, zoom with the wheel), so the panels stay synchronised with the candles; each pane has its own
/// vertical axis, automatic on the visible bars or fixed by the outputs' scale. The crosshair reads every
/// visible output at the hovered bar. The control only draws: data and results are given by its owner.
/// </summary>
internal sealed class IndicatorPreviewChart : Control
{
    private const double AxisWidth = 64;
    private const double TimeAxisHeight = 20;
    private const double PaneGap = 6;
    private static readonly Typeface Font = new("Segoe UI");

    private IReadOnlyList<IndicatorCandle> _candles = [];
    private IndicatorResult? _result;
    private double _firstBar;
    private double _barWidth = 7;
    private Point? _drag;
    private double _dragFirstBar;
    private Point? _pointer;
    private bool _stale;

    internal IReadOnlyList<IndicatorCandle> Candles => _candles;

    internal IndicatorResult? Result => _result;

    /// <summary>Panes drawn under the candles, in the order of the outputs.</summary>
    internal IReadOnlyList<string> PaneNames => _result == null ? [] :
        _result.Series.Where(s => s.Definition.Visible && !s.Definition.IsOverlay)
            .Select(s => s.Definition.Pane.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>The shown result is the last valid one, not the current text (drawn with a note).</summary>
    internal bool IsStale
    {
        get => _stale;
        set
        {
            _stale = value;
            InvalidateVisual();
        }
    }

    internal double FirstVisibleBar => _firstBar;

    internal double BarWidth => _barWidth;

    /// <summary>Sets the candles; the view keeps its position when the series only grew, otherwise shows the last bars.</summary>
    internal void SetCandles(IReadOnlyList<IndicatorCandle> candles)
    {
        bool same = _candles.Count > 0 && candles.Count >= _candles.Count && candles[0].TimestampNs == _candles[0].TimestampNs;
        _candles = candles;
        _result = null;
        if (!same) ShowLast();
        InvalidateVisual();
    }

    internal void SetResult(IndicatorResult? result, bool stale = false)
    {
        _result = result;
        _stale = stale;
        InvalidateVisual();
    }

    internal void ShowLast()
    {
        double visible = VisibleBarCount();
        _firstBar = Math.Max(0, _candles.Count - visible);
    }

    private double PlotWidth => Math.Max(10, Bounds.Width - AxisWidth);

    private double VisibleBarCount() => Math.Max(5, (Bounds.Width > 0 ? PlotWidth : 800) / _barWidth);

    // ----- Interaction -----------------------------------------------------------------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _drag = e.GetPosition(this);
        _dragFirstBar = _firstBar;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        if (_drag is { } start)
        {
            _firstBar = ClampFirst(_dragFirstBar - (_pointer.Value.X - start.X) / _barWidth);
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        double x = Math.Clamp(e.GetPosition(this).X, 0, PlotWidth);
        double anchor = _firstBar + x / _barWidth;
        _barWidth = Math.Clamp(_barWidth * (e.Delta.Y > 0 ? 1.15 : 1 / 1.15), 1, 40);
        _firstBar = ClampFirst(anchor - x / _barWidth);
        e.Handled = true;
        InvalidateVisual();
    }

    private double ClampFirst(double first) => Math.Clamp(first, -VisibleBarCount() * 0.8, Math.Max(0, _candles.Count - 5));

    // ----- Layout ----------------------------------------------------------------------------

    private readonly record struct Pane(string Name, Rect Plot);

    private List<Pane> Layout()
    {
        var names = PaneNames;
        double height = Math.Max(40, Bounds.Height - TimeAxisHeight);
        double main = names.Count == 0 ? height : Math.Max(height * 0.55, height - names.Count * 110);
        double each = names.Count == 0 ? 0 : (height - main) / names.Count;
        var panes = new List<Pane> { new("", new Rect(0, 0, PlotWidth, main - (names.Count > 0 ? PaneGap / 2 : 0))) };
        double y = main;
        foreach (var name in names)
        {
            panes.Add(new(name, new Rect(0, y + PaneGap / 2, PlotWidth, Math.Max(10, each - PaneGap))));
            y += each;
        }
        return panes;
    }

    private IEnumerable<IndicatorSeries> SeriesOf(string pane) => _result == null ? [] :
        _result.Series.Where(s => s.Definition.Visible &&
                                  string.Equals(s.Definition.Pane.Trim(), pane, StringComparison.OrdinalIgnoreCase));

    // ----- Rendering -------------------------------------------------------------------------

    public override void Render(DrawingContext context)
    {
        var background = new SolidColorBrush(ChartPalette.Background);
        context.FillRectangle(background, new Rect(Bounds.Size));
        if (_candles.Count == 0)
        {
            DrawText(context, "Aucune bougie : ouvrez un dataset dans le graphique principal puis rechargez l'aperçu.",
                new Point(12, 12), ChartPalette.Text, 12);
            return;
        }
        int first = Math.Max(0, (int)Math.Floor(_firstBar));
        int last = Math.Min(_candles.Count - 1, (int)Math.Ceiling(_firstBar + VisibleBarCount()));
        if (last < first) return;
        var grid = new Pen(new SolidColorBrush(ChartPalette.WithAlpha(0x22, ChartPalette.Text)), 1);
        var panes = Layout();
        foreach (var pane in panes)
        {
            var (min, max) = Range(pane.Name, first, last);
            double Y(double value) => pane.Plot.Bottom - (value - min) / (max - min) * pane.Plot.Height;
            context.DrawRectangle(null, grid, pane.Plot);
            DrawAxis(context, pane.Plot, min, max, grid);
            using (context.PushClip(pane.Plot))
            {
                if (pane.Name.Length == 0) DrawCandles(context, first, last, Y);
                foreach (var series in SeriesOf(pane.Name)) DrawSeries(context, series, first, last, Y, pane.Plot);
            }
            if (pane.Name.Length > 0) DrawText(context, pane.Name, new Point(pane.Plot.X + 6, pane.Plot.Y + 3), ChartPalette.Text, 11);
        }
        DrawTimeAxis(context, first, last, panes[^1].Plot.Bottom);
        DrawCrosshair(context, panes);
        if (_stale)
            DrawText(context, "Aperçu non à jour : dernier résultat valide affiché", new Point(8, panes[0].Plot.Bottom - 18),
                ChartPalette.Negative, 11);
    }

    private double X(int bar) => (bar - _firstBar + 0.5) * _barWidth;

    private (double Min, double Max) Range(string pane, int first, int last)
    {
        var series = SeriesOf(pane).ToArray();
        double? fixedMin = series.Select(s => s.Definition.ScaleMinimum).FirstOrDefault(v => v.HasValue);
        double? fixedMax = series.Select(s => s.Definition.ScaleMaximum).FirstOrDefault(v => v.HasValue);
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        void Include(double value)
        {
            if (!double.IsFinite(value)) return;
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }
        for (int i = first; i <= last; i++)
        {
            if (pane.Length == 0)
            {
                Include(_candles[i].Low);
                Include(_candles[i].High);
            }
            foreach (var s in series)
            {
                if (i >= s.Values.Count) continue;
                Include(s.Values[i]);
                if (s.High != null) Include(s.High[i]);
                if (s.Low != null) Include(s.Low[i]);
                if (s.FillTo != null) Include(s.FillTo[i]);
                if (s.Definition.Kind is IndicatorPlotKind.Histogram or IndicatorPlotKind.Area && pane.Length > 0) Include(0);
            }
        }
        if (fixedMin is double a) min = a;
        if (fixedMax is double b) max = b;
        if (!double.IsFinite(min) || !double.IsFinite(max)) (min, max) = (0, 1);
        if (max - min < 1e-12) (min, max) = (min - 1, max + 1);
        if (fixedMin == null || fixedMax == null)
        {
            double margin = (max - min) * 0.06;
            if (fixedMin == null) min -= margin;
            if (fixedMax == null) max += margin;
        }
        return (min, max);
    }

    private void DrawCandles(DrawingContext context, int first, int last, Func<double, double> y)
    {
        var up = new SolidColorBrush(ChartPalette.Positive);
        var down = new SolidColorBrush(ChartPalette.Negative);
        double body = Math.Max(1, _barWidth * 0.7);
        for (int i = first; i <= last; i++)
        {
            var c = _candles[i];
            DrawCandle(context, X(i), body, y(c.Open), y(c.High), y(c.Low), y(c.Close), c.Close >= c.Open ? up : down, 1);
        }
    }

    private static void DrawCandle(DrawingContext context, double x, double width, double open, double high, double low,
        double close, IBrush brush, double opacity)
    {
        using var _ = context.PushOpacity(opacity);
        context.DrawLine(new Pen(brush, 1), new Point(x, high), new Point(x, low));
        double top = Math.Min(open, close);
        context.FillRectangle(brush, new Rect(x - width / 2, top, width, Math.Max(1, Math.Abs(close - open))));
    }

    private void DrawSeries(DrawingContext context, IndicatorSeries series, int first, int last, Func<double, double> y, Rect plot)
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
                double body = Math.Max(1, _barWidth * 0.7);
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
                double width = Math.Max(1, _barWidth * 0.7);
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
                FillBetween(context, series.Values, series.FillTo, first, end, y, new SolidColorBrush(color, opacity * 0.35));
                break;
            case IndicatorPlotKind.Area:
            {
                // The area fills down to zero when zero is in view, otherwise to the nearest edge of the pane.
                double zero = Math.Clamp(y(0), plot.Top, plot.Bottom);
                FillBetween(context, series.Values, null, first, end, y, new SolidColorBrush(color, opacity * 0.3), zero);
                DrawLine(context, series, first, end, y, definition, opacity, ColorAt);
                break;
            }
            default:
                DrawLine(context, series, first, end, y, definition, opacity, ColorAt);
                break;
        }
    }

    private void DrawLine(DrawingContext context, IndicatorSeries series, int first, int end, Func<double, double> y,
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

    private void FillBetween(DrawingContext context, IReadOnlyList<double> upper, IReadOnlyList<double>? lower, int first, int end,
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

    private static Pen Pen(Color color, IndicatorOutput definition, double opacity) => new(
        new SolidColorBrush(color, opacity), Math.Clamp(definition.Thickness, 0.5, 8),
        definition.LineStyle switch
        {
            IndicatorLineStyle.Dashed => new DashStyle([4, 3], 0),
            IndicatorLineStyle.Dotted => new DashStyle([1, 2], 0),
            _ => null
        });

    internal static Color ParseColor(string? text, Color fallback) =>
        !string.IsNullOrWhiteSpace(text) && Color.TryParse(text.Trim(), out var color) ? color : fallback;

    private void DrawAxis(DrawingContext context, Rect plot, double min, double max, Pen grid)
    {
        double step = NiceStep((max - min) / Math.Max(2, plot.Height / 40));
        for (double v = Math.Ceiling(min / step) * step; v <= max; v += step)
        {
            double y = plot.Bottom - (v - min) / (max - min) * plot.Height;
            context.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            DrawText(context, Format(v), new Point(plot.Right + 4, y - 7), ChartPalette.Text, 10);
        }
    }

    private void DrawTimeAxis(DrawingContext context, int first, int last, double top)
    {
        double spacing = 110;
        int every = Math.Max(1, (int)Math.Ceiling(spacing / _barWidth));
        for (int i = first - first % every; i <= last; i += every)
        {
            if (i < first) continue;
            var time = DateTimeOffset.FromUnixTimeMilliseconds(_candles[i].TimestampNs / 1_000_000).UtcDateTime;
            DrawText(context, time.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture), new Point(X(i) - 30, top + 3), ChartPalette.Text, 10);
        }
    }

    private void DrawCrosshair(DrawingContext context, List<Pane> panes)
    {
        if (_pointer is not { } pointer || pointer.X > PlotWidth || _candles.Count == 0) return;
        int bar = (int)Math.Floor(_firstBar + pointer.X / _barWidth);
        if (bar < 0 || bar >= _candles.Count) return;
        var pen = new Pen(new SolidColorBrush(ChartPalette.WithAlpha(0x88, ChartPalette.Text)), 1, new DashStyle([3, 3], 0));
        context.DrawLine(pen, new Point(X(bar), 0), new Point(X(bar), panes[^1].Plot.Bottom));
        var c = _candles[bar];
        var time = DateTimeOffset.FromUnixTimeMilliseconds(c.TimestampNs / 1_000_000).UtcDateTime;
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm} UTC  O {1}  H {2}  L {3}  C {4}  V {5}", time,
                Format(c.Open), Format(c.High), Format(c.Low), Format(c.Close), Format(c.Volume))
        };
        if (_result != null)
        {
            foreach (var s in _result.Series.Where(s => s.Definition.Visible && s.Definition.IsSeries && bar < s.Values.Count))
                lines.Add($"{s.Definition.Name} = {(double.IsFinite(s.Values[bar]) ? Format(s.Values[bar]) : "invalide")}");
        }
        double y = 4;
        foreach (string line in lines)
        {
            DrawText(context, line, new Point(8, y), ChartPalette.Text, 11, background: true);
            y += 15;
        }
    }

    private static double NiceStep(double raw)
    {
        if (!(raw > 0) || !double.IsFinite(raw)) return 1;
        double power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double fraction = raw / power;
        return (fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10) * power;
    }

    internal static string Format(double value) =>
        Math.Abs(value) >= 1000 ? value.ToString("0.##", CultureInfo.InvariantCulture) : value.ToString("0.####", CultureInfo.InvariantCulture);

    private static void DrawText(DrawingContext context, string text, Point at, Color color, double size, bool background = false)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size, new SolidColorBrush(color));
        if (background)
            context.FillRectangle(new SolidColorBrush(ChartPalette.Background, 0.8), new Rect(at.X - 2, at.Y, formatted.Width + 4, formatted.Height));
        context.DrawText(formatted, at);
    }
}
