using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DatasetTool;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BacktestApp.Indicators;
using Avalonia.Media;
using MarketData.Core;
using MarketData.Core.PriceAction;
using static BacktestApp.Controls.DebugMessage;



namespace BacktestApp.Controls;

/// <summary>
/// LEVEL 3 (split):
/// - MMAP (fichier 2)
/// - Fenêtre glissante (WindowCount)
/// - Pan/Zoom (fichier 4)
/// - Render + axes (fichier 5)
/// - View math (fichier 3)
/// - Utils (fichier 6)
/// </summary>
public sealed partial class CandleChartControl : Control, IDisposable
{
    private readonly ChartReplayState _replayState = new();
    private readonly ChartTimeViewport _timeViewport = new();

    public ChartTimeViewport TimeViewport => _timeViewport;

    /// <summary>
    /// Zone of the dates on the time axis and crosshair (UTC by default, the time of the data).
    /// The aligned CVD and indicator panels share it through <see cref="TimeViewport"/>.
    /// </summary>
    public TimeZoneInfo DisplayTimeZone
    {
        get => _timeViewport.TimeZone;
        set
        {
            _timeViewport.SetTimeZone(value);
            InvalidateVisual();
        }
    }

    public static readonly StyledProperty<string> TimeframeDisplayNameProperty =
        AvaloniaProperty.Register<CandleChartControl, string>(
            nameof(TimeframeDisplayName),
            "1 minute");

    public string TimeframeDisplayName
    {
        get => GetValue(TimeframeDisplayNameProperty);
        private set => SetValue(TimeframeDisplayNameProperty, value);
    }

    public static readonly StyledProperty<string> CandleReadoutTextProperty =
        AvaloniaProperty.Register<CandleChartControl, string>(
            nameof(CandleReadoutText),
            string.Empty);

    public string CandleReadoutText
    {
        get => GetValue(CandleReadoutTextProperty);
        private set => SetValue(CandleReadoutTextProperty, value);
    }

    public static readonly StyledProperty<string> CandleOpenTextProperty =
        AvaloniaProperty.Register<CandleChartControl, string>(nameof(CandleOpenText), string.Empty);

    public string CandleOpenText
    {
        get => GetValue(CandleOpenTextProperty);
        private set => SetValue(CandleOpenTextProperty, value);
    }

    public static readonly StyledProperty<string> CandleHighTextProperty =
        AvaloniaProperty.Register<CandleChartControl, string>(nameof(CandleHighText), string.Empty);

    public string CandleHighText
    {
        get => GetValue(CandleHighTextProperty);
        private set => SetValue(CandleHighTextProperty, value);
    }

    public static readonly StyledProperty<string> CandleLowTextProperty =
        AvaloniaProperty.Register<CandleChartControl, string>(nameof(CandleLowText), string.Empty);

    public string CandleLowText
    {
        get => GetValue(CandleLowTextProperty);
        private set => SetValue(CandleLowTextProperty, value);
    }

    public static readonly StyledProperty<string> CandleCloseTextProperty =
        AvaloniaProperty.Register<CandleChartControl, string>(nameof(CandleCloseText), string.Empty);

    public string CandleCloseText
    {
        get => GetValue(CandleCloseTextProperty);
        private set => SetValue(CandleCloseTextProperty, value);
    }

    public static readonly StyledProperty<string> CandleVolumeTextProperty =
        AvaloniaProperty.Register<CandleChartControl, string>(nameof(CandleVolumeText), string.Empty);

    public string CandleVolumeText
    {
        get => GetValue(CandleVolumeTextProperty);
        private set => SetValue(CandleVolumeTextProperty, value);
    }

    public static readonly StyledProperty<string> CandleChangeTextProperty =
        AvaloniaProperty.Register<CandleChartControl, string>(nameof(CandleChangeText), string.Empty);

    public string CandleChangeText
    {
        get => GetValue(CandleChangeTextProperty);
        private set => SetValue(CandleChangeTextProperty, value);
    }

    public static readonly StyledProperty<IBrush> CandleReadoutBrushProperty =
        AvaloniaProperty.Register<CandleChartControl, IBrush>(
            nameof(CandleReadoutBrush),
            new SolidColorBrush(ChartPalette.Text));

    public IBrush CandleReadoutBrush
    {
        get => GetValue(CandleReadoutBrushProperty);
        private set => SetValue(CandleReadoutBrushProperty, value);
    }

    private static string? _defaultDataDirectoryOverride;
    private string _dataDirectory =
        _defaultDataDirectoryOverride ?? Path.Combine("data", "bin");
    private string _timeframeSlug = "1m";

    private string GetDataPath(string fileName)
        => Path.Combine(_dataDirectory, fileName);

    private string GetCandleDataPath(uint startYmd, uint endYmd)
        => GetDataPath(
            $"glbx-mdp3-{startYmd}-{endYmd}.ohlcv-{_timeframeSlug}.bin");

    internal static void Test_SetDefaultDataDirectory(string? path)
        => _defaultDataDirectoryOverride = path;

    internal bool SwitchTimeframe(
        string dataDirectory,
        string timeframeSlug,
        bool preserveReplayState = true,
        string? drawingContext = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeframeSlug);

        string fullDirectory = Path.GetFullPath(dataDirectory);
        if (!File.Exists(Path.Combine(fullDirectory, "_index.bin")))
            return false;
        if (!Directory.EnumerateFiles(
                fullDirectory,
                $"*.ohlcv-{timeframeSlug}.bin",
                SearchOption.TopDirectoryOnly).Any())
        {
            return false;
        }

        if (!preserveReplayState)
            ClearReplayState();

        bool preserveView = _ringCount > 0 && _xInited;
        int previousCandleDurationSeconds = GetActiveCandleDurationSeconds();
        double centerTimeSec = _centerTimeSec;
        double secondsPerPixel = _secondsPerPixel;
        double centerPrice = _centerPrice;
        double pricePerPixel = _pricePerPixel;
        bool yInited = _yInited;
        long centerTimestampNs = checked((long)Math.Round(
            centerTimeSec * MarketDataFormat.NanosecondsPerSecond,
            MidpointRounding.AwayFromZero));

        // Les caches de timeframe vivent dans d'autres répertoires : seul un
        // changement explicite de dataset (drawingContext) change le contexte des dessins.
        _manual.CancelInteraction();
        if (drawingContext is not null)
            _manual.SetContext(Path.GetFullPath(drawingContext));
        Dispose();
        _bins = null;
        _currentBinPath = null;
        _starts = Array.Empty<uint>();
        _ends = Array.Empty<uint>();
        _dataDirectory = fullDirectory;
        _timeframeSlug = timeframeSlug;
        TimeframeDisplayName = GetTimeframeDisplayName(timeframeSlug);
        InitializeFilesAndCandlesMode();
        if (preserveView && LoadAroundTimestamp(centerTimestampNs))
        {
            int newCandleDurationSeconds = GetActiveCandleDurationSeconds();
            Rect plot = GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));
            if (plot.Width > 0)
            {
                double previousVisibleCount = CandleWindowPolicy.GetVisibleCandleCount(
                    plot.Width,
                    previousCandleDurationSeconds,
                    secondsPerPixel);
                double requestedVisibleCount = CandleWindowPolicy.GetVisibleCandleCount(
                    plot.Width,
                    newCandleDurationSeconds,
                    secondsPerPixel);
                double resolvedVisibleCount =
                    CandleWindowPolicy.ResolveVisibleCountAfterTimeframeChange(
                        previousVisibleCount,
                        requestedVisibleCount,
                        newCandleDurationSeconds < previousCandleDurationSeconds);
                secondsPerPixel = CandleWindowPolicy.SecondsPerPixelForVisibleCount(
                    plot.Width,
                    newCandleDurationSeconds,
                    resolvedVisibleCount);
            }

            _centerTimeSec = centerTimeSec;
            _secondsPerPixel = secondsPerPixel;
            _centerPrice = centerPrice;
            _pricePerPixel = pricePerPixel;
            _xInited = true;
            _yInited = yInited;
        }
        InvalidateVisual();
        return _ringCount > 0;
    }

    private static string GetTimeframeDisplayName(string timeframeSlug)
    {
        return CandleIntervalSpec.TryParseSlug(timeframeSlug, out CandleIntervalSpec interval)
            ? interval.DisplayName
            : timeframeSlug;
    }

    private int GetActiveCandleDurationSeconds()
        => CandleIntervalSpec.TryParseSlug(_timeframeSlug, out CandleIntervalSpec interval)
            ? interval.Seconds
            : 60;

    private int GetLastDisplayedCandleIndex()
        => _replayState.FindLastIncludedIndex(_ringCount, RingTsAtLogical);

    private bool IsFormingInReplay(int index) =>
        _replayState.VisibleThroughTimestampNs is long cutoff &&
        cutoff - GetTs(index) < GetActiveCandleDurationSeconds() * MarketDataFormat.NanosecondsPerSecond - 1;

    private PriceActionCandle ReadMarketCandle(int index, bool closed)
    {
        const decimal scale = MarketDataFormat.FixedPointScale;
        return new(GetTs(index), GetO(index) / scale, GetH(index) / scale, GetL(index) / scale,
            GetC(index) / scale, GetV(index), closed);
    }

    internal PriceActionCandle[] CaptureClosedHistory()
    {
        int last = GetLastDisplayedCandleIndex();
        if (last >= 0 && IsFormingInReplay(last)) last--;
        var candles = new PriceActionCandle[last + 1];
        for (int i = 0; i <= last; i++) candles[i] = ReadMarketCandle(i, true);
        return candles;
    }

    /// <summary>
    /// Closed bars of the whole loaded contract file, read from the file and not from the
    /// display window, up to the last bar closed under the Replay cursor (the whole file
    /// without replay). Used by the fast backtest; falls back to the window without a file.
    /// </summary>
    internal PriceActionCandle[] CaptureClosedFileHistory()
    {
        var index = _uiCandleIndex;
        if (index == null || index.Count == 0) return CaptureClosedHistory();
        const decimal scale = MarketDataFormat.FixedPointScale;
        long duration = ActiveCandleDurationNanoseconds;
        long? cutoff = _replayState.VisibleThroughTimestampNs;
        var candles = new List<PriceActionCandle>(checked((int)index.Count));
        for (long i = 0; i < index.Count; i++)
        {
            var item = index.Read(i);
            if (cutoff is long through && through - item.Ts < duration - 1) break;
            candles.Add(new(item.Ts, item.O / scale, item.H / scale, item.L / scale, item.C / scale, item.V, true));
        }
        return [.. candles];
    }

    internal (PriceActionCandle? Current, PatternResult<bool> Result) EvaluateDisplayedPattern(
        CandleSequencePreview configuration, PatternPresetLibrary library)
    {
        int last = GetLastDisplayedCandleIndex();
        if (last < 0) return (null, new(null, "Aucune bougie affichée.", true));

        // A replay cutoff inside N must never expose the complete bar stored in the ring.
        long elapsed = _replayState.VisibleThroughTimestampNs is long cutoff
            ? cutoff - GetTs(last) : long.MaxValue;
        bool partial = IsFormingInReplay(last);
        long sourceInterval = _replayTimeline.SourceIntervalSeconds * MarketDataFormat.NanosecondsPerSecond;
        if (partial && (sourceInterval <= 0 || (elapsed + 1) % sourceInterval != 0 ||
            !TryGetPartialReplayCandle(last, out _)))
            return (null, new(null, "Bougie partielle indisponible en replay.", true));

        PriceActionCandle Read(int offset) => ReadMarketCandle(last - offset, offset != 0 || !partial);

        return (Read(0), PatternPreviewEvaluator.EvaluateMarket(configuration, library, last + 1, Read));
    }

    // =========================
    // Indicators (black-box)
    // =========================
    private readonly List<IGraphIndicator> _indicators = new();

    internal IReadOnlyList<string> Test_ActiveIndicatorNames =>
        _indicators.Select(indicator => indicator.Name).ToArray();

    private void InitializeIndicators() => _indicators.Clear();

    internal void SetGraphIndicators(IEnumerable<IGraphIndicator> indicators)
    {
        ArgumentNullException.ThrowIfNull(indicators);
        _indicators.Clear();
        _indicators.AddRange(indicators);
        RebuildIndicatorsFromRing();
        InvalidateVisual();
    }

    private void ResetIndicators()
    {
        for (int i = 0; i < _indicators.Count; i++)
            _indicators[i].Reset();
    }

    private void FeedIndicators(
        long ts,
        long open,
        long high,
        long low,
        long close,
        uint volume,
        byte sym)
    {
        for (int i = 0; i < _indicators.Count; i++)
        {
            if (!FollowsChart(_indicators[i])) continue;
            _indicators[i].OnCandle(
                ts,
                open,
                high,
                low,
                close,
                volume,
                sym,
                PriceScale);
        }
    }

    /// <summary>
    /// Optional strategy layer (markers, steps, positions) drawn above the indicators.
    /// Prices are in display units; the layer owns its data and never reads the ring.
    /// </summary>
    internal Action<DrawingContext, Rect, Func<long, double>, Func<decimal, double>>? StrategyLayer
    {
        get => _strategyLayer;
        set
        {
            _strategyLayer = value;
            InvalidateVisual();
        }
    }

    private Action<DrawingContext, Rect, Func<long, double>, Func<decimal, double>>? _strategyLayer;

    internal long ActiveCandleDurationNanoseconds =>
        checked(GetActiveCandleDurationSeconds() * MarketDataFormat.NanosecondsPerSecond);

    /// <summary>
    /// Centres the view on an instant without moving the replay cursor. When the
    /// instant is not in the loaded window, the bars around it are loaded from the
    /// contract file (the open one first); the price axis is then fitted to the
    /// visible bars. Returns false when no bar exists there or when the instant lies
    /// after the replay cursor.
    /// </summary>
    internal bool CenterOnTimestamp(long timestampNs)
    {
        if (_ringCount <= 0) return false;
        long? cutoff = _replayState.VisibleThroughTimestampNs;
        if (cutoff is long through && timestampNs > through) return false;
        if (!IsDisplayedInWindow(timestampNs))
        {
            if (!LoadAroundTimestamp(timestampNs, preferCurrentFile: true)) return false;
            // The replay cursor is kept: refresh its partial bar and indicators on the new window.
            if (cutoff is long kept) SetReplayCutoff(kept);
            if (!IsDisplayedInWindow(timestampNs)) return false;
        }

        _centerTimeSec = TsNsToEpochSeconds(timestampNs);
        _xInited = true;
        Rect plot = GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));
        if (plot.Width > 0 && plot.Height > 0)
        {
            AutoScaleYFromWindow(plot);
            _yInited = true;
        }
        else
        {
            _yInited = false; // fitted at the next render
        }
        InvalidateVisual();
        return true;
    }

    private bool IsDisplayedInWindow(long timestampNs)
    {
        int last = GetLastDisplayedCandleIndex();
        return _ringCount > 0 && last >= 0 && timestampNs >= RingTsAtLogical(0) &&
            timestampNs <= RingTsAtLogical(last) + ActiveCandleDurationNanoseconds;
    }

    /// <summary>
    /// True when the loaded window reaches the replay cursor (always true without replay).
    /// False after navigating back in history: the window then ends before the cursor.
    /// </summary>
    internal bool IsReplayCursorLoaded =>
        _replayState.VisibleThroughTimestampNs is not long cutoff ||
        (_ringCount > 0 && RingTsAtLogical(_ringCount - 1) + ActiveCandleDurationNanoseconds - 1 >= cutoff);

    /// <summary>Close time of the last closed bar under the replay cursor, if any.</summary>
    internal long? ReplayCutoffNanoseconds => _replayState.VisibleThroughTimestampNs;

    private void DrawIndicators(DrawingContext ctx, Rect plot)
    {
        _strategyLayer?.Invoke(ctx, plot, ts => WorldTimeToScreenX(TsNsToEpochSeconds(ts), plot),
            price => PriceToY((double)(price * MarketDataFormat.FixedPointScale), plot));
        for (int i = 0; i < _indicators.Count; i++)
        {
            _indicators[i].Render(
                ctx,
                plot,
                ts => WorldTimeToScreenX(TsNsToEpochSeconds(ts), plot),
                price => PriceToY(price, plot));
        }
    }

    // =========================
    // Ring buffer
    // =========================
    private int _ringHead;          // index physique du 1er élément logique
    private int _ringCount;         // nombre d’éléments valides dans le ring
    private long _ringFirstGlobalIdx; // index global fichier du 1er élément logique

    // =========================
    // Axis buffers (recyclage fixe)
    // =========================
    private const int MaxAxisTicks = 32;

    private readonly double[] _xTickTimes = new double[MaxAxisTicks];
    private readonly double[] _xTickPixels = new double[MaxAxisTicks];
    private int _xTickCount;
    private int _xTickStepSec;

    private readonly double[] _yTickPrices = new double[MaxAxisTicks];
    private readonly double[] _yTickPixels = new double[MaxAxisTicks];
    private int _yTickCount;
    private double _yTickStepPrice;


    // Pas dynamiques de l'axe X selon le zoom
    private static readonly int[] XAxisStepsSec =
    {
        60,          // 1m
        5 * 60,      // 5m
        15 * 60,     // 15m
        30 * 60,     // 30m
        60 * 60,     // 1h
        4 * 60 * 60, // 4h
        24 * 60 * 60 // 1d
    };


    // =========================
    // Params rendu
    // =========================
    private const double PriceScale = MarketDataFormat.FixedPointScale;

    private const double BodyMin = 3.0;
    private const double BodyMax = 250;

    private const double GapMinPx = 2.0;
    private const double GapMaxPx = 4.0;

    private static readonly ChartCandleWindowPolicy CandleWindowPolicy =
        ChartCandleWindowPolicy.Default;
    private const int InitialVisibleCandleCount =
        ChartCandleWindowPolicy.NormalVisibleCountValue;
    private const double InitialRightMarginFraction = 0.10;
    private const double InitialVerticalMarginFraction = 0.15;
    private const int WindowCount = ChartCandleWindowPolicy.LoadedCapacityValue;

    private const int UiFileRange = 3;
    private const int UiCandleRange = WindowCount / 2;
    // =========================
    // Interaction state
    // =========================
    private bool _isPanning;
    private bool _isZoomingX;
    private bool _isZoomingY;
    private Point _lastPoint;
    private double _yZoomAnchorPrice;
    private double _yZoomAnchorT;
    private double _xZoomAnchorTime;
    private double _xZoomAnchorT;

    // =========================
    // View state
    // =========================
    private double _centerTimeSec
    {
        get => _timeViewport.CenterTimeSec;
        set => _timeViewport.SetCenter(value);
    }

    private double _secondsPerPixel
    {
        get => _timeViewport.SecondsPerPixel;
        set => _timeViewport.SetScale(value);
    }
    private double _centerPrice;
    private double _pricePerPixel;
    private double _visibleMinPrice;
    private double _visibleMaxPrice;

    // =========================
    // Window data (zéro alloc)
    // =========================
    private readonly long[] _ts = new long[WindowCount];
    private readonly long[] _o = new long[WindowCount];
    private readonly long[] _h = new long[WindowCount];
    private readonly long[] _l = new long[WindowCount];
    private readonly long[] _c = new long[WindowCount];
    private readonly uint[] _v = new uint[WindowCount];

    // NOTE: SymbolSize vient de MmapCandleFile (déclaré dans fichier 2)
    private byte[] _sym = new byte[WindowCount * MmapCandleFile.SymbolSize];

    private MmapCandleFile? _file;
    private long _fileCount;

    private long _windowStart; // index global (dans le fichier) du début de lecture brute
    private int _windowLoaded;

    private bool _loadedOnce;
    private bool _xInited;
    private bool _yInited;

    private bool _reloadInProgress;
    private long _lastReloadStart = -1;

    private DispatcherTimer? _edgeTimer;


    private int _currentIdx = -1;
    private const int LoadStartTail = 5000; // "read un peu avant la fin"
    private MmapCandleFile? _fM2, _fM1, _f0, _fP1, _fP2;
    private int _iM2 = -1, _iM1 = -1, _i0 = -1, _iP1 = -1, _iP2 = -1;


    public CandleChartControl()
    {
        Focusable = true;
        InitializeIndicators();
        _snapSource = new SnapSource(this);
        _snapTimestampToX = SnapTimestampToX;
        _snapPriceToY = SnapPriceToY;
        _manualToPixel = point => ManualToPixel(point, _snapPlot);
        _manualMenuBuilder = new ManualObjectMenu(_manual, this, obj => DeleteSelectedManualObject(obj));
        _manual.SetContext(Path.GetFullPath(_dataDirectory));
        _manual.Changed += OnManualChanged;
        AddHandler(ContextRequestedEvent, OnManualContextRequested, RoutingStrategies.Tunnel);
    }

    private uint[] _starts = Array.Empty<uint>();
    private uint[] _ends = Array.Empty<uint>();


    // =========================
    // Attach / detach
    // =========================
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachManualKeyHost();

        if (_loadedOnce) return;
        _loadedOnce = true;

        InitializeFilesAndCandlesMode();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachManualKeyHost();
        _modifiers.Reset();

        Dispose();
    }

    public void Dispose()
    {
        _manualSnap = null;
        _manual.CancelInteraction();

        _edgeTimer?.Stop();
        _edgeTimer = null;

        DisposeSlot(ref _fM2, ref _iM2);
        DisposeSlot(ref _fM1, ref _iM1);
        DisposeSlot(ref _f0, ref _i0);
        DisposeSlot(ref _fP1, ref _iP1);
        DisposeSlot(ref _fP2, ref _iP2);

        _file?.Dispose();
        _file = null;

        _uiCandleIndex?.Dispose();
        _uiCandleIndex = null;
        _uiFileIndex?.Dispose();
        _uiFileIndex = null;
        _uiCandleStep = null;
        _uiFileStep = null;

        _replayTimeline.Dispose();
        ReleaseBaseSource();
        _rectangleSession = null;
        _rectangleBrushes.Clear();

        ResetNextNavigationState();
        ResetPreviousNavigationState();
        _uiLastCandleCursorByFile.Clear();
        RingClear();
    }

}
