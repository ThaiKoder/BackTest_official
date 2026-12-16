using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using DatasetTool;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BacktestApp.Controls;

/// <summary>
/// Renders CVD OHLC candles with an independent vertical scale and a horizontal
/// viewport shared with the main candle chart.
/// </summary>
public sealed class CvdChartControl : Control, IDisposable
{
    private static readonly Pen AxisPen = new(
        new SolidColorBrush(ChartPalette.Surface), 1);
    private static readonly Pen GridPen = new(
        new SolidColorBrush(ChartPalette.Surface), 1);
    private static readonly Pen UpPen = new(
        new SolidColorBrush(ChartPalette.Positive), 1);
    private static readonly Pen DownPen = new(
        new SolidColorBrush(ChartPalette.Negative), 1);
    private static readonly IBrush UpBrush = new SolidColorBrush(ChartPalette.Positive);
    private static readonly IBrush DownBrush = new SolidColorBrush(ChartPalette.Negative);
    private static readonly IBrush TextBrush = new SolidColorBrush(ChartPalette.Text);
    private static readonly int[] TimeStepsSeconds =
        [1, 5, 15, 30, 60, 300, 900, 1_800, 3_600, 14_400, 86_400];

    private ChartTimeViewport _timeViewport = new();
    private CvdCandle[] _baseCandles = [];
    private CvdCandle[] _candles = [];
    private CancellationTokenSource? _sourceLoadCancellation;
    private CancellationTokenSource? _projectionCancellation;
    private int _sourceLoadGeneration;
    private int _projectionGeneration;
    private int _displayTimeframeSeconds = 1;
    private string? _sourceKey;
    private bool _isPanning;
    private Point _lastPointer;
    private (double Minimum, double Maximum) _visibleValueRange;
    private string _statusText = "CVD unavailable for this dataset";

    public event EventHandler? TimeViewportInteraction;

    public CvdChartControl()
    {
        ClipToBounds = true;
        _timeViewport.Changed += TimeViewport_Changed;
    }

    public ChartTimeViewport TimeViewport
    {
        get => _timeViewport;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_timeViewport, value))
                return;
            _timeViewport.Changed -= TimeViewport_Changed;
            _timeViewport = value;
            _timeViewport.Changed += TimeViewport_Changed;
            InvalidateVisual();
        }
    }

    internal int Test_CandleCount => _candles.Length;
    internal int Test_BaseCandleCount => _baseCandles.Length;
    internal int Test_SourceLoadGeneration => _sourceLoadGeneration;
    internal ChartTimeViewport Test_TimeViewport => _timeViewport;
    internal Rect Test_GetPlotRect() => GetPlotRect();
    internal (double Minimum, double Maximum) Test_GetVisibleValueRange() =>
        _visibleValueRange;

    public void SetCandles(IEnumerable<CvdCandle> candles)
    {
        SetBaseCandles(candles);
    }

    public void SetBaseCandles(IEnumerable<CvdCandle> candles)
    {
        ArgumentNullException.ThrowIfNull(candles);
        _baseCandles = candles.OrderBy(candle => candle.TimestampNs).ToArray();
        ApplyDisplayCandles(CvdCandleAggregator.Aggregate(
            _baseCandles,
            _displayTimeframeSeconds));
    }

    public void SetDisplayTimeframe(int timeframeSeconds)
    {
        if (timeframeSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeframeSeconds));
        _displayTimeframeSeconds = timeframeSeconds;
        ApplyDisplayCandles(CvdCandleAggregator.Aggregate(
            _baseCandles,
            timeframeSeconds));
    }

    private void ApplyDisplayCandles(IReadOnlyList<CvdCandle> candles)
    {
        _candles = candles as CvdCandle[] ?? candles.ToArray();
        _statusText = _candles.Length == 0
            ? "No CVD trades for the selected instrument"
            : string.Empty;
        InvalidateVisual();
    }

    public void ConfigureDataset(
        string directory,
        string sourceSchema,
        int timeframeSeconds,
        string? primarySymbol)
    {
        if (timeframeSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeframeSeconds));
        _displayTimeframeSeconds = timeframeSeconds;
        bool isSupportedSchema =
            sourceSchema.Equals("mbo", StringComparison.OrdinalIgnoreCase) ||
            sourceSchema.Equals("mbp-10", StringComparison.OrdinalIgnoreCase) ||
            sourceSchema.Equals(TradesDatasetImporter.SourceSchema, StringComparison.OrdinalIgnoreCase);
        _statusText = isSupportedSchema
            ? "Loading CVD…"
            : "CVD requires a trades, MBO or MBP-10 dataset";
        InvalidateVisual();

        if (!isSupportedSchema)
        {
            CancelSourceLoad();
            CancelProjection();
            _sourceKey = null;
            _baseCandles = [];
            _candles = [];
            return;
        }

        string sourceKey = BuildSourceKey(directory, sourceSchema, primarySymbol);
        if (StringComparer.OrdinalIgnoreCase.Equals(sourceKey, _sourceKey))
        {
            if (_baseCandles.Length > 0)
                QueueProjection();
            return;
        }

        CancelSourceLoad();
        CancelProjection();
        _sourceKey = sourceKey;
        _baseCandles = [];
        _candles = [];
        _statusText = "Loading CVD...";
        InvalidateVisual();

        _sourceLoadCancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = _sourceLoadCancellation.Token;
        int generation = ++_sourceLoadGeneration;

        _ = Task.Run(
                () => CvdDatasetLoader.Load(
                    directory,
                    sourceSchema,
                    timeframeSeconds: 1,
                    primarySymbol,
                    cancellationToken,
                    progress: percent => Dispatcher.UIThread.Post(() =>
                    {
                        if (generation != _sourceLoadGeneration ||
                            cancellationToken.IsCancellationRequested)
                        {
                            return;
                        }
                        _statusText = $"Loading CVD... {percent}%";
                        InvalidateVisual();
                    })),
                cancellationToken)
            .ContinueWith(task =>
            {
                if (task.IsCanceled || cancellationToken.IsCancellationRequested)
                    return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _sourceLoadGeneration || cancellationToken.IsCancellationRequested)
                        return;
                    if (task.IsFaulted)
                    {
                        _baseCandles = [];
                        _candles = [];
                        _statusText = "Unable to load CVD";
                        DebugMessage.Write(
                            $"CVD loading failed: {task.Exception?.GetBaseException().Message}");
                        InvalidateVisual();
                        return;
                    }
                    _baseCandles = task.Result
                        .OrderBy(candle => candle.TimestampNs)
                        .ToArray();
                    QueueProjection();
                });
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    internal void Deactivate()
    {
        CancelSourceLoad();
        CancelProjection();
        _sourceKey = null;
        _baseCandles = [];
        _candles = [];
        _statusText = "CVD inactive";
        InvalidateVisual();
    }

    private void QueueProjection()
    {
        CancelProjection();
        if (_baseCandles.Length == 0)
        {
            ApplyDisplayCandles(Array.Empty<CvdCandle>());
            return;
        }

        _projectionCancellation = new CancellationTokenSource();
        CancellationToken cancellationToken = _projectionCancellation.Token;
        int generation = ++_projectionGeneration;
        int timeframeSeconds = _displayTimeframeSeconds;
        CvdCandle[] baseSnapshot = _baseCandles;
        _statusText = "Building CVD timeframe...";
        InvalidateVisual();

        _ = Task.Run(
                () => CvdCandleAggregator.Aggregate(
                    baseSnapshot,
                    timeframeSeconds,
                    cancellationToken),
                cancellationToken)
            .ContinueWith(task =>
            {
                if (task.IsCanceled || cancellationToken.IsCancellationRequested)
                    return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _projectionGeneration ||
                        cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                    if (task.IsFaulted)
                    {
                        _candles = [];
                        _statusText = "Unable to build CVD timeframe";
                        DebugMessage.Write(
                            $"CVD aggregation failed: {task.Exception?.GetBaseException().Message}");
                        InvalidateVisual();
                        return;
                    }
                    ApplyDisplayCandles(task.Result);
                });
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static string BuildSourceKey(
        string directory,
        string sourceSchema,
        string? primarySymbol) => string.Join(
            '|',
            Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar),
            sourceSchema.Trim(),
            primarySymbol?.Trim() ?? string.Empty);

    private void CancelSourceLoad()
    {
        _sourceLoadCancellation?.Cancel();
        _sourceLoadCancellation?.Dispose();
        _sourceLoadCancellation = null;
    }

    private void CancelProjection()
    {
        _projectionCancellation?.Cancel();
        _projectionCancellation?.Dispose();
        _projectionCancellation = null;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        Rect bounds = new(0, 0, Bounds.Width, Bounds.Height);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        IBrush background =
            (IBrush?)Application.Current?.FindResource("Color.Background") ?? Brushes.Black;
        context.FillRectangle(background, bounds);
        Rect plot = GetPlotRect();
        if (plot.Width <= 0 || plot.Height <= 0)
            return;

        DrawAxesBackground(context, bounds, plot, background);
        if (_candles.Length == 0)
        {
            DrawStatus(context, plot);
            return;
        }

        double leftTime = ScreenXToTime(plot.Left, plot);
        double rightTime = ScreenXToTime(plot.Right, plot);
        int first = LowerBound(leftTime);
        int lastExclusive = UpperBound(rightTime);
        if (first >= lastExclusive)
        {
            _visibleValueRange = default;
            DrawTimeAxis(context, plot);
            DrawStatus(context, plot, "No CVD data in the visible period");
            return;
        }

        long minimum = long.MaxValue;
        long maximum = long.MinValue;
        for (int index = first; index < lastExclusive; index++)
        {
            CvdCandle candle = _candles[index];
            minimum = Math.Min(minimum, candle.Low);
            maximum = Math.Max(maximum, candle.High);
        }
        double span = Math.Max(1, maximum - (double)minimum);
        double padding = Math.Max(1, span * 0.10);
        double visibleMinimum = minimum - padding;
        double visibleMaximum = maximum + padding;
        _visibleValueRange = (visibleMinimum, visibleMaximum);

        DrawGridAndAxes(context, plot, visibleMinimum, visibleMaximum);
        using (context.PushClip(plot))
        {
            double pitch = EstimatePitchPixels(first, lastExclusive, plot);
            double bodyWidth = Math.Clamp(pitch * 0.7, 0.5, 18);
            for (int index = first; index < lastExclusive; index++)
            {
                CvdCandle candle = _candles[index];
                double x = TimeToScreenX(
                    candle.TimestampNs / (double)MarketDataFormat.NanosecondsPerSecond,
                    plot);
                double highY = ValueToY(candle.High, plot, visibleMinimum, visibleMaximum);
                double lowY = ValueToY(candle.Low, plot, visibleMinimum, visibleMaximum);
                double openY = ValueToY(candle.Open, plot, visibleMinimum, visibleMaximum);
                double closeY = ValueToY(candle.Close, plot, visibleMinimum, visibleMaximum);
                bool positive = candle.Close >= candle.Open;
                context.DrawLine(
                    positive ? UpPen : DownPen,
                    new Point(x, highY),
                    new Point(x, lowY));
                double top = Math.Min(openY, closeY);
                double height = Math.Max(1, Math.Abs(closeY - openY));
                context.FillRectangle(
                    positive ? UpBrush : DownBrush,
                    new Rect(x - bodyWidth / 2, top, bodyWidth, height));
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        PointerPoint point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || !GetPlotRect().Contains(point.Position))
            return;
        _isPanning = true;
        _lastPointer = point.Position;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isPanning)
            return;
        Point current = e.GetPosition(this);
        double deltaX = current.X - _lastPointer.X;
        _lastPointer = current;
        _timeViewport.PanPixels(deltaX);
        TimeViewportInteraction?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _isPanning = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Rect plot = GetPlotRect();
        if (plot.Width <= 0)
            return;
        Point pointer = e.GetPosition(this);
        double anchorX = Math.Clamp(pointer.X, plot.Left, plot.Right);
        double factor = e.Delta.Y > 0 ? 1 / 1.10 : 1.10;
        double scale = Math.Clamp(
            _timeViewport.SecondsPerPixel * factor,
            1e-6,
            1e6);
        _timeViewport.ZoomAt(anchorX, plot.Left, plot.Width, scale);
        TimeViewportInteraction?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void TimeViewport_Changed(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Render);

    private Rect GetPlotRect() =>
        ChartPlotLayout.GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));

    private double TimeToScreenX(double timeSec, Rect plot) =>
        plot.Left + plot.Width / 2 +
        (timeSec - _timeViewport.CenterTimeSec) / _timeViewport.SecondsPerPixel;

    private double ScreenXToTime(double x, Rect plot) =>
        _timeViewport.CenterTimeSec +
        (x - (plot.Left + plot.Width / 2)) * _timeViewport.SecondsPerPixel;

    private static double ValueToY(
        double value,
        Rect plot,
        double minimum,
        double maximum) =>
        plot.Bottom - ((value - minimum) / (maximum - minimum)) * plot.Height;

    private int LowerBound(double timeSec)
    {
        long target = checked((long)Math.Floor(
            timeSec * MarketDataFormat.NanosecondsPerSecond));
        int low = 0;
        int high = _candles.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (_candles[middle].TimestampNs < target) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private int UpperBound(double timeSec)
    {
        long target = checked((long)Math.Ceiling(
            timeSec * MarketDataFormat.NanosecondsPerSecond));
        int low = 0;
        int high = _candles.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (_candles[middle].TimestampNs <= target) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private double EstimatePitchPixels(int first, int lastExclusive, Rect plot)
    {
        if (lastExclusive - first < 2)
            return 8;
        double seconds = (_candles[first + 1].TimestampNs - _candles[first].TimestampNs) /
            (double)MarketDataFormat.NanosecondsPerSecond;
        return Math.Max(0.1, seconds / _timeViewport.SecondsPerPixel);
    }

    private static double NiceStep(double raw)
    {
        if (raw <= 0 || !double.IsFinite(raw)) return 1;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double normalized = raw / magnitude;
        double nice = normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10;
        return nice * magnitude;
    }

    private void DrawGridAndAxes(
        DrawingContext context,
        Rect plot,
        double minimum,
        double maximum)
    {
        double step = NiceStep((maximum - minimum) / 5);
        double value = Math.Floor(minimum / step) * step;
        while (value <= maximum + step)
        {
            double y = ValueToY(value, plot, minimum, maximum);
            if (y >= plot.Top && y <= plot.Bottom)
            {
                context.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                var text = CreateText(value.ToString("N0", CultureInfo.InvariantCulture));
                context.DrawText(text, new Point(6, y - text.Height / 2));
            }
            value += step;
        }
        DrawTimeAxis(context, plot);
    }

    private void DrawTimeAxis(DrawingContext context, Rect plot)
    {
        int step = TimeStepsSeconds.FirstOrDefault(value =>
            value / _timeViewport.SecondsPerPixel >= 155);
        if (step <= 0) step = TimeStepsSeconds[^1];
        double left = ScreenXToTime(plot.Left, plot);
        double right = ScreenXToTime(plot.Right, plot);
        TimeZoneInfo zone = _timeViewport.TimeZone;
        double time = ChartAxisValueFormatter.AlignTickDown(left, step, zone);
        while (time <= right + step)
        {
            double x = TimeToScreenX(time, plot);
            if (x >= plot.Left && x <= plot.Right)
            {
                context.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
                var text = CreateText(CandleChartControl.FormatXAxisLabel(time, step, zone));
                context.DrawText(text, new Point(x - text.Width / 2, plot.Bottom + 5));
            }
            time = ChartAxisValueFormatter.NextTick(time, step, zone);
        }
    }

    private static void DrawAxesBackground(
        DrawingContext context,
        Rect bounds,
        Rect plot,
        IBrush background)
    {
        context.FillRectangle(background, new Rect(0, 0, plot.Left, bounds.Height));
        context.FillRectangle(
            background,
            new Rect(0, plot.Bottom, bounds.Width, bounds.Height - plot.Bottom));
        context.DrawLine(AxisPen, new Point(plot.Left, plot.Top), new Point(plot.Left, plot.Bottom));
        context.DrawLine(AxisPen, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));
    }

    private void DrawStatus(DrawingContext context, Rect plot, string? value = null)
    {
        var text = CreateText(value ?? _statusText);
        context.DrawText(
            text,
            new Point(
                plot.Left + Math.Max(12, (plot.Width - text.Width) / 2),
                plot.Top + Math.Max(12, (plot.Height - text.Height) / 2)));
    }

    private static FormattedText CreateText(string value) => new(
        value,
        CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,
        new Typeface("Inter"),
        10,
        TextBrush);

    public void Dispose()
    {
        CancelSourceLoad();
        CancelProjection();
        _timeViewport.Changed -= TimeViewport_Changed;
    }
}
