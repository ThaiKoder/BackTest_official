using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.IndicatorPresets;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>
/// Panels of the Indicator Presets shown on the main chart (tab of the INDICATORS panel): one pane per output
/// pane name (RSI, CVD…), stacked. The horizontal axis is the main chart's <see cref="ChartTimeViewport"/> with
/// the same plot layout as the CVD panel, so the bars line up with the candles; panning or zooming here moves
/// the chart. Each pane has its own vertical axis, automatic on the visible bars or fixed by the outputs' scale.
/// </summary>
public sealed class IndicatorPresetPanelControl : Control
{
    private static readonly Typeface Font = new("Segoe UI");
    private const double PaneGap = 6;

    private ChartTimeViewport _timeViewport = new();
    private IReadOnlyList<IndicatorPresetChartIndicator> _indicators = [];
    private bool _panning;
    private Point _lastPointer;
    private bool _redrawPosted;

    public IndicatorPresetPanelControl()
    {
        _timeViewport.Changed += TimeViewport_Changed;
        ClipToBounds = true;
    }

    /// <summary>Raised after a pan or zoom of the shared viewport from this panel.</summary>
    internal event EventHandler? TimeViewportInteraction;

    internal ChartTimeViewport TimeViewport
    {
        get => _timeViewport;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_timeViewport, value)) return;
            _timeViewport.Changed -= TimeViewport_Changed;
            _timeViewport = value;
            _timeViewport.Changed += TimeViewport_Changed;
            InvalidateVisual();
        }
    }

    internal IReadOnlyList<IndicatorPresetChartIndicator> Indicators => _indicators;

    /// <summary>Pane names drawn, in the order of the instances and their outputs.</summary>
    internal IReadOnlyList<string> PaneNames => _indicators
        .SelectMany(i => i.Preset.Outputs.Where(o => o.Visible && !o.IsOverlay).Select(o => o.Pane.Trim()))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal void SetIndicators(IEnumerable<IndicatorPresetChartIndicator> indicators)
    {
        foreach (var old in _indicators) old.Rendered -= RequestRedraw;
        _indicators = indicators.ToArray();
        foreach (var indicator in _indicators) indicator.Rendered += RequestRedraw;
        InvalidateVisual();
    }

    // The chart draws first, after each feed: the panels follow on the next render pass.
    private void RequestRedraw()
    {
        if (_redrawPosted) return;
        _redrawPosted = true;
        Dispatcher.UIThread.Post(() =>
        {
            _redrawPosted = false;
            InvalidateVisual();
        }, DispatcherPriority.Render);
    }

    private void TimeViewport_Changed(object? sender, EventArgs e) => RequestRedraw();

    private Rect PlotRect => ChartPlotLayout.GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));

    private double TimeToX(long ns, Rect plot) =>
        plot.Left + plot.Width / 2 + (ns / (double)MarketDataFormat.NanosecondsPerSecond - _timeViewport.CenterTimeSec) / _timeViewport.SecondsPerPixel;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        IBrush background = (IBrush?)Application.Current?.FindResource("Color.Background") ?? Brushes.Black;
        context.FillRectangle(background, bounds);
        var plot = PlotRect;
        var names = PaneNames;
        if (names.Count == 0 || plot.Height <= 0)
        {
            DrawText(context, "Aucun panneau : ajoutez au graphique un Indicator Preset à panneau (RSI, Stochastic RSI, CVD…).",
                new Point(plot.Left + 8, plot.Top + 8), ChartPalette.Text, 11);
            return;
        }
        var grid = new Pen(new SolidColorBrush(ChartPalette.WithAlpha(0x22, ChartPalette.Text)), 1);
        double each = plot.Height / names.Count;
        for (int p = 0; p < names.Count; p++)
        {
            var pane = new Rect(plot.Left, plot.Top + p * each + (p > 0 ? PaneGap / 2 : 0), plot.Width,
                Math.Max(10, each - (p > 0 ? PaneGap / 2 : 0) - (p < names.Count - 1 ? PaneGap / 2 : 0)));
            DrawPane(context, names[p], pane, grid);
        }
        DrawTimeAxis(context, plot);
    }

    private void DrawPane(DrawingContext context, string name, Rect pane, Pen grid)
    {
        var parts = new List<(IndicatorPresetChartIndicator Indicator, IndicatorSeries Series, int First, int Last)>();
        foreach (var indicator in _indicators)
        {
            var result = indicator.Result;
            if (result.Timestamps.Count == 0) continue;
            long duration = Math.Max(1, result.Timestamps.Count > 1 ? result.Timestamps[1] - result.Timestamps[0] : MarketDataFormat.NanosecondsPerMinute);
            var (first, last) = IndicatorPresetChartIndicator.VisibleRange(result.Timestamps, pane, ts => TimeToX(ts, pane), duration);
            foreach (var series in result.Series.Where(s => s.Definition.Visible && !s.Definition.IsOverlay &&
                                                              string.Equals(s.Definition.Pane.Trim(), name, StringComparison.OrdinalIgnoreCase)))
                parts.Add((indicator, series, first, last));
        }
        var (min, max) = Range(parts);
        double Y(double value) => pane.Bottom - (value - min) / (max - min) * pane.Height;
        context.DrawRectangle(null, grid, pane);
        DrawAxis(context, pane, min, max, grid);
        using (context.PushClip(pane))
        {
            foreach (var (indicator, series, first, last) in parts)
            {
                var timestamps = indicator.Result.Timestamps;
                double barWidth = timestamps.Count > 1 ? Math.Max(1, TimeToX(timestamps[1], pane) - TimeToX(timestamps[0], pane)) : 4;
                IndicatorSeriesRenderer.Draw(context, series, first, last, i => TimeToX(timestamps[i], pane), Y, pane, barWidth);
            }
        }
        DrawText(context, name, new Point(pane.Left + 6, pane.Top + 3), ChartPalette.Text, 11);
    }

    private static (double Min, double Max) Range(List<(IndicatorPresetChartIndicator Indicator, IndicatorSeries Series, int First, int Last)> parts)
    {
        double? fixedMin = parts.Select(p => p.Series.Definition.ScaleMinimum).FirstOrDefault(v => v.HasValue);
        double? fixedMax = parts.Select(p => p.Series.Definition.ScaleMaximum).FirstOrDefault(v => v.HasValue);
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        void Include(double value)
        {
            if (!double.IsFinite(value)) return;
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }
        foreach (var (_, s, first, last) in parts)
        {
            for (int i = first; i <= last && i < s.Values.Count; i++)
            {
                Include(s.Values[i]);
                if (s.High != null) Include(s.High[i]);
                if (s.Low != null) Include(s.Low[i]);
                if (s.FillTo != null) Include(s.FillTo[i]);
                if (s.Definition.Kind is IndicatorPlotKind.Histogram or IndicatorPlotKind.Area) Include(0);
            }
        }
        if (fixedMin is double a) min = a;
        if (fixedMax is double b) max = b;
        if (!double.IsFinite(min) || !double.IsFinite(max)) (min, max) = (0, 1);
        if (max - min < 1e-12) (min, max) = (min - 1, max + 1);
        double margin = (max - min) * 0.06;
        if (fixedMin == null) min -= margin;
        if (fixedMax == null) max += margin;
        return (min, max);
    }

    private static void DrawAxis(DrawingContext context, Rect pane, double min, double max, Pen grid)
    {
        double raw = (max - min) / Math.Max(2, pane.Height / 36);
        double power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double fraction = raw / power;
        double step = (fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10) * power;
        for (double v = Math.Ceiling(min / step) * step; v <= max; v += step)
        {
            double y = pane.Bottom - (v - min) / (max - min) * pane.Height;
            context.DrawLine(grid, new Point(pane.Left, y), new Point(pane.Right, y));
            DrawText(context, IndicatorPreviewChart.Format(v), new Point(4, y - 7), ChartPalette.Text, 10);
        }
    }

    private void DrawTimeAxis(DrawingContext context, Rect plot)
    {
        double spacing = 120 * _timeViewport.SecondsPerPixel;
        if (!(spacing > 0)) return;
        double left = _timeViewport.CenterTimeSec - plot.Width / 2 * _timeViewport.SecondsPerPixel;
        double step = new[] { 60.0, 300, 900, 1800, 3600, 7200, 14400, 43200, 86400, 604800 }.FirstOrDefault(s => s >= spacing, 2_592_000);
        TimeZoneInfo zone = _timeViewport.TimeZone;
        double first = ChartAxisValueFormatter.AlignTickDown(left, step, zone);
        if (first < left) first = ChartAxisValueFormatter.NextTick(first, step, zone);
        for (double t = first; ; t = ChartAxisValueFormatter.NextTick(t, step, zone))
        {
            double x = TimeToX((long)(t * MarketDataFormat.NanosecondsPerSecond), plot);
            if (x > plot.Right) break;
            var time = ChartAxisValueFormatter.ToDisplayTime(t, zone);
            DrawText(context, time.ToString(step >= 86400 ? "dd/MM" : "HH:mm", CultureInfo.InvariantCulture), new Point(x - 14, plot.Bottom + 4),
                ChartPalette.Text, 10);
        }
    }

    private static void DrawText(DrawingContext context, string text, Point at, Color color, double size) =>
        context.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size, new SolidColorBrush(color)), at);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || !PlotRect.Contains(point.Position)) return;
        _panning = true;
        _lastPointer = point.Position;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_panning) return;
        var current = e.GetPosition(this);
        _timeViewport.PanPixels(current.X - _lastPointer.X);
        _lastPointer = current;
        TimeViewportInteraction?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _panning = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var plot = PlotRect;
        if (plot.Width <= 0) return;
        double anchor = Math.Clamp(e.GetPosition(this).X, plot.Left, plot.Right);
        double scale = Math.Clamp(_timeViewport.SecondsPerPixel * (e.Delta.Y > 0 ? 1 / 1.10 : 1.10), 1e-6, 1e6);
        _timeViewport.ZoomAt(anchor, plot.Left, plot.Width, scale);
        TimeViewportInteraction?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }
}
