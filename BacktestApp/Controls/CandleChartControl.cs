using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DatasetTool;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BacktestApp.Indicators;
using Avalonia.Media;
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
            new SolidColorBrush(Color.FromRgb(0x7C, 0x7C, 0x7C)));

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

    internal bool SwitchTimeframe(string dataDirectory, string timeframeSlug)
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

        bool preserveView = _ringCount > 0 && _xInited;
        double centerTimeSec = _centerTimeSec;
        double secondsPerPixel = _secondsPerPixel;
        double centerPrice = _centerPrice;
        double pricePerPixel = _pricePerPixel;
        bool yInited = _yInited;
        long centerTimestampNs = checked((long)Math.Round(
            centerTimeSec * 1_000_000_000.0,
            MidpointRounding.AwayFromZero));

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

    // =========================
    // Indicators (black-box)
    // =========================
    private readonly List<IGraphIndicator> _indicators = new();

    private void InitializeIndicators()
    {
        _indicators.Clear();

        _indicators.Add(new SessionHighLowIndicator(
            "Asian",
            new TimeSpan(1, 0, 0),
            new TimeSpan(5, 0, 0),
            new SolidColorBrush(Color.FromArgb(24, 19, 78, 195)),
            new Pen(new SolidColorBrush(Color.FromArgb(155, 19, 78, 195)), 1.2)));

        _indicators.Add(new SessionHighLowIndicator(
            "London",
            new TimeSpan(7, 0, 0),
            new TimeSpan(10, 0, 0),
            new SolidColorBrush(Color.FromArgb(23, 8, 153, 130)),
            new Pen(new SolidColorBrush(Color.FromArgb(150, 8, 153, 130)), 1.2)));

        _indicators.Add(new SessionHighLowIndicator(
            "NY AM",
            new TimeSpan(13, 30, 0),
            new TimeSpan(16, 0, 0),
            new SolidColorBrush(Color.FromArgb(22, 19, 78, 195)),
            new Pen(new SolidColorBrush(Color.FromArgb(145, 19, 78, 195)), 1.2)));

        _indicators.Add(new SessionHighLowIndicator(
            "Between London - NY AM",
            new TimeSpan(10, 0, 0),
            new TimeSpan(13, 30, 0),
            new SolidColorBrush(Color.FromArgb(18, 242, 54, 69)),
            new Pen(new SolidColorBrush(Color.FromArgb(125, 242, 54, 69)), 1.2)));

        _indicators.Add(new SessionHighLowIndicator(
            "Traverse la nuit",
            new TimeSpan(22, 0, 0),
            new TimeSpan(3, 0, 0),
            new SolidColorBrush(Color.FromArgb(18, 124, 124, 124)),
            new Pen(new SolidColorBrush(Color.FromArgb(120, 124, 124, 124)), 1.2)));

        //_indicators.Add(new SessionHighLowIndicator(
        //    "Silver Bullet",
        //    new TimeSpan(21, 0, 0),
        //    new TimeSpan(22, 0, 0),
        //    new SolidColorBrush(Color.FromArgb(20, 0, 0, 255)),
        //    new Pen(new SolidColorBrush(Color.FromArgb(255, 0, 0, 255)), 2)));


        //_indicators.Add(new FvgIndicator("FVG"));

        //_indicators.Add(new LiquidityLevelsIndicator("ICT Liquidity"));

        _indicators.Add(new SilverBulletIfvgTargetIndicator());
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

    private void DrawIndicators(DrawingContext ctx, Rect plot)
    {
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
    private const double PriceScale = 1_000_000_000.0;

    private const double BodyMin = 3.0;
    private const double BodyMax = 250;

    private const double GapMinPx = 2.0;
    private const double GapMaxPx = 4.0;

    private const int VisibleCount = 500;
    private const int WindowCount = VisibleCount * 4; // divided by 4 to get candle in view

    private const int UiFileRange = 3;
    private const int UiCandleRange = (WindowCount - 1) / 2;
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
    private double _centerTimeSec;         // epoch seconds
    private double _secondsPerPixel = 0.5; // zoom X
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
    }

    private uint[] _starts = Array.Empty<uint>();
    private uint[] _ends = Array.Empty<uint>();


    // =========================
    // Attach / detach
    // =========================
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        if (_loadedOnce) return;
        _loadedOnce = true;

        InitializeFilesAndCandlesMode();
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        Dispose();
    }

    public void Dispose()
    {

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

        ResetNextNavigationState();
        ResetPreviousNavigationState();
        RingClear();
    }

}
