using Avalonia;
using Avalonia.Media;
using MarketData.Core;
using System;

namespace BacktestApp.Controls;

internal enum RiskRewardDirection
{
    Long,
    Short
}

/// <summary>Valeurs par défaut de création du RR, centralisées.</summary>
internal static class RiskRewardDefaults
{
    public const int StopLossTicks = 25;
    public const int TakeProfitTicks = 25;

    /// <summary>Largeur initiale en intervalles de bougies du timeframe affiché.</summary>
    public const int WidthInCandles = 10;

    public static readonly ManualFill GainFill = new(Color.FromRgb(0x2E, 0xB8, 0x6B), 0.18);
    public static readonly ManualFill LossFill = new(Color.FromRgb(0xE5, 0x48, 0x4D), 0.18);
    public static readonly ManualStroke EntryStroke = new(Color.FromRgb(0xFF, 0xFF, 0xFF), 1, StrokePattern.Solid);
}

/// <summary>
/// Réglages fournis par le graphique au moment de la création des objets :
/// instrument affiché, largeur temporelle initiale, quantité et direction.
/// </summary>
internal sealed record ManualCreationSettings(
    FuturesInstrument Instrument,
    long DefaultWidthNs,
    int DefaultQuantity = 1,
    RiskRewardDirection DefaultDirection = RiskRewardDirection.Long)
{
    public bool CanCreateRiskReward => Instrument.HasValidTickSize && DefaultWidthNs > 0 && DefaultQuantity > 0;

    public string? RiskRewardRefusal =>
        !Instrument.HasValidTickSize
            ? $"RR: a valid tick size is required for {Instrument.Symbol} (default stop/target = {RiskRewardDefaults.StopLossTicks} ticks)"
            : DefaultWidthNs <= 0 ? "RR: initial width unavailable" : null;
}

/// <summary>
/// Position potentielle Risk/Reward : objet manuel à part entière, indépendant du
/// Rectangle. Source unique de vérité : limites temporelles, trois niveaux de prix
/// (entrée, stop, objectif), direction, quantité et verrouillage du ratio. Hauteur,
/// distances, ticks, ratio et montants sont toujours dérivés. Ne déclenche aucun ordre.
/// </summary>
internal sealed class ManualRiskReward : ManualObject, IManualLabeled
{
    // Indices : coins comme le Rectangle (0 haut-gauche, 1 haut-droite, 2 bas-gauche, 3 bas-droite), 4 = entrée.
    public const int TopLeft = 0, TopRight = 1, BottomLeft = 2, BottomRight = 3, EntryHandle = 4;

    public ManualRiskReward(Guid id, string contextKey, ManualCreationSettings settings, ChartPoint entry)
        : base(id, contextKey)
    {
        Instrument = settings.Instrument;
        Direction = settings.DefaultDirection;
        Quantity = settings.DefaultQuantity;
        DefaultWidthNs = settings.DefaultWidthNs;
        PlaceAt(entry);
    }

    public FuturesInstrument Instrument { get; }
    public long DefaultWidthNs { get; }

    public long StartTimestampNs { get; private set; }
    public long EndTimestampNs { get; private set; }
    public long EntryFixed { get; private set; }
    public long StopLossFixed { get; private set; }
    public long TakeProfitFixed { get; private set; }
    public RiskRewardDirection Direction { get; private set; }

    private int _quantity = 1;
    public int Quantity
    {
        get => _quantity;
        set => _quantity = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    /// <summary>Ratio cible mémorisé au verrouillage (valeur exacte, jamais l'affichage arrondi) ; nul si déverrouillé.</summary>
    public double? LockedRiskRewardRatio { get; private set; }
    public bool IsRiskRewardLocked => LockedRiskRewardRatio.HasValue;

    // Propriétés graphiques propres à cet objet (instances immuables). Le RR n'a pas de contour.
    public ManualFill GainFill { get; set; } = RiskRewardDefaults.GainFill;
    public ManualFill LossFill { get; set; } = RiskRewardDefaults.LossFill;
    public ManualStroke EntryStroke { get; set; } = RiskRewardDefaults.EntryStroke;
    public Color LabelColor { get; set; } = Colors.White;
    public ManualText Text { get; set; } = ManualText.Default;

    public override ManualDrawingKind Kind => ManualDrawingKind.RiskReward;
    public override int ControlPointCount => 5;

    // ---- Grandeurs dérivées -------------------------------------------------
    public long HighFixed => Math.Max(StopLossFixed, TakeProfitFixed);
    public long LowFixed => Math.Min(StopLossFixed, TakeProfitFixed);
    public long DurationNs => EndTimestampNs - StartTimestampNs;
    public long RiskFixed => Math.Abs(EntryFixed - StopLossFixed);
    public long RewardFixed => Math.Abs(TakeProfitFixed - EntryFixed);
    public decimal RiskDistance => RiskFixed / (decimal)MarketDataFormat.FixedPointScale;
    public decimal RewardDistance => RewardFixed / (decimal)MarketDataFormat.FixedPointScale;
    public decimal RiskTicks => Instrument.Ticks(RiskFixed);
    public decimal RewardTicks => Instrument.Ticks(RewardFixed);
    public double RiskRewardRatio => RiskFixed == 0 ? double.NaN : RewardFixed / (double)RiskFixed;
    public decimal? PotentialLoss => Instrument.Money(RiskTicks, Quantity);
    public decimal? PotentialGain => Instrument.Money(RewardTicks, Quantity);
    public string Currency => Instrument.Currency;

    /// <summary>Vrai si le ratio réellement représenté s'écarte du ratio verrouillé (écart de cotation).</summary>
    public bool RatioDeviatesFromLock =>
        LockedRiskRewardRatio is double target && Math.Abs(RiskRewardRatio - target) > 1e-9 * Math.Max(1, target);

    /// <summary>Direction, ordre des niveaux, durée et distances d'au moins un tick.</summary>
    public override bool IsGeometryValid
    {
        get
        {
            if (DurationNs <= 0) return false;
            long tick = Instrument.TickSizeFixed;
            return Direction == RiskRewardDirection.Long
                ? StopLossFixed + tick <= EntryFixed && EntryFixed + tick <= TakeProfitFixed
                : TakeProfitFixed + tick <= EntryFixed && EntryFixed + tick <= StopLossFixed;
        }
    }

    public override ChartPoint ControlPoint(int index) => index switch
    {
        TopLeft => new ChartPoint(StartTimestampNs, HighFixed),
        TopRight => new ChartPoint(EndTimestampNs, HighFixed),
        BottomLeft => new ChartPoint(StartTimestampNs, LowFixed),
        BottomRight => new ChartPoint(EndTimestampNs, LowFixed),
        EntryHandle => new ChartPoint(StartTimestampNs + DurationNs / 2, EntryFixed),
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    // ---- Création et modifications métier -----------------------------------
    /// <summary>
    /// Positionne l'objet par son prix d'entrée (limite gauche) avec les distances
    /// par défaut en ticks. Utilisé par l'aperçu qui suit la souris.
    /// </summary>
    public void PlaceAt(ChartPoint entry)
    {
        long tick = Instrument.TickSizeFixed;
        EntryFixed = Instrument.Quantize(entry.PriceFixed);
        long risk = checked(RiskRewardDefaults.StopLossTicks * tick);
        long reward = checked(RiskRewardDefaults.TakeProfitTicks * tick);
        StartTimestampNs = entry.TimestampNs;
        EndTimestampNs = checked(entry.TimestampNs + DefaultWidthNs);
        SetLevels(risk, reward);
    }

    /// <summary>
    /// RR d'affichage construit depuis des niveaux déjà calculés (déclencheur d'une stratégie) :
    /// mêmes distances, ticks, ratio et montants que l'outil manuel, sans aucun ordre. Les prix ne
    /// sont pas réalignés ; un stop ou un objectif du mauvais côté reste visible tel quel.
    /// </summary>
    internal static ManualRiskReward FromLevels(FuturesInstrument instrument, RiskRewardDirection direction, int quantity,
        long startNs, long endNs, long entryFixed, long stopFixed, long targetFixed)
    {
        var rr = new ManualRiskReward(Guid.NewGuid(), "strategy", new ManualCreationSettings(instrument,
            Math.Max(1, endNs - startNs), Math.Max(1, quantity), direction), new ChartPoint(startNs, entryFixed));
        rr.EntryFixed = entryFixed;
        rr.StopLossFixed = stopFixed;
        rr.TakeProfitFixed = targetFixed;
        return rr;
    }

    /// <summary>Le RR n'a qu'un point de création : le second est ignoré.</summary>
    public override void Reshape(ChartPoint first, ChartPoint second) => PlaceAt(first);

    private void SetLevels(long riskFixed, long rewardFixed)
    {
        if (Direction == RiskRewardDirection.Long)
        {
            StopLossFixed = EntryFixed - riskFixed;
            TakeProfitFixed = EntryFixed + rewardFixed;
        }
        else
        {
            StopLossFixed = EntryFixed + riskFixed;
            TakeProfitFixed = EntryFixed - rewardFixed;
        }
    }

    /// <summary>
    /// Change la direction en conservant entrée, distances (donc ratio), verrouillage et
    /// limites temporelles ; stop et objectif passent de l'autre côté de l'entrée.
    /// </summary>
    public void ChangeDirection(RiskRewardDirection direction)
    {
        if (direction == Direction) return;
        long risk = RiskFixed, reward = RewardFixed;
        Direction = direction;
        SetLevels(risk, reward);
    }

    /// <summary>
    /// Verrouille le ratio actuel (valeur exacte) sans toucher aux niveaux, ou
    /// déverrouille en conservant les niveaux courants.
    /// </summary>
    public void SetRatioLocked(bool locked) =>
        LockedRiskRewardRatio = locked && RiskFixed > 0 ? RiskRewardRatio : null;

    // ---- Manipulation -------------------------------------------------------
    public override IManualDrag BeginDrag(int controlPoint) => new Drag(this, controlPoint);

    /// <summary>Translation de l'objet entier ; le décalage de prix reste un multiple du tick.</summary>
    public override IManualDrag BeginMove(ChartPoint grab)
    {
        (long s, long e, long entry, long sl, long tp) =
            (StartTimestampNs, EndTimestampNs, EntryFixed, StopLossFixed, TakeProfitFixed);
        long tick = Instrument.TickSizeFixed;
        return new Translation(
            grab,
            (t, p) =>
            {
                StartTimestampNs = s + t;
                EndTimestampNs = e + t;
                EntryFixed = entry + p;
                StopLossFixed = sl + p;
                TakeProfitFixed = tp + p;
            },
            () =>
            {
                (StartTimestampNs, EndTimestampNs) = (s, e);
                (EntryFixed, StopLossFixed, TakeProfitFixed) = (entry, sl, tp);
            },
            dp => (long)Math.Round(dp / (double)tick, MidpointRounding.AwayFromZero) * tick);
    }

    /// <summary>Niveau (stop ou objectif) que possède un coin : le haut est l'objectif d'un Long, le stop d'un Short.</summary>
    private bool CornerOwnsTakeProfit(int corner) =>
        (corner is TopLeft or TopRight) == (Direction == RiskRewardDirection.Long);

    private sealed class Drag(ManualRiskReward rr, int index) : IManualDrag
    {
        private readonly long _start = rr.StartTimestampNs;
        private readonly long _end = rr.EndTimestampNs;
        private readonly long _entry = rr.EntryFixed;
        private readonly long _stop = rr.StopLossFixed;
        private readonly long _target = rr.TakeProfitFixed;

        // Référence stable pendant tout le geste : jamais recalculée depuis un résultat arrondi.
        private readonly double? _lockedRatio = rr.LockedRiskRewardRatio;
        private readonly long _anchorTime = index is TopLeft or BottomLeft ? rr.EndTimestampNs : rr.StartTimestampNs;

        public bool Move(ChartPoint point) =>
            index == EntryHandle ? MoveEntry(point.PriceFixed) : MoveCorner(index, point);

        public void Cancel()
        {
            rr.StartTimestampNs = _start;
            rr.EndTimestampNs = _end;
            rr.EntryFixed = _entry;
            rr.StopLossFixed = _stop;
            rr.TakeProfitFixed = _target;
        }

        private bool MoveEntry(long requestedPrice)
        {
            long tick = rr.Instrument.TickSizeFixed;
            long price = rr.Instrument.Quantize(requestedPrice);
            if (_lockedRatio is not null)
            {
                // Verrouillé : les trois niveaux se déplacent de la même distance.
                long delta = price - _entry;
                rr.EntryFixed = price;
                rr.StopLossFixed = _stop + delta;
                rr.TakeProfitFixed = _target + delta;
                return true;
            }
            long min = Math.Min(_stop, _target) + tick;
            long max = Math.Max(_stop, _target) - tick;
            long clamped = Math.Clamp(price, min, max);
            rr.EntryFixed = clamped;
            return clamped == price;
        }

        private bool MoveCorner(int corner, ChartPoint point)
        {
            // Horizontal : la limite opposée reste fixe, la normalisation évite toute largeur négative.
            rr.StartTimestampNs = Math.Min(_anchorTime, point.TimestampNs);
            rr.EndTimestampNs = Math.Max(_anchorTime, point.TimestampNs);

            long tick = rr.Instrument.TickSizeFixed;
            bool isTakeProfit = rr.CornerOwnsTakeProfit(corner);
            bool above = (rr.Direction == RiskRewardDirection.Long) == isTakeProfit;   // niveau au-dessus de l'entrée
            long level = rr.Instrument.Quantize(point.PriceFixed);
            long clamped = above ? Math.Max(level, _entry + tick) : Math.Min(level, _entry - tick);
            bool exact = clamped == level;

            long distance = Math.Abs(clamped - _entry);
            long otherDistance;
            if (_lockedRatio is double ratio)
            {
                // Entrée fixe ; l'autre extrémité découle du ratio verrouillé (réel, pas arrondi).
                decimal ticks = distance / (decimal)tick;
                decimal otherTicks = isTakeProfit ? ticks / (decimal)ratio : ticks * (decimal)ratio;
                otherDistance = Math.Max(1, (long)Math.Round(otherTicks, MidpointRounding.AwayFromZero)) * tick;
            }
            else
            {
                otherDistance = isTakeProfit ? Math.Abs(_stop - _entry) : Math.Abs(_target - _entry);
            }

            rr.EntryFixed = _entry;
            long risk = isTakeProfit ? otherDistance : distance;
            long reward = isTakeProfit ? distance : otherDistance;
            rr.SetLevels(risk, reward);
            return exact;
        }
    }

    // ---- Sélection ----------------------------------------------------------
    private Rect OuterRect(Func<ChartPoint, Point> toPixel) =>
        new(toPixel(ControlPoint(TopLeft)), toPixel(ControlPoint(BottomRight)));

    private double EntryY(Func<ChartPoint, Point> toPixel) =>
        toPixel(new ChartPoint(StartTimestampNs, EntryFixed)).Y;

    public override ManualHitKind HitTest(Point pixel, Func<ChartPoint, Point> toPixel)
    {
        Rect rect = OuterRect(toPixel);
        double tolerance = HitTolerance;
        bool onEntryLine = pixel.X >= rect.Left - tolerance && pixel.X <= rect.Right + tolerance &&
                           Math.Abs(pixel.Y - EntryY(toPixel)) <= tolerance;
        return onEntryLine ? ManualHitKind.Stroke : ManualGeometryHit.Rectangle(rect, pixel, tolerance);
    }

    /// <summary>La ligne d'entrée est saisissable sur toute sa longueur (déplacement vertical).</summary>
    public override int BodyDragHandle(Point pixel, Func<ChartPoint, Point> toPixel)
    {
        Rect rect = OuterRect(toPixel);
        bool onLine = pixel.X >= rect.Left && pixel.X <= rect.Right &&
                      Math.Abs(pixel.Y - EntryY(toPixel)) <= HitTolerance;
        return onLine ? EntryHandle : -1;
    }

    public override ManualObjectCommand CommandAt(Point pixel, Func<ChartPoint, Point> toPixel) =>
        RiskRewardLayout.Compute(this, toPixel).LockButton.Contains(pixel)
            ? ManualObjectCommand.ToggleRatioLock
            : ManualObjectCommand.None;
}
