using Avalonia;
using Avalonia.Media;
using MarketData.Core;
using System;
using System.Collections.Immutable;
using System.Globalization;

namespace BacktestApp.Controls;

/// <summary>Prolongement horizontal des niveaux au-delà des deux points d'ancrage.</summary>
[Flags]
internal enum FibonacciExtension
{
    None = 0,
    Left = 1,
    Right = 2,
    Both = Left | Right
}

internal enum FibonacciLabelHorizontal { Left, Center, Right }

internal enum FibonacciLabelVertical { Above, Middle, Below }

/// <summary>
/// Niveau Fibonacci : ratio (négatif ou supérieur à 1 acceptés), visibilité, trait,
/// opacité du trait et affichage du ratio et du prix. Immuable.
/// </summary>
internal sealed record FibonacciLevel(
    double Ratio,
    bool Enabled,
    ManualStroke Stroke,
    double Opacity = 1,
    bool ShowRatio = true,
    bool ShowPrice = true)
{
    public static bool IsValidRatio(double ratio) => double.IsFinite(ratio) && Math.Abs(ratio) <= 100;

    public static string FormatRatio(double ratio) => ratio.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Lit un ratio saisi (point ou virgule décimale) ; refuse un ratio vide, non fini ou hors ±100.</summary>
    public static bool TryParseRatio(string? text, out double ratio)
    {
        ratio = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out ratio)
               && IsValidRatio(ratio);
    }
}

/// <summary>
/// Paramètres d'un Fibonacci : niveaux et réglages globaux (prolongement, remplissage,
/// libellés, ligne de tendance, inversion). Immuable : toute modification crée une
/// nouvelle instance, ce qui invalide les caches dérivés de l'objet.
/// </summary>
internal sealed record FibonacciStyle(
    ImmutableArray<FibonacciLevel> Levels,
    FibonacciExtension Extension,
    bool FillBetweenLevels,
    double FillOpacity,
    FibonacciLabelHorizontal LabelHorizontal,
    FibonacciLabelVertical LabelVertical,
    bool ShowTrendLine,
    ManualStroke TrendLineStroke,
    bool Reversed)
{
    public static readonly double[] DefaultRatios = { 0, 0.236, 0.382, 0.5, 0.618, 0.705, 0.786, 1 };

    private static readonly Color[] DefaultColors =
    {
        Color.FromRgb(0x9A, 0xA5, 0xB1), Color.FromRgb(0xFF, 0x5C, 0x5C),
        Color.FromRgb(0xFF, 0x8A, 0x3D), Color.FromRgb(0x3D, 0xD6, 0x8C),
        Color.FromRgb(0x26, 0xA6, 0x9A), Color.FromRgb(0x4D, 0xA3, 0xFF),
        Color.FromRgb(0x5C, 0x6B, 0xC0), Color.FromRgb(0x9A, 0xA5, 0xB1)
    };

    public static readonly ImmutableArray<FibonacciLevel> DefaultLevels = BuildDefaultLevels();

    public static readonly FibonacciStyle Default = new(
        DefaultLevels,
        FibonacciExtension.None,
        FillBetweenLevels: true,
        FillOpacity: 0.1,
        FibonacciLabelHorizontal.Left,
        FibonacciLabelVertical.Above,
        ShowTrendLine: true,
        new ManualStroke(Color.FromRgb(0x9A, 0xA5, 0xB1), 1, StrokePattern.Dashed),
        Reversed: false);

    private static ImmutableArray<FibonacciLevel> BuildDefaultLevels()
    {
        var builder = ImmutableArray.CreateBuilder<FibonacciLevel>(DefaultRatios.Length);
        for (int i = 0; i < DefaultRatios.Length; i++)
            builder.Add(new FibonacciLevel(DefaultRatios[i], true, new ManualStroke(DefaultColors[i], 1, StrokePattern.Solid)));
        return builder.MoveToImmutable();
    }

    /// <summary>Couleur d'un nouveau niveau personnalisé : celle de la palette par défaut, cyclée.</summary>
    public static Color ColorForNewLevel(int count) => DefaultColors[count % DefaultColors.Length];
}

/// <summary>
/// Fibonacci Retracement : deux points d'ancrage (plage de prix et plage temporelle)
/// constituent la seule géométrie ; les prix des niveaux en sont toujours dérivés et
/// donc recalculés dès qu'un ancrage change. Convention TradingView : le niveau 0 est
/// au second point, le niveau 1 au premier ; l'inversion échange ces références.
/// </summary>
internal sealed class ManualFibonacci : ManualObject, IManualLockable
{
    public const int FirstAnchor = 0, SecondAnchor = 1;

    private FibonacciStyle _style = FibonacciStyle.Default;

    // Caches dérivés (aucune allocation au rendu tant que ancrages et style sont inchangés).
    private FibonacciStyle? _orderStyle;
    private int[] _drawOrder = Array.Empty<int>();
    private (ChartPoint First, ChartPoint Second, FibonacciStyle? Style) _labelKey;
    private string[] _labels = Array.Empty<string>();

    public ManualFibonacci(
        Guid id,
        string contextKey,
        ChartPoint first,
        ChartPoint second,
        long createdAtDataTimestampNs,
        int priceDecimals = 2)
        : base(id, contextKey)
    {
        First = first;
        Second = second;
        CreatedAtDataTimestampNs = createdAtDataTimestampNs;
        PriceDecimals = Math.Clamp(priceDecimals, 0, 9);
    }

    public ChartPoint First { get; private set; }
    public ChartPoint Second { get; private set; }

    /// <summary>Décimales d'affichage des prix (grille de cotation de l'instrument).</summary>
    public int PriceDecimals { get; }

    public FibonacciStyle Style
    {
        get => _style;
        set => _style = value ?? throw new ArgumentNullException(nameof(value));
    }

    public bool IsLocked { get; set; }

    public override ManualDrawingKind Kind => ManualDrawingKind.Fibonacci;
    public override int ControlPointCount => 2;
    public override ChartPoint ControlPoint(int index) => index switch
    {
        FirstAnchor => First,
        SecondAnchor => Second,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    public long StartTimestampNs => Math.Min(First.TimestampNs, Second.TimestampNs);
    public long EndTimestampNs => Math.Max(First.TimestampNs, Second.TimestampNs);

    /// <summary>Haussier si le second ancrage (niveau 0 hors inversion) est au-dessus du premier.</summary>
    public bool IsBullish => Second.PriceFixed > First.PriceFixed;

    /// <summary>Plage de prix et plage temporelle non nulles.</summary>
    public override bool IsGeometryValid =>
        First.PriceFixed != Second.PriceFixed && First.TimestampNs != Second.TimestampNs;

    /// <summary>
    /// Prix (virgule fixe) d'un ratio : 0 au second ancrage, 1 au premier, linéaire
    /// au-delà (ratios négatifs ou supérieurs à 1). L'inversion échange les références.
    /// </summary>
    public long PriceFixedAt(double ratio)
    {
        (long zero, long one) = Style.Reversed
            ? (First.PriceFixed, Second.PriceFixed)
            : (Second.PriceFixed, First.PriceFixed);
        return zero + (long)Math.Round((one - zero) * ratio, MidpointRounding.AwayFromZero);
    }

    public double PriceAt(double ratio) => PriceFixedAt(ratio) / (double)MarketDataFormat.FixedPointScale;

    public override void Reshape(ChartPoint first, ChartPoint second)
    {
        First = first;
        Second = second;
    }

    public override IManualDrag BeginDrag(int controlPoint) => new Drag(this, controlPoint);

    public override IManualDrag BeginMove(ChartPoint grab)
    {
        (ChartPoint first, ChartPoint second) = (First, Second);
        return new Translation(
            grab,
            (t, p) => Reshape(
                new ChartPoint(first.TimestampNs + t, first.PriceFixed + p),
                new ChartPoint(second.TimestampNs + t, second.PriceFixed + p)),
            () => Reshape(first, second));
    }

    private sealed class Drag(ManualFibonacci fib, int index) : IManualDrag
    {
        private readonly ChartPoint _origin = fib.ControlPoint(index);

        public bool Move(ChartPoint point)
        {
            Set(point);
            return true;
        }

        public void Cancel() => Set(_origin);

        private void Set(ChartPoint point)
        {
            if (index == FirstAnchor) fib.First = point;
            else fib.Second = point;
        }
    }

    /// <summary>
    /// Indices des niveaux actifs triés par prix croissant de ratio : ordre des bandes de
    /// remplissage. Recalculé seulement lorsque le style change.
    /// </summary>
    public ReadOnlySpan<int> EnabledLevelOrder
    {
        get
        {
            if (!ReferenceEquals(_orderStyle, _style))
            {
                ImmutableArray<FibonacciLevel> levels = _style.Levels;
                int count = 0;
                for (int i = 0; i < levels.Length; i++) if (levels[i].Enabled) count++;
                var order = new int[count];
                for (int i = 0, k = 0; i < levels.Length; i++) if (levels[i].Enabled) order[k++] = i;
                Array.Sort(order, (a, b) => levels[a].Ratio.CompareTo(levels[b].Ratio));
                _drawOrder = order;
                _orderStyle = _style;
            }
            return _drawOrder;
        }
    }

    /// <summary>
    /// Libellé d'un niveau (« 0.618 (17 250.25) ») selon ses options ; vide si rien n'est
    /// affiché. Les chaînes ne sont reconstruites que si ancrages ou style ont changé.
    /// </summary>
    public string LevelLabel(int index)
    {
        if (_labelKey.First != First || _labelKey.Second != Second || !ReferenceEquals(_labelKey.Style, _style))
        {
            ImmutableArray<FibonacciLevel> levels = _style.Levels;
            var labels = new string[levels.Length];
            for (int i = 0; i < levels.Length; i++) labels[i] = BuildLabel(levels[i]);
            _labels = labels;
            _labelKey = (First, Second, _style);
        }
        return _labels[index];
    }

    private string BuildLabel(FibonacciLevel level)
    {
        string ratio = level.ShowRatio ? FibonacciLevel.FormatRatio(level.Ratio) : string.Empty;
        if (!level.ShowPrice) return ratio;
        string price = FormatPrice(PriceFixedAt(level.Ratio));
        return ratio.Length == 0 ? price : $"{ratio} ({price})";
    }

    public string FormatPrice(long priceFixed)
    {
        decimal price = priceFixed / (decimal)MarketDataFormat.FixedPointScale;
        return price.ToString(PriceDecimals == 0 ? "0" : "0." + new string('0', PriceDecimals), CultureInfo.InvariantCulture);
    }

    // ---- Sélection ----------------------------------------------------------
    /// <summary>
    /// Trait : un niveau actif (prolongé à l'infini du côté demandé) ou la ligne de tendance
    /// visible. Intérieur : la zone des niveaux lorsque le remplissage est affiché.
    /// </summary>
    public override ManualHitKind HitTest(Point pixel, Func<ChartPoint, Point> toPixel)
    {
        Point a = toPixel(First), b = toPixel(Second);
        double left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X);
        FibonacciStyle style = _style;
        double hitLeft = style.Extension.HasFlag(FibonacciExtension.Left) ? double.NegativeInfinity : left;
        double hitRight = style.Extension.HasFlag(FibonacciExtension.Right) ? double.PositiveInfinity : right;

        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        ImmutableArray<FibonacciLevel> levels = style.Levels;
        for (int i = 0; i < levels.Length; i++)
        {
            FibonacciLevel level = levels[i];
            if (!level.Enabled) continue;
            double y = toPixel(new ChartPoint(First.TimestampNs, PriceFixedAt(level.Ratio))).Y;
            minY = Math.Min(minY, y);
            maxY = Math.Max(maxY, y);
            double tolerance = Math.Max(ChartInteractionMetrics.ObjectHitTolerancePx, level.Stroke.Thickness / 2 + 3);
            if (Math.Abs(pixel.Y - y) <= tolerance && pixel.X >= hitLeft - tolerance && pixel.X <= hitRight + tolerance)
                return ManualHitKind.Stroke;
        }

        if (style.ShowTrendLine)
        {
            double tolerance = Math.Max(ChartInteractionMetrics.ObjectHitTolerancePx, style.TrendLineStroke.Thickness / 2 + 3);
            if (ManualDrawingController.DistanceToSegment(pixel, a, b) <= tolerance) return ManualHitKind.Stroke;
        }

        bool inside = style.FillBetweenLevels && style.FillOpacity > 0 && minY <= maxY &&
                      pixel.Y >= minY && pixel.Y <= maxY && pixel.X >= hitLeft && pixel.X <= hitRight;
        return inside ? ManualHitKind.Interior : ManualHitKind.None;
    }
}
