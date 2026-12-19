using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BacktestApp.Strategy;
using MarketData.Core;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>A group drawn on the scenario chart: its kind, its name and the drawn steps or free objects it contains.</summary>
internal sealed record StrategyScenarioGroupOutline(Guid GroupId, StrategyGroupKind Kind, string Name, IReadOnlyList<Guid> Members, bool Selected);

/// <summary>Marker of the graphic simulation: what the real engine did at an instant of the synthetic series.</summary>
internal sealed record StrategyScenarioMark(long TimeNanoseconds, Guid? StepId, bool Failure, string Text);

/// <summary>
/// Common X/Y construction chart of the Strategy Builder. Every step is drawn on one time axis (in
/// nanoseconds, proportional or compressed) and one price axis: candles with the shared
/// <see cref="PatternAnnotationRenderer"/> (Bullish green, Bearish red, Both blue), characteristics as
/// blue points, comparisons as blue dashed links, pattern drawings, the trading trigger as a reused RR.
/// The camera (zoom, pan) never changes the data; moving a step only raises an event, applied by the owner to
/// the presentation layout. Rendering never mutates anything.
/// </summary>
internal sealed class StrategyScenarioChart : Control
{
    internal const double HeaderHeight = 46;
    private const double HeaderRowHeight = 20;
    private const int HeaderRows = 2;
    internal const double AxisHeight = 22;
    /// <summary>Same width as the price axis of the main chart (<see cref="ChartPlotLayout.LeftAxisWidth"/>).</summary>
    internal const double PriceAxisWidth = ChartPlotLayout.LeftAxisWidth;
    private const double HitRadius = 7;
    private const double DragThreshold = 4;

    private StrategyScenario? _scenario;
    private StrategyScenarioTrade? _trade;
    private IReadOnlyList<StrategyScenarioMark> _marks = [];
    private TimeAxis _axis = TimeAxis.Empty;
    private bool _fitted;

    // Camera: first visible axis unit, pixels per unit, top visible price and pixels per price unit.
    private double _viewUnit;
    private double _unitWidth = 20;
    private decimal _viewTop = 100;
    private double _priceHeight = 2;

    private Point? _pressPoint;
    private Hit? _pressHit;
    private bool _dragging;
    private Point _lastPoint;
    private Vector _dragOffset;
    private Hit? _hover;

    internal StrategyScenarioChart()
    {
        ClipToBounds = true;
        Focusable = true;
        MinHeight = 260;
    }

    // ───────────── inputs ─────────────

    internal StrategyScenario? Scenario
    {
        get => _scenario;
        set
        {
            _scenario = value;
            _axis = value == null ? TimeAxis.Empty : TimeAxis.For(value, View.TimeAxis);
            if (!_fitted && value != null && Bounds.Width > 0) FitAll();
            InvalidateVisual();
        }
    }

    internal StrategyScenarioView View { get; private set; } = new();

    internal void SetView(StrategyScenarioView view)
    {
        bool axisChanged = view.TimeAxis != View.TimeAxis;
        View = view;
        if (axisChanged && _scenario != null)
        {
            _axis = TimeAxis.For(_scenario, view.TimeAxis);
            FitAll();
        }
        InvalidateVisual();
    }

    internal StrategyScenarioTrade? Trade
    {
        get => _trade;
        set { _trade = value; InvalidateVisual(); }
    }

    /// <summary>Markers of the last graphic simulation (empty in construction mode).</summary>
    internal IReadOnlyList<StrategyScenarioMark> Marks
    {
        get => _marks;
        set { _marks = value ?? []; InvalidateVisual(); }
    }

    /// <summary>Banner naming the active mode, so synthetic and historical data are never confused.</summary>
    internal string ModeText { get; set; } = "CONSTRUCTION · prix et heures illustratifs";

    internal Guid? SelectedStep { get; private set; }
    internal (Guid StepId, int BarsAgo)? SelectedCandle
    {
        get => _selectedCandle;
        private set
        {
            if (_selectedCandle == value) return;
            _selectedCandle = value;
            SelectedCandleChanged?.Invoke();
        }
    }

    private (Guid StepId, int BarsAgo)? _selectedCandle;

    internal event Action? SelectedCandleChanged;

    /// <summary>First operand of a comparison being built, highlighted until the second one is picked.</summary>
    internal StrategyScenarioPoint? PendingPoint { get; set; }

    /// <summary>Whether a characteristic is being picked for a comparison: anchor points are only drawn then.</summary>
    internal Func<bool> ComparisonPicking { get; set; } = () => false;

    private IReadOnlyCollection<Guid> _selectedElements = [];

    /// <summary>Drawn steps and free objects of the multiple selection (refonte §8), outlined without changing their drawing.</summary>
    internal IReadOnlyCollection<Guid> SelectedElements
    {
        get => _selectedElements;
        set { _selectedElements = value ?? []; InvalidateVisual(); }
    }

    private IReadOnlyList<StrategyScenarioGroupOutline> _groups = [];

    /// <summary>Groups of the construction (refonte §13): a discreet outline and name around their drawn members.</summary>
    internal IReadOnlyList<StrategyScenarioGroupOutline> Groups
    {
        get => _groups;
        set { _groups = value ?? []; InvalidateVisual(); }
    }

    /// <summary>Selection tool: dragging on an empty place draws a selection rectangle instead of moving the view.</summary>
    internal bool RectangleSelection { get; set; }
    internal Guid? DrawingOwner { get; set; }
    internal StrategyScenarioObject? DraftShape { get; set; }
    internal bool DrawingLine { get; set; }
    internal event Action<int, decimal, bool>? DrawingPointPicked;
    private (Guid Owner, int Bar)? _drawingStart;

    private int? DrawingBar(Guid owner, Point point)
    {
        if (_scenario?.Step(owner) is not { HasCandles: true } step) return null;
        var candle = step.Candles.MinBy(c => Math.Abs(CandleBox(c).Center - point.X))!;
        var box = CandleBox(candle);
        return Math.Abs(box.Center - point.X) <= Math.Max(8, box.Body / 2 + 3) ? candle.BarsAgo : null;
    }

    private Point? _rectangleStart;
    private Point _rectangleEnd;

    // ───────────── events ─────────────

    internal event Action<Guid?>? StepSelected;
    internal event Action<Guid>? StepEditRequested;
    internal event Action<Guid>? StepMenuRequested;
    internal event Action<Guid, int>? CandleMenuRequested;

    /// <summary>The temporal indication of a candle was clicked (step, candle): the owner opens the candle's settings.</summary>
    internal event Action<Guid, Guid>? TimingClicked;

    /// <summary>Left click on a candle (step, candle); true when the host was waiting for one (reference of a temporal relation).</summary>
    internal Func<Guid, Guid, bool>? CandlePicking;

    /// <summary>Left click on a drawing (step, drawing); true when the host opened its configuration.</summary>
    internal Func<Guid, Guid, bool>? DrawingClicked;
    /// <summary>Right click on a drawing, with the level under the pointer if any; true when the host opened its menu.</summary>
    internal Func<Guid, Guid, StrategyScenarioPoint?, IReadOnlyList<string>, bool>? DrawingMenuRequested;

    /// <summary>A step was dragged: new illustrative start (aligned on its timeframe) and translation delta.</summary>
    internal event Action<Guid, long, decimal>? StepMoved;

    /// <summary>A characteristic was clicked: the point and every name sharing its position.</summary>
    internal event Action<StrategyScenarioPoint, IReadOnlyList<string>>? CharacteristicPicked;

    /// <summary>A drawn comparison (its badge or its link) was clicked: the owner edits or deletes it.</summary>
    internal event Action<StrategyScenarioLink>? LinkMenuRequested;

    /// <summary>A level of the trigger (Entry, SL or TP) was dragged to a new illustrative price.</summary>
    internal event Action<string, decimal>? TradeLevelMoved;

    /// <summary>Double click on an empty place: illustrative instant and price where a new step may start.</summary>
    internal event Action<long, decimal>? EmptyDoubleClicked;

    /// <summary>Right click on a place without step, candle or comparison: illustrative instant and price.</summary>
    internal event Action<long, decimal>? EmptyMenuRequested;

    /// <summary>Right click on the trigger's RR zone or on one of its levels.</summary>
    internal event Action? TradeMenuRequested;

    /// <summary>A step or a free object was clicked (its candles, header or zone); true with Ctrl (additive).</summary>
    internal event Action<Guid, bool>? ElementClicked;

    internal event Action<IReadOnlyList<StrategyElementRef>, bool, bool>? ComponentsSelected;
    internal IReadOnlySet<StrategyElementRef> SelectedComponents { get; set; } = new HashSet<StrategyElementRef>();


    // ───────────── selection and camera commands ─────────────

    internal void SelectStep(Guid? stepId, bool notify = false)
    {
        if (SelectedStep == stepId) return;
        SelectedStep = stepId;
        if (SelectedCandle is { } candle && candle.StepId != stepId) SelectedCandle = null;
        InvalidateVisual();
        if (notify) StepSelected?.Invoke(stepId);
    }

    internal void SelectCandle(Guid stepId, int? barsAgo)
    {
        SelectedCandle = barsAgo is int bar ? (stepId, bar) : null;
        SelectStep(stepId, true);
        InvalidateVisual();
    }

    internal Rect Plot => new(PriceAxisWidth, HeaderHeight, Math.Max(1, Bounds.Width - PriceAxisWidth),
        Math.Max(1, Bounds.Height - HeaderHeight - AxisHeight));

    /// <summary>Shows the whole strategy, its candles, objects and trigger.</summary>
    internal void FitAll()
    {
        if (_scenario == null) return;
        long end = Math.Max(_scenario.End, _trade?.EndNanoseconds ?? 0);
        Fit(_scenario.Start, end, Prices(null));
    }

    /// <summary>Centres the chosen step (or the selection) without changing any data.</summary>
    internal void FitStep(Guid stepId)
    {
        if (_scenario?.Step(stepId) is not { } step) return;
        Fit(step.StartNanoseconds, step.EndNanoseconds, Prices(step));
    }

    /// <summary>Frame the explicit selection, falling back to the current editing target.</summary>
    internal void FitSelection()
    {
        if (_scenario == null) return;
        if (SelectedComponents.Count > 0 || SelectedElements.Count > 0)
        {
            var area = EntryBounds(SelectedElements);
            foreach (var (element, frame) in ComponentBounds())
                if (SelectedComponents.Contains(element)) area = area?.Union(frame) ?? frame;
            if (area is { } box)
            {
                Fit(TimeAt(box.Left), TimeAt(box.Right), (PriceAt(box.Bottom), PriceAt(box.Top)));
                return;
            }
        }
        if (SelectedCandle is { } selected && _scenario?.Step(selected.StepId)?.Candle(selected.BarsAgo) is { } candle)
            Fit(candle.OpenNanoseconds - candle.DurationNanoseconds * 2, candle.EndNanoseconds + candle.DurationNanoseconds * 2,
                (candle.Candle.Low, candle.Candle.High));
        else if (SelectedStep is Guid step) FitStep(step);
    }

    /// <summary>Shows the candles and objects read by a comparison.</summary>
    internal void FitLink(StrategyScenarioLink link)
    {
        if (_scenario == null) return;
        var points = new[] { link.Left, link.Right }.OfType<StrategyScenarioPoint>().ToArray();
        var candles = points.Select(p => _scenario.Step(p.StepId)?.Candle(p.BarsAgo)).OfType<StrategyScenarioCandle>().ToArray();
        var steps = candles.Length == 0 ? _scenario.Step(link.OwnerStepId)?.Candles.ToArray() ?? [] : candles;
        if (steps.Length == 0) return;
        var prices = steps.SelectMany(c => new[] { c.Candle.Low, c.Candle.High })
            .Concat(new[] { link.LeftValue, link.RightValue }.Where(_ => points.Any(p => p.Annotation.Kind == PatternAnnotationKind.Level)).OfType<decimal>()).ToArray();
        Fit(steps.Min(c => c.OpenNanoseconds), steps.Max(c => c.EndNanoseconds), (prices.Min(), prices.Max()));
    }

    /// <summary>Shows the trigger and its levels.</summary>
    internal void FitTrade()
    {
        if (_trade is not { } trade || _scenario == null) return;
        var levels = new[] { trade.Entry, trade.StopLoss, trade.TakeProfit }.OfType<decimal>().ToArray();
        if (levels.Length == 0) return;
        var last = _scenario.Steps.LastOrDefault(s => s.HasCandles);
        Fit(last?.StartNanoseconds ?? trade.StartNanoseconds, trade.EndNanoseconds,
            (levels.Append(last?.Low ?? levels.Min()).Min(), levels.Append(last?.High ?? levels.Max()).Max()));
    }

    private (decimal Low, decimal High) Prices(StrategyScenarioStep? only)
    {
        var (low, high) = only is { HasCandles: true } step ? (step.Low, step.High) : _scenario!.PriceRange();
        if (only == null)
        {
            foreach (var o in _scenario!.Objects)
                foreach (var price in new[] { o.Top, o.Bottom }.OfType<decimal>())
                    (low, high) = (Math.Min(low, price), Math.Max(high, price));
            if (_trade != null)
                foreach (var price in new[] { _trade.Entry, _trade.StopLoss, _trade.TakeProfit }.OfType<decimal>())
                    (low, high) = (Math.Min(low, price), Math.Max(high, price));
        }
        return (low, high);
    }

    private void Fit(long start, long end, (decimal Low, decimal High) prices)
    {
        var plot = Plot;
        double from = _axis.ToUnit(start), to = Math.Max(from + 1, _axis.ToUnit(end));
        double pad = (to - from) * 0.06 + 0.5;
        _unitWidth = plot.Width / (to - from + 2 * pad);
        _viewUnit = from - pad;
        decimal range = Math.Max(1m, prices.High - prices.Low);
        decimal margin = range * 0.12m;
        _priceHeight = plot.Height / (double)(range + 2 * margin);
        _viewTop = prices.High + margin;
        _fitted = true;
        InvalidateVisual();
    }

    /// <summary>
    /// Whether the user changed a candle, as the Pattern Builder marks it (direction other than Both, configured
    /// prices, read by a condition).
    /// </summary>
    internal static bool IsModified(StrategyScenarioCandle candle) => candle.Candle.IsExplicitlyModified;

    /// <summary>Colour of the candle's number: highlighted when the candle was modified.</summary>
    internal static Color CandleLabelColor(StrategyScenarioCandle candle) =>
        IsModified(candle) ? ChartPalette.ModifiedCandleLabel : ChartPalette.Text;

    /// <summary>Another strategy or construction is shown: the next scenario is framed again (« Tout afficher »).</summary>
    internal void RequestFit() => _fitted = false;

    /// <summary>Test surface: moves the camera as a user pan would (time at the left edge, price at the top).</summary>
    internal void Test_SetCamera(long left, decimal top)
    {
        _viewUnit = _axis.ToUnit(left);
        _viewTop = top;
        InvalidateVisual();
    }

    internal void ZoomX(double factor, double? aroundX = null)
    {
        double x = aroundX ?? Plot.Center.X;
        double unit = _viewUnit + (x - Plot.Left) / _unitWidth;
        _unitWidth = Math.Clamp(_unitWidth * factor, 0.02, 4000);
        _viewUnit = unit - (x - Plot.Left) / _unitWidth;
        InvalidateVisual();
    }

    internal void ZoomY(double factor, double? aroundY = null)
    {
        double y = aroundY ?? Plot.Center.Y;
        decimal price = PriceAt(y);
        _priceHeight = Math.Clamp(_priceHeight * factor, 0.0005, 5000);
        _viewTop = price + (decimal)((y - Plot.Top) / _priceHeight);
        InvalidateVisual();
    }

    internal void Pan(double dx, double dy)
    {
        _viewUnit -= dx / _unitWidth;
        _viewTop += (decimal)(dy / _priceHeight);
        InvalidateVisual();
    }

    // ───────────── coordinates ─────────────

    internal double X(long nanoseconds) => Plot.Left + (_axis.ToUnit(nanoseconds) - _viewUnit) * _unitWidth;

    internal long TimeAt(double x) => _axis.ToTime(_viewUnit + (x - Plot.Left) / _unitWidth);

    internal double Y(decimal price) => Plot.Top + (double)(_viewTop - price) * _priceHeight;

    internal decimal PriceAt(double y) => _viewTop - (decimal)((y - Plot.Top) / _priceHeight);

    private (double Left, double Right, double Center, double Body) CandleBox(StrategyScenarioCandle candle)
    {
        double left = X(candle.OpenNanoseconds), right = X(candle.EndNanoseconds);
        double width = Math.Max(1, right - left);
        // Same body-to-wick look as the « Presets mathématiques »: a narrow body in its slot.
        var style = PatternAnnotationStyle.Chart;
        double body = Math.Clamp(width * style.BodyRatio, 3, style.MaxSpacing * style.BodyRatio);
        return (left, right, (left + right) / 2, body);
    }

    private readonly Dictionary<string, double> _headerWidths = [];

    private Rect HeaderRect(StrategyScenarioStep step) =>
        HeaderRects().TryGetValue(step.StepId, out var rect) ? rect : default;

    /// <summary>
    /// Headers in rows: each header takes the first row where it does not cover another one, so a step
    /// containing others (a time zone) and adjacent short steps stay readable. When every row is taken,
    /// the header is pushed right of the last header of the least filled row.
    /// </summary>
    private Dictionary<Guid, Rect> HeaderRects()
    {
        var rects = new Dictionary<Guid, Rect>();
        var rowRight = Enumerable.Repeat(double.NegativeInfinity, HeaderRows).ToArray();
        foreach (var step in _scenario!.Drawn.OrderBy(s => s.StartNanoseconds).ThenBy(s => s.Index))
        {
            double left = X(step.StartNanoseconds), right = X(step.EndNanoseconds);
            var text = Header(step);
            if (!_headerWidths.TryGetValue(text, out double textWidth))
                _headerWidths[text] = textWidth = PatternAnnotationRenderer.Text(text, 11, Colors.White).Width + 14;
            double width = Math.Max(right - left, textWidth);
            int row = Array.FindIndex(rowRight, r => r + 2 <= left);
            if (row < 0)
            {
                row = Array.IndexOf(rowRight, rowRight.Min());
                left = rowRight[row] + 2;
            }
            rowRight[row] = left + width;
            rects[step.StepId] = new Rect(left, 4 + row * HeaderRowHeight, width, HeaderRowHeight - 3);
        }
        return rects;
    }

    private string Header(StrategyScenarioStep step) =>
        (step.Free ? step.Name : $"{step.Index + 1} · {step.Name} · {Timeframes.TimeframeCatalog.Label(step.TimeframeSeconds)}") +
        (step.IllustrativeTimeframe ? "*" : "") + (step.Solver != null ? " ⚠" : "") + (step.Adjustment != null ? " ⇅" : "");

    /// <summary>Point to click to reach a characteristic of a drawn candle, in control coordinates.</summary>
    internal Point CharacteristicPoint(Guid stepId, int barsAgo, string name)
    {
        var step = _scenario!.Step(stepId)!;
        var candle = step.Candle(barsAgo)!;
        var (annotation, _) = _scenario.Characteristics(stepId, barsAgo).First(c => c.Names.Contains(name));
        var box = CandleBox(candle);
        return annotation.Kind == PatternAnnotationKind.Level
            ? new Point(box.Center, Y(annotation.Price))
            : new Point(MeasureX(box, 0), (Y(annotation.Top) + Y(annotation.Bottom)) / 2);
    }

    internal Point HeaderPoint(Guid stepId) => HeaderRect(_scenario!.Step(stepId)!).Center;

    internal Point CandleCenter(Guid stepId, int barsAgo)
    {
        var candle = _scenario!.Step(stepId)!.Candle(barsAgo)!;
        var box = CandleBox(candle);
        return new Point(box.Center, (Y(candle.Candle.Open) + Y(candle.Candle.Close)) / 2);
    }

    private static double MeasureX((double Left, double Right, double Center, double Body) box, int column) =>
        box.Center + box.Body / 2 + 6 + column * 6;

    // ───────────── hit testing ─────────────

    private enum HitKind { Characteristic, Level, Link, Timing, Candle, Header, Zone, Empty }

    private sealed record Hit(HitKind Kind, Guid? StepId = null, int BarsAgo = 0,
        StrategyScenarioPoint? Point = null, IReadOnlyList<string>? Names = null, StrategyScenarioLink? Link = null,
        string? Level = null);

    // Where the badges of the comparisons were drawn last: presentation geometry only, used for hit testing.
    private readonly List<(Rect Box, StrategyScenarioLink Link)> _linkBoxes = [];
    private readonly List<(StrategyElementRef Element, Rect Bounds)> _groupLabels = [];

    // Temporal indications as drawn last, and the candles they may refer to.
    private readonly List<(Rect Box, Guid StepId, CandlePreviewConfiguration Candle, string Text)> _timingBoxes = [];
    private Dictionary<Guid, CandlePreviewConfiguration> _candlesById = [];
    private readonly List<Rect> _candleAreas = [];

    /// <summary>Temporal indication drawn near a candle (text and place), null without constraint.</summary>
    internal (string Text, Rect Box)? TimingLabel(Guid candleId) =>
        _timingBoxes.Where(b => b.Candle.Id == candleId).Select(b => ((string, Rect)?)(b.Text, b.Box)).FirstOrDefault();

    /// <summary>Bodies and wicks as drawn last, in control coordinates.</summary>
    internal IReadOnlyList<Rect> CandleAreas => _candleAreas;

    /// <summary>Badge of a drawn comparison, in control coordinates (tests and keyboard access).</summary>
    internal Rect? LinkBox(Guid conditionId) => _linkBoxes.Where(b => b.Link.ConditionId == conditionId).Select(b => (Rect?)b.Box).FirstOrDefault();

    /// <summary>Point on a level of the trigger (Entry, SL or TP), in control coordinates.</summary>
    internal Point? TradeLevelPoint(string level) => _trade is { IsComplete: true } trade && LevelPrice(trade, level) is decimal price
        ? new Point((X(trade.StartNanoseconds) + X(trade.EndNanoseconds)) / 2, Y(price)) : null;

    /// <summary>Whether a point lies inside the drawn RR zone (between its time bounds and its extreme levels).</summary>
    private bool InTrade(Point p)
    {
        if (_trade is not { IsComplete: true } trade || p.X < X(trade.StartNanoseconds) || p.X > X(trade.EndNanoseconds)) return false;
        var prices = new[] { "SL", "TP", "Entry" }.Select(level => LevelPrice(trade, level)).OfType<decimal>().ToArray();
        if (prices.Length == 0) return false;
        double top = Y(prices.Max()), bottom = Y(prices.Min());
        return p.Y >= top - 4 && p.Y <= bottom + 4;
    }

    private static decimal? LevelPrice(StrategyScenarioTrade trade, string level) => level switch
    {
        "Entry" => trade.Entry,
        "SL" => trade.StopLoss,
        "TP" => trade.TakeProfit,
        _ => null
    };

    /// <summary>Priority: characteristics, trigger levels, comparisons, candles, objects, headers, step zones.</summary>
    private Hit Find(Point p)
    {
        if (_scenario == null) return new(HitKind.Empty);
        if (_trade is { IsComplete: true } trade && p.X >= X(trade.StartNanoseconds) && p.X <= X(trade.EndNanoseconds))
            foreach (var level in new[] { "SL", "TP", "Entry" })
                if (LevelPrice(trade, level) is decimal price && Math.Abs(p.Y - Y(price)) <= 4) return new(HitKind.Level, Level: level);
        foreach (var (box, link) in _linkBoxes)
            if (box.Inflate(2).Contains(p)) return new(HitKind.Link, link.OwnerStepId, Link: link);
        foreach (var (box, stepId, candle, _) in _timingBoxes)
            if (box.Contains(p)) return new(HitKind.Timing, stepId, candle.BarsAgo);
        foreach (var step in _scenario.Drawn)
            foreach (var candle in step.Candles)
            {
                var box = CandleBox(candle);
                if (p.X < box.Left - 2 || p.X > box.Right + 14) continue;
                if (p.Y < Y(candle.Candle.High) - HitRadius - 2 || p.Y > Y(candle.Candle.Low) + HitRadius + 2) continue;
                bool active = SelectedCandle == (step.StepId, candle.BarsAgo) || _hover?.StepId == step.StepId && _hover.BarsAgo == candle.BarsAgo;
                if (active || View.Detailed)
                {
                    var characteristics = _scenario.Characteristics(step.StepId, candle.BarsAgo);
                    var columns = PatternAnnotationRenderer.Columns(characteristics.Select(c => c.Annotation));
                    Hit? best = null;
                    double bestDistance = double.MaxValue;
                    foreach (var (annotation, names) in characteristics)
                    {
                        double d;
                        if (annotation.Kind == PatternAnnotationKind.Level)
                            d = Distance(p, new Point(box.Center, Y(annotation.Price)));
                        else
                        {
                            double mx = MeasureX(box, columns.GetValueOrDefault(annotation));
                            d = p.Y >= Y(annotation.Top) - 3 && p.Y <= Y(annotation.Bottom) + 3 ? Math.Abs(p.X - mx) + 0.5 : double.MaxValue;
                        }
                        if (d <= HitRadius && d < bestDistance)
                        {
                            bestDistance = d;
                            best = new(HitKind.Characteristic, step.StepId, candle.BarsAgo,
                                Point: new(step.StepId, candle.BarsAgo, annotation), Names: names);
                        }
                    }
                    if (best != null) return best;
                }
                if (p.X >= box.Center - box.Body / 2 - 3 && p.X <= box.Center + box.Body / 2 + 3)
                    return new(HitKind.Candle, step.StepId, candle.BarsAgo);
            }
        foreach (var o in _scenario.Objects)
            foreach (var (field, price) in new[] { (StrategyObjectField.Top, o.Top), (StrategyObjectField.Bottom, o.IsLine ? null : o.Bottom) })
            {
                if (price is not decimal level) continue;
                if (Math.Abs(p.Y - Y(level)) > 4 || p.X < X(o.Start) - 2 || p.X > X(o.End) + 2) continue;
                var annotation = new PatternAnnotation(PatternAnnotationKind.Level, 0, level, level, $"{o.Label}.{field}");
                return new(HitKind.Characteristic, o.StepId, 0, Point: new(o.StepId, 0, annotation, o.DrawingId),
                    Names: [field.ToString()]);
            }
        var headers = HeaderRects();
        foreach (var step in _scenario.Drawn.Reverse())
            if (headers[step.StepId].Contains(p)) return new(HitKind.Header, step.StepId);
        foreach (var step in _scenario.Drawn.Reverse())
            if (p.X >= X(step.StartNanoseconds) && p.X <= X(step.EndNanoseconds) && p.Y >= Plot.Top && p.Y <= Plot.Bottom)
                return new(HitKind.Zone, step.StepId);
        return new(HitKind.Empty);
    }

    /// <summary>The drawing under the pointer: one of its levels, else its surface where nothing else is hit.</summary>
    private (Guid Step, Guid Drawing)? DrawingAt(Point p, Hit hit)
    {
        if (hit.Point is { DrawingId: Guid level } point) return (point.StepId, level);
        if (_scenario == null || hit.Kind is not (HitKind.Zone or HitKind.Empty) || !Plot.Contains(p) || InTrade(p)) return null;
        // The smallest one wins, so that a drawing nested inside another stays reachable.
        var shape = _scenario.Objects
            .Select(o => (Object: o, Bounds: DrawingBounds(o, Plot, default).Inflate(4)))
            .Where(o => o.Bounds.Contains(p))
            .OrderBy(o => o.Bounds.Width * o.Bounds.Height)
            .Select(o => o.Object).FirstOrDefault();
        return shape == null ? null : (shape.StepId, shape.DrawingId);
    }

    private static double Distance(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // ───────────── rendering ─────────────

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(ChartPalette.Background), bounds);
        if (_scenario == null)
        {
            Text(context, "Aucune stratégie.", new Point(12, HeaderHeight + 8), ChartPalette.Text, 12);
            return;
        }
        if (!_fitted && Bounds.Width > 0) FitAll();
        var plot = Plot;
        _labels.Clear();
        _timingBoxes.Clear();
        _candleAreas.Clear();
        _candlesById = _scenario.Drawn.SelectMany(s => s.Candles).Select(c => c.Candle).DistinctBy(c => c.Id).ToDictionary(c => c.Id);
        var banner = PatternAnnotationRenderer.Text(ModeText + (View.TimeAxis == StrategyTimeAxisMode.Compressed ? " · temps compressé" : ""),
            10, ChartPalette.Text);
        var bannerBox = new Rect(plot.Left + 6, plot.Bottom - banner.Height - 3, banner.Width, banner.Height);
        using (context.PushClip(plot))
        {
            if (View.Grid) Grid(context, plot);
            Zones(context, plot);
            Objects(context, plot);
            foreach (var step in _scenario.Drawn) Candles(context, step);
            Outlines(context);
            Links(context);
            Characteristics(context);
            TradeLevels(context, plot);
            Simulation(context, plot);
            // Texts last, above every drawing, and never on top of each other.
            PlaceLabels(context, plot, [bannerBox]);
            if (SelectedComponents.Count > 0)
            {
                var pen = new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent), 1.5, new DashStyle([3, 2], 0));
                foreach (var (element, frame) in ComponentBounds())
                    if (SelectedComponents.Contains(element)) context.DrawRectangle(null, pen, frame.Inflate(3), 2, 2);
            }
        }
        Axes(context, plot);
        using (context.PushClip(new Rect(plot.Left, 0, plot.Width, HeaderHeight))) Headers(context);
        context.DrawText(banner, bannerBox.TopLeft);
    }

    // ───────────── labels ─────────────

    /// <param name="Priority">Lower first: placed closest to its anchor.</param>
    /// <param name="Movable">False: the label is dropped rather than moved when its place is taken (candle names).</param>
    /// <param name="Above">The label only moves up, and never over a candle (temporal indications).</param>
    private sealed record LabelRequest(int Priority, Rect Preferred, Point? Anchor, Action<DrawingContext, Rect> Draw,
        bool Movable = true, Action<Rect>? Placed = null, bool Above = false);

    private readonly List<LabelRequest> _labels = [];

    private const int PriorityTiming = 0, PriorityTrade = 1, PriorityMark = 2, PriorityLink = 3, PriorityText = 4, PriorityCandle = 5, PriorityHover = 6;

    private void Label(int priority, Rect preferred, Point? anchor, Action<DrawingContext, Rect> draw, bool movable = true,
        Action<Rect>? placed = null, bool above = false) => _labels.Add(new(priority, preferred, anchor, draw, movable, placed, above));

    /// <summary>Text in a rounded box (or plain when <paramref name="background"/> is null), placed without overlap.</summary>
    private void TextLabel(int priority, string text, Point at, Color foreground, Color? background, double size = 10,
        Point? anchor = null, double maxWidth = 0, bool movable = true, Action<Rect>? placed = null, bool above = false)
    {
        var formatted = PatternAnnotationRenderer.Text(text, size, foreground);
        if (maxWidth > 0)
        {
            formatted.MaxTextWidth = maxWidth;
            formatted.MaxLineCount = 2;
            formatted.Trimming = TextTrimming.CharacterEllipsis;
        }
        double pad = background == null ? 0 : 4;
        var box = new Rect(at.X, at.Y, formatted.Width + 2 * pad, formatted.Height + (background == null ? 0 : 2));
        Label(priority, box, anchor, (context, rect) =>
        {
            if (background is Color color) context.DrawRectangle(new SolidColorBrush(color, 0.92), null, rect, 3, 3);
            else context.DrawRectangle(new SolidColorBrush(ChartPalette.Background, 0.7), null, rect.Inflate(1), 2, 2);
            context.DrawText(formatted, new Point(rect.X + pad, rect.Y + (background == null ? 0 : 1)));
        }, movable, placed, above);
    }

    /// <summary>
    /// Greedy placement: each label, by priority, takes the first free place among its preferred box shifted
    /// down and up by its own height, then beside it; a moved label keeps a thin line to its anchor.
    /// </summary>
    private void PlaceLabels(DrawingContext context, Rect plot, IEnumerable<Rect> reserved)
    {
        var taken = new List<Rect>(reserved);
        var area = plot.Deflate(2);
        foreach (var label in _labels.OrderBy(l => l.Priority).ToArray())
        {
            Rect? found = null;
            foreach (var candidate in label.Above ? Rising(label.Preferred, area) : Candidates(label.Preferred, label.Movable))
            {
                var rect = Inside(candidate, area);
                if (taken.Any(t => t.Inflate(1).Intersects(rect)) || label.Above && _candleAreas.Any(c => c.Intersects(rect))) continue;
                found = rect;
                break;
            }
            if (found is not Rect place)
            {
                if (!label.Movable) continue;
                place = Inside(label.Preferred, area); // Nowhere free: keep its own place.
            }
            taken.Add(place);
            if (label.Anchor is Point anchor && Distance(place.Center, label.Preferred.Center) > 2)
            {
                var edge = new Point(Math.Clamp(anchor.X, place.Left, place.Right), Math.Clamp(anchor.Y, place.Top, place.Bottom));
                context.DrawLine(new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent, 0.55), 1), anchor, edge);
            }
            label.Draw(context, place);
            label.Placed?.Invoke(place);
        }
    }

    private static IEnumerable<Rect> Rising(Rect preferred, Rect area)
    {
        for (var rect = preferred; ; rect = rect.Translate(new Vector(0, -4)))
        {
            yield return rect;
            if (rect.Top <= area.Top) yield break;
        }
    }

    private static IEnumerable<Rect> Candidates(Rect preferred, bool movable)
    {
        yield return preferred;
        if (!movable) yield break;
        double step = preferred.Height + 3;
        foreach (double dx in new[] { 0, preferred.Width + 6 })
            for (int k = 1; k <= 10; k++)
            {
                if (dx > 0 && k == 1) yield return preferred.Translate(new Vector(dx, 0));
                yield return preferred.Translate(new Vector(dx, k * step));
                yield return preferred.Translate(new Vector(dx, -k * step));
            }
    }

    private static Rect Inside(Rect rect, Rect area) => new(
        Math.Clamp(rect.X, area.Left, Math.Max(area.Left, area.Right - rect.Width)),
        Math.Clamp(rect.Y, area.Top, Math.Max(area.Top, area.Bottom - rect.Height)), rect.Width, rect.Height);

    private void Grid(DrawingContext context, Rect plot)
    {
        var pen = new Pen(new SolidColorBrush(ChartPalette.Surface), 1);
        foreach (var price in PriceTicks(plot)) context.DrawLine(pen, new Point(plot.Left, Y(price)), new Point(plot.Right, Y(price)));
    }

    private IEnumerable<decimal> PriceTicks(Rect plot)
    {
        decimal top = PriceAt(plot.Top), bottom = PriceAt(plot.Bottom);
        decimal range = Math.Max(0.0001m, top - bottom);
        decimal raw = range / 6;
        decimal magnitude = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)raw)));
        decimal step = new[] { 1m, 2m, 2.5m, 5m, 10m }.Select(f => f * magnitude).First(s => s >= raw);
        for (decimal price = Math.Ceiling(bottom / step) * step; price <= top; price += step) yield return price;
    }

    private void Axes(DrawingContext context, Rect plot)
    {
        var surface = new SolidColorBrush(ChartPalette.Surface);
        context.FillRectangle(new SolidColorBrush(ChartPalette.Background), new Rect(0, 0, PriceAxisWidth, Bounds.Height));
        context.DrawLine(new Pen(surface, 1), new Point(plot.Left, plot.Top), new Point(plot.Left, plot.Bottom));
        foreach (var price in PriceTicks(plot))
        {
            var label = PatternAnnotationRenderer.Text(price.ToString("0.##", CultureInfo.InvariantCulture), 10, ChartPalette.Text);
            context.DrawText(label, new Point(plot.Left - 6 - label.Width, Y(price) - label.Height / 2));
        }
        context.DrawLine(new Pen(surface, 1), new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));
        double lastX = double.MinValue;
        foreach (var (time, x) in TimeTicks(plot))
        {
            var (local, _) = StrategyTime.ToLocal(time, StrategyTime.NewYork);
            var label = PatternAnnotationRenderer.Text(local.ToString("HH:mm", CultureInfo.InvariantCulture), 10, ChartPalette.Text);
            if (x - label.Width / 2 < Math.Max(lastX + 6, plot.Left + 2)) continue;
            context.DrawText(label, new Point(x - label.Width / 2, plot.Bottom + 4));
            lastX = x + label.Width / 2;
        }
        var zone = PatternAnnotationRenderer.Text("NY", 9, ChartPalette.Text);
        context.DrawText(zone, new Point(plot.Left - 6 - zone.Width, plot.Bottom + 5));
    }

    private IEnumerable<(long Time, double X)> TimeTicks(Rect plot)
    {
        long start = TimeAt(plot.Left), end = TimeAt(plot.Right);
        long minute = 60_000_000_000L;
        long span = Math.Max(minute, end - start);
        long step = new[] { 1L, 5, 15, 30, 60, 120, 240, 720, 1440 }.Select(m => m * minute).FirstOrDefault(s => span / s <= 10, 1440 * minute);
        for (long t = (start / step + 1) * step; t <= end; t += step) yield return (t, X(t));
    }

    private void Zones(DrawingContext context, Rect plot)
    {
        var accent = ChartPalette.Accent;
        foreach (var step in _scenario!.Drawn)
        {
            double left = X(step.StartNanoseconds) + Offset(step).X, right = X(step.EndNanoseconds) + Offset(step).X;
            var zone = new Rect(left, plot.Top, Math.Max(1, right - left), plot.Height);
            bool selected = step.StepId == SelectedStep;
            if (step.Kind == StrategyScenarioStepKind.Time)
            {
                context.FillRectangle(new SolidColorBrush(ChartPalette.AnnotationAccent, selected ? 0.10 : 0.05), zone);
                if (step.Window != null)
                    TextLabel(PriorityText, step.Window, new Point(left + 4, plot.Top + 4), ChartPalette.Text, null);
            }
            else if (selected) context.FillRectangle(new SolidColorBrush(accent, 0.08), zone);
            var pen = new Pen(new SolidColorBrush(selected ? ChartPalette.AnnotationAccent : ChartPalette.Surface, selected ? 0.9 : 1), 1,
                new DashStyle([3, 3], 0));
            context.DrawLine(pen, new Point(left, plot.Top), new Point(left, plot.Bottom));
            context.DrawLine(pen, new Point(right, plot.Top), new Point(right, plot.Bottom));
        }
    }

    /// <summary>Screen bounds of a drawn candle, wicks included.</summary>
    private Rect CandleBounds(StrategyScenarioCandle candle)
    {
        var box = CandleBox(candle);
        return new Rect(box.Left, Y(candle.Candle.High), Math.Max(2, box.Right - box.Left), Math.Max(2, Y(candle.Candle.Low) - Y(candle.Candle.High)));
    }

    // Click, marquee and highlighting use the same geometry and stable identities.
    internal IEnumerable<(StrategyElementRef Element, Rect Bounds)> ComponentBounds()
    {
        if (_scenario == null) yield break;
        foreach (var (box, link) in _linkBoxes)
            yield return (StrategyElementRef.Comparison(link.ConditionId, link.OwnerStepId), box);
        foreach (var label in _groupLabels) yield return label;
        foreach (var step in _scenario.Drawn)
        {
            bool single = step.Free && step.Candles.Length == 1 && !_scenario.Objects.Any(o => o.StepId == step.StepId)
                && !_groups.Any(g => g.Members.Contains(step.StepId));
            foreach (var candle in step.Candles)
            {
                var box = CandleBox(candle);
                var bounds = CandleBounds(candle);
                var element = single ? StrategyElementRef.Candles(step.StepId) : StrategyElementRef.Candle(candle.Candle.Id, step.StepId);
                yield return (element, new Rect(box.Center - box.Body / 2, bounds.Top, box.Body, bounds.Height).Translate(Offset(step)));
            }
        }
        foreach (var shape in _scenario.Objects)
        {
            var bounds = DrawingBounds(shape, Plot, default);
            yield return (new(StrategyElementKind.Drawing, shape.DrawingId, shape.StepId), bounds.Inflate(1));
        }
        if (_trade is { IsComplete: true } trade)
        {
            var prices = new[] { trade.Entry, trade.StopLoss, trade.TakeProfit }.OfType<decimal>().ToArray();
            yield return (StrategyElementRef.Position, new Rect(new Point(X(trade.StartNanoseconds), Y(prices.Max())),
                new Point(X(trade.EndNanoseconds), Y(prices.Min()))).Normalize());
        }
    }

    /// <summary>Bounds of the candles of drawn entries, with the move being dragged.</summary>
    private Rect? EntryBounds(IEnumerable<Guid> entries)
    {
        Rect? union = null;
        foreach (var id in entries)
            if (_scenario!.Step(id) is { HasCandles: true } step)
                foreach (var candle in step.Candles)
                {
                    var box = CandleBounds(candle).Translate(Offset(step));
                    union = union is { } u ? u.Union(box) : box;
                }
        return union;
    }

    /// <summary>
    /// Selection outlines and group outlines with their names: discreet dashed frames around the candles, never
    /// panels that would hide them; the selection rectangle being drawn.
    /// </summary>
    private void Outlines(DrawingContext context)
    {
        _groupLabels.Clear();
        foreach (var group in _groups)
        {
            if (EntryBounds(group.Members) is not { } box) continue;
            var frame = box.Inflate(group.Kind == StrategyGroupKind.Strategy ? 16 : 10);
            // Theme colours only; never Positive/Negative, which mean gain/loss and direction on this chart.
            var color = group.Kind == StrategyGroupKind.Strategy ? ChartPalette.Text : ChartPalette.AnnotationAccent;
            context.DrawRectangle(null, new Pen(new SolidColorBrush(color, group.Selected ? 0.95 : 0.55), group.Selected ? 1.6 : 1,
                new DashStyle([5, 3], 0)), frame, 4, 4);
            var label = PatternAnnotationRenderer.Text(group.Name, 10, color);
            var origin = new Point(frame.Left + 4, frame.Top - label.Height - 1);
            _groupLabels.Add((StrategyElementRef.Group(group.GroupId), new Rect(origin, new Size(label.Width, label.Height))));
            context.DrawText(label, origin);
        }
        foreach (var id in _selectedElements)
            if (EntryBounds([id]) is { } box)
                context.DrawRectangle(null, new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent, 0.9), 1, new DashStyle([2, 2], 0)),
                    box.Inflate(5), 2, 2);
        if (_rectangleStart is { } start)
        {
            var pen = new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent, 0.8), 1, new DashStyle([3, 2], 0));
            if (DrawingLine && _drawingStart != null)
            {
                context.DrawLine(pen, start, new Point(_rectangleEnd.X, start.Y));
                return;
            }
            var area = new Rect(start, _rectangleEnd).Normalize();
            context.DrawRectangle(new SolidColorBrush(ChartPalette.AnnotationAccent, 0.08), pen, area);
        }
    }

    private Vector Offset(StrategyScenarioStep step) =>
        _dragging && _pressHit is { Kind: HitKind.Header or HitKind.Zone } hit && hit.StepId == step.StepId ? _dragOffset : default;

    private void Candles(DrawingContext context, StrategyScenarioStep step)
    {
        var offset = Offset(step);
        foreach (var candle in step.Candles)
        {
            var c = candle.Candle;
            var box = CandleBox(candle);
            double dy = offset.Y;
            double top = Y(Math.Max(c.Open, c.Close)) + dy, bottom = Y(Math.Min(c.Open, c.Close)) + dy;
            double x = box.Center + offset.X;
            var body = new Rect(x - box.Body / 2, top, box.Body, bottom - top);
            PatternAnnotationRenderer.DrawCandle(context, PatternAnnotationRenderer.DirectionColor(c.Direction), x, Y(c.High) + dy,
                Y(c.Low) + dy, body);
            _candleAreas.Add(new Rect(body.Left, Y(c.High) + dy, body.Width, Math.Max(1, Y(c.Low) - Y(c.High))));
            if (CandleTimingRules.Label(c, _candlesById.GetValueOrDefault) is { Length: > 0 } timing && x >= Plot.Left && x <= Plot.Right)
            {
                var text = PatternAnnotationRenderer.Text(timing, 10, ChartPalette.Text);
                var high = new Point(x, Y(c.High) + dy);
                TextLabel(PriorityTiming, timing, new Point(x - text.Width / 2 - 4, high.Y - text.Height - 8), ChartPalette.Text, ChartPalette.Surface,
                    anchor: high, placed: place => _timingBoxes.Add((place, step.StepId, c, timing)), above: true);
            }
            if (SelectedCandle == (step.StepId, candle.BarsAgo))
                context.DrawRectangle(null, new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent), 1, new DashStyle([2, 2], 0)),
                    new Rect(box.Left + offset.X, Y(c.High) + dy - 4, Math.Max(4, box.Right - box.Left), Y(c.Low) - Y(c.High) + 8));
            if (View.Detailed && _unitWidth * (_axis.ToUnit(candle.EndNanoseconds) - _axis.ToUnit(candle.OpenNanoseconds)) > 18)
            {
                string label = candle.BarsAgo == 0 ? "N" : $"N-{candle.BarsAgo}";
                var color = CandleLabelColor(candle);
                var size = PatternAnnotationRenderer.Text(label, 9, color);
                TextLabel(PriorityCandle, label, new Point(x - size.Width / 2, Plot.Bottom - size.Height - 2), color, null, 9,
                    movable: false);
            }
        }
    }

    private Rect DrawingBounds(StrategyScenarioObject shape, Rect plot, Vector offset)
    {
        double margin = (double)shape.Style.Thickness + 2;
        double left = shape.ExtendedStart is long start ? X(start) + offset.X : plot.Left - margin;
        double right = shape.ExtendedEnd is long end ? X(end) + offset.X : plot.Right + margin;
        double top = shape.Top is decimal high ? Y(high) + offset.Y : plot.Top - margin;
        double bottom = shape.Bottom is decimal low ? Y(low) + offset.Y : plot.Bottom + margin;
        return new Rect(new Point(left, top), new Point(right, shape.IsLine ? top : bottom)).Normalize();
    }

    private void Objects(DrawingContext context, Rect plot)
    {
        IEnumerable<StrategyScenarioObject> drawings = _scenario!.Objects;
        if (DraftShape is { } draft)
            drawings = drawings.Where(o => o.StepId != draft.StepId || o.DrawingId != draft.DrawingId).Append(draft);
        foreach (var o in drawings)
        {
            var offset = _scenario.Step(o.StepId) is { } owner ? Offset(owner) : default;
            var stroke = Parse(o.Style.Border, o.Style.BorderOpacity / 100.0);
            var rect = DrawingBounds(o, plot, offset);
            var dash = o.Style.Stroke switch
            {
                StrokePattern.Dashed => DashStyle.Dash,
                StrokePattern.Dotted => DashStyle.Dot,
                _ => null
            };
            var pen = new Pen(new SolidColorBrush(stroke.Color, stroke.Opacity), (double)o.Style.Thickness, dash);
            if (o.IsLine)
            {
                context.DrawLine(pen, rect.TopLeft, rect.TopRight);
            }
            else
            {
                var fill = Parse(o.Style.Fill, o.Style.FillOpacity / 100.0);
                if (o.Style.ShowFill) context.FillRectangle(new SolidColorBrush(fill.Color, fill.Opacity), rect);
                if (o.Style.ShowBorder) context.DrawRectangle(null, pen, rect);
            }
            if (View.Detailed) TextLabel(PriorityText, o.Label, new Point(rect.Left + 3, rect.Top - 14), ChartPalette.Text, null, 9, new Point(rect.Left + 3, rect.Top));
        }
    }

    private static (Color Color, double Opacity) Parse(string hex, double opacity) =>
        (Color.TryParse(hex, out var color) ? color : ChartPalette.AnnotationAccent, Math.Clamp(opacity, 0, 1));

    private Point? PointPosition(StrategyScenarioPoint point)
    {
        if (point.DrawingId is Guid drawing)
        {
            var shape = _scenario!.Objects.FirstOrDefault(o => o.DrawingId == drawing && o.StepId == point.StepId);
            return shape == null ? null : new Point(X(shape.End), Y(point.Annotation.Price));
        }
        var candle = _scenario!.Step(point.StepId)?.Candle(point.BarsAgo);
        if (candle == null) return null;
        var box = CandleBox(candle);
        return point.Annotation.Kind == PatternAnnotationKind.Level
            ? new Point(box.Center, Y(point.Annotation.Price))
            : new Point(MeasureX(box, 0), (Y(point.Annotation.Top) + Y(point.Annotation.Bottom)) / 2);
    }

    private void DrawMeasure(DrawingContext context, StrategyScenarioPoint point, double opacity)
    {
        var candle = _scenario!.Step(point.StepId)?.Candle(point.BarsAgo);
        if (candle == null) return;
        var box = CandleBox(candle);
        double x = MeasureX(box, 0), top = Y(point.Annotation.Top), bottom = Y(point.Annotation.Bottom);
        var accent = new SolidColorBrush(ChartPalette.AnnotationAccent, opacity);
        var dashed = new Pen(accent, 1.4, new DashStyle([3, 3], 0));
        context.DrawLine(dashed, new Point(box.Center - box.Body / 2, top), new Point(x + 3, top));
        context.DrawLine(dashed, new Point(box.Center - box.Body / 2, bottom), new Point(x + 3, bottom));
        var solid = new Pen(accent, 1.6);
        context.DrawLine(solid, new Point(x, top), new Point(x, bottom));
        context.DrawLine(solid, new Point(x - 3, top), new Point(x + 3, top));
        context.DrawLine(solid, new Point(x - 3, bottom), new Point(x + 3, bottom));
    }

    private bool Shown(StrategyScenarioLink link) => View.Comparisons switch
    {
        StrategyComparisonFilter.None => false,
        StrategyComparisonFilter.SelectedStep => link.OwnerStepId == SelectedStep,
        StrategyComparisonFilter.SelectedCandle => SelectedCandle is { } c &&
            new[] { link.Left, link.Right }.Any(p => p != null && p.DrawingId == null && p.StepId == c.StepId && p.BarsAgo == c.BarsAgo),
        _ => true
    };

    private void Links(DrawingContext context)
    {
        _linkBoxes.Clear();
        foreach (var link in _scenario!.Links)
        {
            if (!Shown(link)) continue;
            if (!link.IsDrawable) continue;
            double opacity = link.Invalidation ? 0.6 : 1;
            var pen = new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent, opacity), 1.4, new DashStyle([4, 3], 0));
            var points = new[] { link.Left, link.Right }.OfType<StrategyScenarioPoint>().ToArray();
            var positions = points.Select(PointPosition).OfType<Point>().ToArray();
            foreach (var point in points.Where(p => p.Annotation.Kind == PatternAnnotationKind.Measure)) DrawMeasure(context, point, opacity);
            if (positions.Length == 2)
            {
                // Horizontal dashed projections to a common column, then the comparison between both levels.
                double x = Math.Max(positions[0].X, positions[1].X) + 10;
                context.DrawLine(pen, positions[0], new Point(x, positions[0].Y));
                context.DrawLine(pen, positions[1], new Point(x, positions[1].Y));
                context.DrawLine(new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent, opacity), 1.4), new Point(x, positions[0].Y), new Point(x, positions[1].Y));
                Badge(context, link, new Point(x + 4, (positions[0].Y + positions[1].Y) / 2));
            }
            else if (positions.Length == 1) Badge(context, link, positions[0] + new Vector(10, -8));
            foreach (var position in positions) PatternAnnotationRenderer.DrawPoint(context, position, 4, true, opacity);
        }
    }

    private void Badge(DrawingContext context, StrategyScenarioLink link, Point anchor)
    {
        string state = link.Holds switch { true => "✓", false => "✗", _ => "?" };
        string text = View.Detailed ? $"{state} {link.Text}" : $"{state} {link.Comparison.Operator}";
        if (link.Invalidation) text = "⊘ " + text;
        var size = PatternAnnotationRenderer.Text(text, 10, ChartPalette.OnAccent);
        size.MaxTextWidth = 320;
        size.MaxLineCount = 2;
        var background = link.Holds == false ? ChartPalette.Negative : ChartPalette.Accent;
        TextLabel(PriorityLink, text, new Point(anchor.X, anchor.Y - (size.Height + 2) / 2), ChartPalette.OnAccent, background,
            anchor: new Point(anchor.X - 4, anchor.Y), maxWidth: 320, placed: box => _linkBoxes.Add((box, link)));
    }

    private void Characteristics(DrawingContext context)
    {
        // Outside comparisons, hovering or selecting shows no anchor point; placing a drawing still needs them.
        bool picking = ComparisonPicking();
        if (!picking && DrawingOwner == null) return;
        var shown = new List<(Guid Step, int Bar)>();
        if (DrawingOwner is Guid owner && _scenario?.Step(owner) is { } target)
            shown.AddRange(target.Candles.Select(c => (owner, c.BarsAgo)));
        if (_hover is { StepId: Guid hs, Kind: HitKind.Candle or HitKind.Characteristic } h && h.Point?.DrawingId == null) shown.Add((hs, h.BarsAgo));
        if (SelectedCandle is { } selected) shown.Add(selected);
        foreach (var (stepId, bar) in shown.Distinct())
        {
            var candle = _scenario!.Step(stepId)?.Candle(bar);
            if (candle == null) continue;
            var box = CandleBox(candle);
            var characteristics = _scenario.Characteristics(stepId, bar);
            var columns = PatternAnnotationRenderer.Columns(characteristics.Select(c => c.Annotation));
            foreach (var (annotation, _) in characteristics)
            {
                if (annotation.Kind == PatternAnnotationKind.Level)
                    PatternAnnotationRenderer.DrawPoint(context, new Point(box.Center, Y(annotation.Price)), 3.4, false, 0.85);
                else
                {
                    double x = MeasureX(box, columns.GetValueOrDefault(annotation));
                    var pen = new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent, 0.45), 1.2);
                    context.DrawLine(pen, new Point(x, Y(annotation.Top) + 1), new Point(x, Y(annotation.Bottom) - 1));
                }
            }
        }
        foreach (var point in new[] { _hover?.Point, PendingPoint }.OfType<StrategyScenarioPoint>())
        {
            if (PointPosition(point) is not { } position) continue;
            if (point.Annotation.Kind == PatternAnnotationKind.Measure) DrawMeasure(context, point, 1);
            else
            {
                var dashed = new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent, 0.9), 1.4, new DashStyle([4, 3], 0));
                context.DrawLine(dashed, new Point(position.X - 24, position.Y), new Point(position.X + 24, position.Y));
            }
            PatternAnnotationRenderer.DrawPoint(context, position, 4.5);
            string label = point == PendingPoint ? "① " + point.Annotation.Label : string.Join(" · ", _hover?.Names ?? [point.Annotation.Label]);
            var size = PatternAnnotationRenderer.Text(label, 10, ChartPalette.OnAccent);
            TextLabel(PriorityHover, label, new Point(position.X + 8, position.Y - size.Height - 8), ChartPalette.OnAccent, ChartPalette.Accent,
                anchor: position);
        }
    }

    private void TradeLevels(DrawingContext context, Rect plot)
    {
        if (_trade is not { } trade) return;
        double left = X(trade.StartNanoseconds), right = X(trade.EndNanoseconds);
        if (!trade.IsComplete)
        {
            foreach (var (name, price) in new[] { ("Entrée", trade.Entry), ("SL", trade.StopLoss), ("TP", trade.TakeProfit) })
                if (price is decimal level)
                {
                    context.DrawLine(new Pen(Brushes.White, 1, new DashStyle([4, 3], 0)), new Point(left, Y(level)), new Point(right, Y(level)));
                    TextLabel(PriorityTrade, $"{name} {level:0.##}", new Point(left + 3, Y(level) - 14), ChartPalette.Text, null,
                        anchor: new Point(left + 3, Y(level)));
                }
            TextLabel(PriorityText, trade.Note, new Point(left + 3, plot.Top + 4), ChartPalette.Text, null);
            return;
        }
        if (_dragging && _pressHit is { Kind: HitKind.Level, Level: { } moved })
        {
            decimal delta = -(decimal)(_dragOffset.Y / _priceHeight);
            trade = moved switch
            {
                "Entry" => trade with { Entry = trade.Entry + delta },
                "SL" => trade with { StopLoss = trade.StopLoss + delta },
                _ => trade with { TakeProfit = trade.TakeProfit + delta }
            };
        }
        long scale = MarketDataFormat.FixedPointScale;
        var rr = ManualRiskReward.FromLevels(FuturesInstrument.Nq,
            trade.Direction == StrategyDirection.Long ? RiskRewardDirection.Long : RiskRewardDirection.Short, trade.Quantity,
            trade.StartNanoseconds, trade.EndNanoseconds, (long)(trade.Entry!.Value * scale), (long)(trade.StopLoss!.Value * scale),
            (long)(trade.TakeProfit!.Value * scale));
        double entryY = Y(trade.Entry.Value), stopY = Y(trade.StopLoss.Value), targetY = Y(trade.TakeProfit.Value);
        // Rect(Point, Point) keeps a negative height when the second point is above: build the zones top-down.
        static Rect Band(double left, double right, double y1, double y2) => new(left, Math.Min(y1, y2), Math.Max(1, right - left), Math.Abs(y2 - y1));
        context.FillRectangle(new SolidColorBrush(rr.LossFill.Color, rr.LossFill.Opacity), Band(left, right, entryY, stopY));
        context.FillRectangle(new SolidColorBrush(rr.GainFill.Color, rr.GainFill.Opacity), Band(left, right, entryY, targetY));
        context.DrawLine(new Pen(new SolidColorBrush(rr.EntryStroke.Color), rr.EntryStroke.Thickness), new Point(left, entryY), new Point(right, entryY));
        foreach (var y in new[] { entryY, stopY, targetY }) PatternAnnotationRenderer.DrawPoint(context, new Point(left, y), 4);
        var lines = RiskRewardFormatter.Lines(rr).ToList();
        lines.Insert(1, trade.FromEngine ? "Niveaux calculés par le moteur (simulation)" : "Niveaux illustratifs du déclencheur");
        if (trade.IsCoherent == false) lines.Add("⚠ SL ou TP du mauvais côté de l'entrée");
        var label = PatternAnnotationRenderer.Text(string.Join('\n', lines), 10, Colors.White);
        double top = Math.Min(entryY, Math.Min(stopY, targetY)) - label.Height - 8;
        TextLabel(PriorityTrade, string.Join('\n', lines), new Point(left, top), Colors.White, ChartPalette.Surface,
            anchor: new Point(left, Math.Min(entryY, Math.Min(stopY, targetY))));
    }

    private void Simulation(DrawingContext context, Rect plot)
    {
        foreach (var mark in _marks)
        {
            double x = X(mark.TimeNanoseconds);
            var color = mark.Failure ? ChartPalette.Negative : ChartPalette.Positive;
            context.DrawLine(new Pen(new SolidColorBrush(color, 0.8), 1.2, new DashStyle([2, 2], 0)), new Point(x, plot.Top), new Point(x, plot.Bottom));
            TextLabel(PriorityMark, mark.Text, new Point(x + 2, plot.Top + 18), Colors.White, color, anchor: new Point(x, plot.Top + 18));
        }
    }

    private void Headers(DrawingContext context)
    {
        var steps = _scenario!.Steps;
        var headers = HeaderRects();
        // Business order: solid arrows between consecutive headers, red when the drawing order disagrees.
        for (int i = 1; i < steps.Length; i++)
        {
            var from = headers[steps[i - 1].StepId].Translate(new Vector(Offset(steps[i - 1]).X, 0));
            var to = headers[steps[i].StepId].Translate(new Vector(Offset(steps[i]).X, 0));
            bool disordered = steps[i].StartNanoseconds < steps[i - 1].StartNanoseconds;
            var pen = new Pen(new SolidColorBrush(disordered ? ChartPalette.Negative : ChartPalette.Text), 1.4);
            var a = new Point(from.Right, from.Center.Y);
            var b = new Point(to.Left, to.Center.Y);
            if (to.Left < from.Right)
                (a, b) = Math.Abs(to.Top - from.Top) > 1
                    ? (new Point(from.Left + 8, from.Top < to.Top ? from.Bottom : from.Top), new Point(to.Left + 8, from.Top < to.Top ? to.Top : to.Bottom))
                    : (new Point(from.Center.X, from.Bottom), new Point(to.Center.X, to.Bottom));
            context.DrawLine(pen, a, b);
            var direction = b - a;
            double length = Math.Max(1, Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y));
            var unit = direction / length;
            var normal = new Vector(-unit.Y, unit.X);
            context.DrawLine(pen, b, b - unit * 6 + normal * 3.5);
            context.DrawLine(pen, b, b - unit * 6 - normal * 3.5);
        }
        foreach (var step in _scenario.Drawn)
        {
            var rect = headers[step.StepId].Translate(new Vector(Offset(step).X, 0));
            bool selected = step.StepId == SelectedStep || SelectedElements.Contains(step.StepId);
            context.DrawRectangle(new SolidColorBrush(selected ? ChartPalette.Accent : ChartPalette.Surface, 0.95),
                new Pen(new SolidColorBrush(selected ? ChartPalette.AnnotationAccent : ChartPalette.Surface), 1), rect, 4, 4);
            var text = PatternAnnotationRenderer.Text(Header(step), 11, selected ? ChartPalette.OnAccent : Colors.White);
            text.MaxTextWidth = Math.Max(10, rect.Width - 10);
            text.MaxLineCount = 1;
            text.Trimming = TextTrimming.CharacterEllipsis;
            context.DrawText(text, new Point(rect.X + 6, rect.Center.Y - text.Height / 2));
        }
    }

    private static void Text(DrawingContext context, string text, Point at, Color color, double size) =>
        context.DrawText(PatternAnnotationRenderer.Text(text, size, color), at);

    // ───────────── interactions ─────────────

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        double factor = e.Delta.Y > 0 ? 1.15 : 1 / 1.15;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) ZoomY(factor, p.Y);
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Pan(e.Delta.Y * 40, 0);
        else ZoomX(factor, p.X);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        var p = e.GetPosition(this);
        var hit = Find(p);
        if (point.Properties.IsRightButtonPressed)
        {
            if (hit.Link is { } clicked) LinkMenuRequested?.Invoke(clicked);
            else if (DrawingAt(p, hit) is { } drawn &&
                DrawingMenuRequested?.Invoke(drawn.Step, drawn.Drawing, hit.Point, hit.Names ?? []) == true) { }
            else if (hit.Kind == HitKind.Level || hit.Kind is HitKind.Zone or HitKind.Empty && InTrade(p)) TradeMenuRequested?.Invoke();
            else if (hit.StepId is Guid step)
            {
                if (hit.Kind is HitKind.Candle or HitKind.Timing or HitKind.Characteristic && hit.Point?.DrawingId == null)
                {
                    SelectCandle(step, hit.BarsAgo);
                    CandleMenuRequested?.Invoke(step, hit.BarsAgo);
                }
                else
                {
                    SelectStep(step, true);
                    StepMenuRequested?.Invoke(step);
                }
            }
            else if (Plot.Contains(p)) EmptyMenuRequested?.Invoke(TimeAt(p.X), PriceAt(p.Y));
            e.Handled = true;
            return;
        }
        // Like the main chart: dragging the price axis zooms vertically around the pressed price, dragging the
        // time axis zooms horizontally around the pressed instant; the plot itself pans.
        var axis = AxisAt(p);
        if (axis != AxisZoom.None && !point.Properties.IsMiddleButtonPressed)
        {
            _axisZoom = axis;
            _axisAnchor = p;
            _lastPoint = p;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (DrawingOwner is Guid owner && point.Properties.IsLeftButtonPressed && Plot.Contains(p))
        {
            if (DrawingBar(owner, p) is int bar)
            {
                _drawingStart = (owner, bar);
                _rectangleStart = _rectangleEnd = p;
                e.Pointer.Capture(this);
            }
            e.Handled = true;
            return;
        }
        if (e.ClickCount == 2 && hit.Kind is HitKind.Header && hit.StepId is Guid edit)
        {
            StepEditRequested?.Invoke(edit);
            e.Handled = true;
            return;
        }
        if (!RectangleSelection && e.ClickCount == 2 && hit.Kind is HitKind.Empty or HitKind.Zone && Plot.Contains(p))
        {
            EmptyDoubleClicked?.Invoke(TimeAt(p.X), PriceAt(p.Y));
            e.Handled = true;
            return;
        }
        if (point.Properties.IsLeftButtonPressed && Plot.Contains(p) && hit.Kind != HitKind.Header &&
            (RectangleSelection || e.KeyModifiers.HasFlag(KeyModifiers.Control)))
        {
            _rectangleStart = p;
            _rectangleEnd = p;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        _pressPoint = _lastPoint = p;
        _pressHit = point.Properties.IsMiddleButtonPressed ? new Hit(HitKind.Empty) : hit;
        _dragging = false;
        _dragOffset = default;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private enum AxisZoom { None, Price, Time }

    private StandardCursorType _cursorType = StandardCursorType.Arrow;
    private AxisZoom _axisZoom;
    private Point _axisAnchor;

    private AxisZoom AxisAt(Point p)
    {
        var plot = Plot;
        if (p.X < plot.Left && p.Y >= plot.Top && p.Y <= plot.Bottom) return AxisZoom.Price;
        if (p.Y > plot.Bottom && p.X >= plot.Left && p.X <= plot.Right) return AxisZoom.Time;
        return AxisZoom.None;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_rectangleStart != null)
        {
            _rectangleEnd = p;
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (_axisZoom != AxisZoom.None)
        {
            // Same law as the main chart: exp(0.01 per pixel), right/down zoom in/out as there.
            if (_axisZoom == AxisZoom.Price) ZoomY(1 / Math.Exp((p.Y - _lastPoint.Y) * 0.01), _axisAnchor.Y);
            else ZoomX(Math.Exp((p.X - _lastPoint.X) * 0.01), _axisAnchor.X);
            _lastPoint = p;
            e.Handled = true;
            return;
        }
        if (_pressPoint is not { } start || _pressHit is not { } hit)
        {
            var axis = AxisAt(p);
            var next = axis == AxisZoom.None ? Find(p) : new Hit(HitKind.Empty);
            var cursor = axis switch
            {
                AxisZoom.Price => StandardCursorType.SizeNorthSouth,
                AxisZoom.Time => StandardCursorType.SizeWestEast,
                _ => next.Kind switch
                {
                    HitKind.Header => StandardCursorType.SizeAll,
                    HitKind.Level => StandardCursorType.SizeNorthSouth,
                    HitKind.Characteristic or HitKind.Candle or HitKind.Link or HitKind.Timing => StandardCursorType.Hand,
                    HitKind.Empty or HitKind.Zone when RectangleSelection => StandardCursorType.Cross,
                    _ => StandardCursorType.Arrow
                }
            };
            if (cursor != _cursorType) Cursor = new Cursor(_cursorType = cursor);
            if (next != _hover)
            {
                _hover = next;
                InvalidateVisual();
            }
            return;
        }
        if (!_dragging && Distance(p, start) < DragThreshold) return;
        _dragging = true;
        if (hit.Kind is HitKind.Empty or HitKind.Zone)
        {
            // Moving the camera never moves a step: drag a header to move a step.
            Pan(p.X - _lastPoint.X, p.Y - _lastPoint.Y);
        }
        else
        {
            _dragOffset = p - start;
            if (hit.Kind is HitKind.Candle or HitKind.Characteristic or HitKind.Level or HitKind.Link)
                _dragOffset = new Vector(0, _dragOffset.Y);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && hit.Kind == HitKind.Header)
                _dragOffset = Math.Abs(_dragOffset.X) > Math.Abs(_dragOffset.Y) ? new Vector(_dragOffset.X, 0) : new Vector(0, _dragOffset.Y);
            InvalidateVisual();
        }
        _lastPoint = p;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_rectangleStart is { } from)
        {
            _rectangleStart = null;
            e.Pointer.Capture(null);
            var area = new Rect(from, e.GetPosition(this)).Normalize();
            InvalidateVisual();
            if (_scenario == null) return;
            bool click = area.Width < DragThreshold && area.Height < DragThreshold;
            if (_drawingStart is { } anchor)
            {
                _drawingStart = null;
                if (DrawingOwner != anchor.Owner) return;
                DrawingPointPicked?.Invoke(anchor.Bar, PriceAt(from.Y), false);
                var end = e.GetPosition(this);
                if (!click && DrawingBar(anchor.Owner, end) is int bar)
                    DrawingPointPicked?.Invoke(bar, PriceAt(end.Y), true);
                return;
            }
            var hits = ComponentBounds().Where(c => click ? c.Bounds.Inflate(3).Contains(from) : c.Bounds.Intersects(area));
            // Text is drawn above shapes. Keep thin lines reachable where they cross candles.
            var inside = (click ? hits.OrderBy(c => c.Element.Kind switch
                {
                    StrategyElementKind.Comparison or StrategyElementKind.Group => 0,
                    StrategyElementKind.Drawing when c.Bounds.Height <= 2 => 1,
                    _ => 2
                }).Take(1) : hits)
                .Select(c => c.Element).Distinct().ToList();
            if (!click && area.Top < Plot.Top)
                foreach (var (id, box) in HeaderRects())
                    if (area.Intersects(box))
                        inside.Add(_scenario.Step(id)!.Free ? StrategyElementRef.Candles(id) : StrategyElementRef.Step(id));
            ComponentsSelected?.Invoke(inside, e.KeyModifiers.HasFlag(KeyModifiers.Control), click);
            return;
        }
        if (_axisZoom != AxisZoom.None)
        {
            _axisZoom = AxisZoom.None;
            e.Pointer.Capture(null);
            return;
        }
        var hit = _pressHit;
        bool dragged = _dragging;
        var offset = _dragOffset;
        var pressed = _pressPoint;
        _pressPoint = null;
        _pressHit = null;
        _dragging = false;
        _dragOffset = default;
        e.Pointer.Capture(null);
        if (hit == null || _scenario == null) return;
        decimal deltaPrice = Round(-(decimal)(offset.Y / _priceHeight));
        if (dragged)
        {
            switch (hit.Kind)
            {
                case HitKind.Header when hit.StepId is Guid stepId && _scenario.Step(stepId) is { } step:
                {
                    long candle = Math.Max(1, (step.Candles.FirstOrDefault()?.DurationNanoseconds) ?? Timeframes.TimeframeCatalog.Nanoseconds(step.TimeframeSeconds));
                    long moved = TimeAt(X(step.StartNanoseconds) + offset.X);
                    long aligned = (long)Math.Round(moved / (double)candle) * candle;
                    StepMoved?.Invoke(stepId, aligned, deltaPrice);
                    break;
                }
                case HitKind.Level when hit.Level is { } level && _trade is { } trade && LevelPrice(trade, level) is decimal price:
                    TradeLevelMoved?.Invoke(level, Round(price + deltaPrice));
                    break;
            }
            InvalidateVisual();
            return;
        }
        if (e.InitialPressMouseButton == MouseButton.Left && hit.Kind is HitKind.Candle or HitKind.Timing or HitKind.Characteristic &&
            hit.Point?.DrawingId == null && hit.StepId is Guid picked && _scenario.Step(picked)?.Candle(hit.BarsAgo) is { } chosen &&
            CandlePicking?.Invoke(picked, chosen.Candle.Id) == true)
        {
            InvalidateVisual();
            return;
        }
        if (e.InitialPressMouseButton == MouseButton.Left && !e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
            pressed is { } at && DrawingAt(at, hit) is { } shape && DrawingClicked?.Invoke(shape.Step, shape.Drawing) == true)
        {
            InvalidateVisual();
            return;
        }
        switch (hit.Kind)
        {
            case HitKind.Link when hit.Link != null:
                LinkMenuRequested?.Invoke(hit.Link);
                break;
            case HitKind.Timing when hit.StepId is Guid owner && _scenario.Step(owner)?.Candle(hit.BarsAgo) is { } constrained:
                SelectCandle(owner, hit.BarsAgo);
                TimingClicked?.Invoke(owner, constrained.Candle.Id);
                break;
            case HitKind.Characteristic when hit.Point != null:
                if (hit.Point.DrawingId == null) SelectCandle(hit.Point.StepId, hit.Point.BarsAgo);
                CharacteristicPicked?.Invoke(hit.Point, hit.Names ?? [hit.Point.Annotation.Label]);
                break;
            case HitKind.Candle when hit.StepId is Guid stepId:
                if (_scenario.Step(stepId) is { Free: true, Candles.Length: > 1 } free &&
                    free.Candle(hit.BarsAgo) is { } bar && !_groups.Any(g => g.Members.Contains(stepId)))
                {
                    ComponentsSelected?.Invoke([StrategyElementRef.Candle(bar.Candle.Id, stepId)], false, true);
                    break;
                }
                SelectCandle(stepId, SelectedCandle == (stepId, hit.BarsAgo) ? null : hit.BarsAgo);
                ElementClicked?.Invoke(stepId, e.KeyModifiers.HasFlag(KeyModifiers.Control));
                break;
            case HitKind.Header or HitKind.Zone when hit.StepId is Guid stepId:
                SelectedCandle = null;
                SelectStep(stepId, true);
                ElementClicked?.Invoke(stepId, e.KeyModifiers.HasFlag(KeyModifiers.Control));
                break;
            case HitKind.Empty:
                SelectedCandle = null;
                SelectStep(null, true);
                ElementClicked?.Invoke(Guid.Empty, e.KeyModifiers.HasFlag(KeyModifiers.Control));
                break;
        }
        InvalidateVisual();
    }

    /// <summary>Illustrative prices move by whole ticks so that labels stay readable.</summary>
    private static decimal Round(decimal price)
    {
        decimal tick = FuturesInstrument.Nq.TickSize;
        return Math.Round(price / tick, MidpointRounding.AwayFromZero) * tick;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_pressPoint != null) return;
        _hover = null;
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_fitted && _scenario != null) FitAll();
    }

    // ───────────── time axis ─────────────

    /// <summary>
    /// Maps instants to horizontal units. Proportional: one unit per minute. Compressed: every candle interval
    /// takes one unit per candle of the finest timeframe covering it, and every empty period one unit.
    /// </summary>
    private sealed class TimeAxis
    {
        private readonly long[] _times;
        private readonly double[] _units;
        private readonly bool _proportional;
        private const double Minute = 60_000_000_000d;

        private TimeAxis(long[] times, double[] units, bool proportional)
        {
            _times = times;
            _units = units;
            _proportional = proportional;
        }

        internal static readonly TimeAxis Empty = new([StrategyScenario.Origin], [0], true);

        internal static TimeAxis For(StrategyScenario scenario, StrategyTimeAxisMode mode)
        {
            long origin = scenario.Start;
            if (mode == StrategyTimeAxisMode.Proportional) return new([origin], [0], true);
            var intervals = scenario.Drawn.SelectMany(s => s.Candles).Select(c => (c.OpenNanoseconds, c.EndNanoseconds, c.DurationNanoseconds)).ToArray();
            var cuts = intervals.SelectMany(i => new[] { i.OpenNanoseconds, i.EndNanoseconds })
                .Concat(scenario.Drawn.SelectMany(s => new[] { s.StartNanoseconds, s.EndNanoseconds })).Append(origin).Distinct().Order().ToArray();
            var units = new double[cuts.Length];
            for (int i = 1; i < cuts.Length; i++)
            {
                long a = cuts[i - 1], b = cuts[i];
                var covering = intervals.Where(c => c.OpenNanoseconds < b && c.EndNanoseconds > a).Select(c => c.DurationNanoseconds).DefaultIfEmpty(0).Min();
                units[i] = units[i - 1] + (covering > 0 ? (b - a) / (double)covering : 1);
            }
            return new(cuts, units, false);
        }

        internal double ToUnit(long time)
        {
            if (_proportional) return (time - _times[0]) / Minute;
            int i = Array.BinarySearch(_times, time);
            if (i >= 0) return _units[i];
            i = ~i;
            if (i == 0) return _units[0] - (_times[0] - time) / Minute / 15;
            if (i >= _times.Length) return _units[^1] + (time - _times[^1]) / Minute / 15;
            double fraction = (time - _times[i - 1]) / (double)(_times[i] - _times[i - 1]);
            return _units[i - 1] + fraction * (_units[i] - _units[i - 1]);
        }

        internal long ToTime(double unit)
        {
            if (_proportional) return _times[0] + (long)(unit * Minute);
            if (unit <= _units[0]) return _times[0] - (long)((_units[0] - unit) * Minute * 15);
            if (unit >= _units[^1]) return _times[^1] + (long)((unit - _units[^1]) * Minute * 15);
            int i = 1;
            while (_units[i] < unit) i++;
            double fraction = (unit - _units[i - 1]) / Math.Max(1e-9, _units[i] - _units[i - 1]);
            return _times[i - 1] + (long)(fraction * (_times[i] - _times[i - 1]));
        }
    }
}

/// <summary>Control points of a selected candle: drag to change the upper wick, the lower wick or the body length.</summary>
