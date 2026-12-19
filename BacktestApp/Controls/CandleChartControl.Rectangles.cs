using Avalonia;
using Avalonia.Media;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

public sealed partial class CandleChartControl
{
    private readonly Dictionary<Guid, PatternDocument> _rectangleDocuments = [];
    // Definitions computed on the displayed series (chart-following instances and Pattern Builder previews).
    private readonly HashSet<Guid> _chartRectangleIds = [];
    private readonly Dictionary<RectangleStyle, (IBrush? Fill, Pen? Stroke)> _rectangleBrushes = [];
    private PatternRectangleSession? _rectangleSession;
    private long _firstRectangleBar;
    private int _rectangleFile = -1;
    private long _rectangleFileBase;
    private int _loadedRectangleFile;

    internal PatternRectangleSession? RectangleSession => _rectangleSession;
    internal PatternChartIndicators? PatternIndicators { get; set; }

    internal PatternRectangleRuntime ApplyRectangles(PatternDocument document)
    {
        if (_rectangleSession == null)
        {
            ResetRectangleSeries();
            SyncRectangles(false);
        }
        var runtime = _rectangleSession!.Configure(document);
        _rectangleDocuments[document.Sequence.Id] = document;
        _chartRectangleIds.Add(document.Sequence.Id);
        ReleaseUnusedStyles();
        InvalidateVisual();
        return runtime;
    }

    internal void RemoveRectangles(Guid id)
    {
        _rectangleDocuments.Remove(id);
        _chartRectangleIds.Remove(id);
        _rectangleSession?.Patterns.Remove(id);
        RemoveFixedRectangles(id);
        if (_chartRectangleIds.Count == 0) _rectangleSession = null;
        ReleaseUnusedStyles();
        InvalidateVisual();
    }

    private void ReleaseUnusedStyles()
    {
        if (_rectangleBrushes.Count == 0) return;
        var unused = _rectangleBrushes.Keys.ToHashSet();
        foreach (var document in _rectangleDocuments.Values)
        foreach (var drawing in document.Rectangles)
        {
            unused.Remove(drawing.Options.Style);
            foreach (var rule in drawing.Options.Invalidations)
                if (rule.NewStyle != null) unused.Remove(rule.NewStyle);
        }
        foreach (var style in unused) _rectangleBrushes.Remove(style);
    }

    private void ResetRectangleSeries()
    {
        _rectangleFile = _loadedRectangleFile;
        _rectangleFileBase = 0;
        _firstRectangleBar = _ringFirstGlobalIdx;
        _rectangleSession = new(GetActiveCandleDurationSeconds() * MarketDataFormat.NanosecondsPerSecond);
        foreach (var id in _chartRectangleIds) _rectangleSession.Configure(_rectangleDocuments[id]);
    }

    private long _previousFileCount;

    private void SyncRectangles(bool replayOnly)
    {
        SyncFixedTimeframes();
        if (_rectangleSession == null && _chartRectangleIds.Count == 0) return;
        if (_rectangleSession == null) ResetRectangleSeries();
        if (_loadedRectangleFile != _rectangleFile)
        {
            if (_loadedRectangleFile == _rectangleFile + 1 &&
                _firstRectangleBar + _rectangleSession!.Count == _rectangleFileBase + _previousFileCount)
            {
                _rectangleFileBase += _previousFileCount;
                _rectangleFile = _loadedRectangleFile;
            }
            else ResetRectangleSeries();
        }
        _previousFileCount = _uiCandleIndex?.Count ?? 0;
        long start = _rectangleFileBase + _ringFirstGlobalIdx - _firstRectangleBar;
        if (start < 0 || start > _rectangleSession!.Count)
        {
            // A jump outside the cached contiguous series changes available history.
            ResetRectangleSeries();
            start = 0;
        }
        int last = GetLastDisplayedCandleIndex();
        // This provider reads finalized historical files. Replay may cut the last
        // bucket short, including multiple records with the same start time.
        while (last >= 0 && IsFormingInReplay(last)) last--;
        try
        {
            _rectangleSession!.Sync((int)start, last + 1, i => ReadMarketCandle(i, true), !replayOnly);
        }
        catch (Exception ex) when (ex is System.IO.InvalidDataException or OverflowException)
        {
            // Do not mix unordered files or retain results from a partial update.
            ResetRectangleSeries();
            foreach (var runtime in _rectangleSession!.Patterns.Values) runtime.Metrics.Error = ex.Message;
        }
    }

    private (IBrush? Fill, Pen? Stroke) RectangleBrushes(RectangleStyle style)
    {
        if (_rectangleBrushes.TryGetValue(style, out var cached)) return cached;
        var fill = style.ShowFill ? new SolidColorBrush(Color.Parse(style.Fill), style.FillOpacity / 100d) : null;
        var stroke = style.ShowBorder ? new Pen(
            new SolidColorBrush(Color.Parse(style.Border), style.BorderOpacity / 100d),
            (double)style.Thickness, style.Stroke.ToDashStyle()) : null;
        return _rectangleBrushes[style] = (fill, stroke);
    }

    private void DrawPatternRectangles(DrawingContext context, Rect plot)
    {
        long FromX(double x) => (long)(ScreenXToWorldTime(x, plot) * MarketDataFormat.NanosecondsPerSecond);
        long from = FromX(plot.Left), to = FromX(plot.Right);
        var instances = PatternIndicators?.All ?? [];
        if (_rectangleSession is { Count: > 0 } chartSession)
        {
            foreach (var (id, runtime) in chartSession.Patterns)
            {
                bool any = false;
                foreach (var instance in instances)
                {
                    if (instance.DefinitionId != id) continue;
                    any = true;
                    if (instance.TimeframeSeconds == null) DrawRuntime(context, plot, from, to, chartSession, runtime, instance);
                }
                // A definition shown by Pattern Builder without any chart instance.
                if (!any) DrawRuntime(context, plot, from, to, chartSession, runtime, null);
            }
        }
        // Instances with a fixed timeframe: their own session, independent of the displayed timeframe.
        foreach (var instance in instances)
        {
            if (instance.TimeframeSeconds is not int seconds || FixedSession(seconds).Session is not { Count: > 0 } session ||
                !session.Patterns.TryGetValue(instance.DefinitionId, out var runtime)) continue;
            DrawRuntime(context, plot, from, to, session, runtime, instance);
        }
    }

    private void DrawRuntime(DrawingContext context, Rect plot, long from, long to, PatternRectangleSession session,
        PatternRectangleRuntime runtime, PatternInstance? instance)
    {
        if (instance is { Visible: false }) return;
        double X(long ns) => WorldTimeToScreenX(TsNsToEpochSeconds(ns), plot);
        // The limit selects a tail of the detections; it never alters them.
        int firstRank = runtime.Occurrences.FirstDisplayed(instance?.MaxOccurrences);
        if (runtime.Layers.Count == 0)
        {
            DrawOccurrenceMarkers(context, plot, from, to, session, runtime, firstRank);
            return;
        }
        foreach (var layer in runtime.Layers.Values)
            layer.Visible(from, to, item =>
            {
                var state = item.State;
                var style = state.Override ?? layer.Definition.Options.Style;
                double margin = 2 + (double)style.Thickness;
                var time = state.Times;
                double left = time.Start.Time is long start ? X(start) : plot.Left - margin;
                double right = time.End.Pending ? X(session.ConfirmedThrough) :
                    time.End.Time is long end ? X(end) : plot.Right + margin;
                double top = state.Prices.Upper is decimal high ? PriceToY((double)high, plot) : plot.Top - margin;
                double bottom = state.Prices.Lower is decimal low ? PriceToY((double)low, plot) : plot.Bottom + margin;
                bool line = layer.Definition.Options.IsLine;
                if (right <= left || right < plot.Left || left > plot.Right ||
                    bottom < plot.Top || top > plot.Bottom || (!line && top > bottom)) return;
                var (fill, stroke) = RectangleBrushes(style);
                double x1 = Math.Max(plot.Left - margin, left);
                double x2 = Math.Min(plot.Right + margin, right);
                if (line)
                {
                    if (stroke != null)
                    {
                        context.DrawLine(stroke, new Point(x1, top), new Point(x2, top));
                        runtime.Metrics.Drawn++;
                    }
                    return;
                }
                double y1 = Math.Max(plot.Top - margin, top);
                double y2 = Math.Min(plot.Bottom + margin, bottom);
                // Equal levels: a flat rectangle stays visible, even without border.
                context.DrawRectangle(fill, stroke, new Rect(x1, y1, x2 - x1, Math.Max(1, y2 - y1)));
                runtime.Metrics.Drawn++;
            }, firstRank);
    }

    private static readonly IBrush OccurrenceMarkerBrush = new SolidColorBrush(Color.FromRgb(0x4F, 0x8C, 0xFF));

    /// <summary>
    /// A pattern without drawing is shown by a small triangle under the Low of each detected N. The display
    /// limit selects the same tail of detections as for drawings; detections themselves are never changed.
    /// </summary>
    private void DrawOccurrenceMarkers(DrawingContext context, Rect plot, long from, long to, PatternRectangleSession session,
        PatternRectangleRuntime runtime, int firstRank)
    {
        var ranks = runtime.Occurrences.Ranks;
        int start = 0, end = ranks.Count;
        while (start < end)
        {
            int middle = (start + end) / 2;
            if (ranks[middle] < firstRank) start = middle + 1; else end = middle;
        }
        for (int i = start; i < ranks.Count; i++)
        {
            var bar = runtime.Bar(ranks[i]);
            long centre = bar.TimestampNanoseconds + session.Duration / 2;
            if (centre < from || centre > to) continue;
            double x = WorldTimeToScreenX(TsNsToEpochSeconds(centre), plot);
            double y = PriceToY((double)bar.Low, plot) + 4;
            if (y > plot.Bottom) continue;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(x, y), true);
                g.LineTo(new Point(x - 4, y + 7));
                g.LineTo(new Point(x + 4, y + 7));
                g.EndFigure(true);
            }
            context.DrawGeometry(OccurrenceMarkerBrush, null, geometry);
            runtime.Metrics.Drawn++;
        }
    }
}
