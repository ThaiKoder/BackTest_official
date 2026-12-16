using Avalonia;
using Avalonia.Media;
using MarketData.Core;
using System;

namespace BacktestApp.Controls;

/// <summary>Origine d'un objet graphique : détermine les droits de modification et de suppression.</summary>
internal enum ChartObjectOrigin
{
    Manual,
    Pattern,
    System
}

internal enum ManualDrawingKind
{
    Line,
    Rectangle,
    RiskReward,
    Fibonacci
}

/// <summary>Commande graphique interactive portée par un objet.</summary>
internal enum ManualObjectCommand
{
    None,
    ToggleRatioLock
}

/// <summary>Zone touchée par la souris. Un trait prime toujours sur une simple surface intérieure.</summary>
internal enum ManualHitKind
{
    None,
    Stroke,
    Interior
}

/// <summary>
/// Coordonnée métier d'un point : horodatage UTC en nanosecondes et prix en
/// virgule fixe. Représentation volontairement indépendante des pixels et d'une
/// bougie, pour permettre ultérieurement des références dynamiques.
/// </summary>
internal readonly record struct ChartPoint(long TimestampNs, long PriceFixed);

/// <summary>Trait ou contour : propriété partagée par tous les objets dessinés avec un trait.</summary>
internal sealed record ManualStroke(Color Color, double Thickness, StrokePattern Pattern)
{
    public static readonly ManualStroke Default =
        new(Color.FromRgb(0x4D, 0xA3, 0xFF), 2, StrokePattern.Solid);

    public static readonly double[] Thicknesses = { 1, 2, 3, 4, 5 };
}

/// <summary>Remplissage : couleur et opacité (0 à 1), indépendantes du contour et du texte.</summary>
internal sealed record ManualFill(Color Color, double Opacity)
{
    /// <summary>Même convention que les rectangles des patterns (15 %).</summary>
    public static readonly ManualFill Default = new(Color.FromRgb(0x4D, 0xA3, 0xFF), 0.15);

    public static readonly double[] Opacities = { 0, 0.1, 0.15, 0.25, 0.5, 0.75, 1 };
}

/// <summary>Texte facultatif d'un objet ; vide par défaut, blanc par défaut.</summary>
internal sealed record ManualText(string Content, Color Color)
{
    public static readonly ManualText Default = new(string.Empty, Colors.White);
    public bool HasContent => !string.IsNullOrEmpty(Content);
}

/// <summary>Capacités graphiques optionnelles : un objet n'implémente que celles qu'il utilise.</summary>
internal interface IManualStroked { ManualStroke Stroke { get; set; } }
internal interface IManualFilled { ManualFill Fill { get; set; } }
internal interface IManualLabeled { ManualText Text { get; set; } }

/// <summary>Manipulation d'un point de contrôle en cours (déplacement ou annulation).</summary>
internal interface IManualDrag
{
    /// <summary>
    /// Applique la position demandée. Retourne faux si elle a dû être corrigée
    /// (contrainte métier) : une accroche CTRL ne doit alors pas être signalée.
    /// </summary>
    bool Move(ChartPoint point);
    void Cancel();
}

/// <summary>
/// Base des objets dessinés manuellement : identité, origine, contexte,
/// disponibilité temporelle et contrat géométrique (points de contrôle,
/// reconstruction depuis deux points, hit-testing). La géométrie est la seule
/// source de vérité ; styles et textes n'y interviennent jamais.
/// </summary>
internal abstract class ManualObject
{
    protected ManualObject(Guid id, string contextKey)
    {
        Id = id;
        ContextKey = contextKey;
    }

    public Guid Id { get; }
    public ChartObjectOrigin Origin => ChartObjectOrigin.Manual;
    public abstract ManualDrawingKind Kind { get; }

    /// <summary>Contexte de données (dataset) pour lequel l'objet a été tracé.</summary>
    public string ContextKey { get; }

    /// <summary>
    /// Dernier horodatage de données disponible à la création (borne du Replay
    /// ou dernière bougie) : l'objet n'était pas connu avant cet instant.
    /// </summary>
    public long CreatedAtDataTimestampNs { get; internal set; }

    /// <summary>
    /// Verrouillage commun à tous les objets : un objet verrouillé reste sélectionnable,
    /// modifiable par son menu et supprimable, mais ni ses points ni lui-même ne se déplacent.
    /// </summary>
    public bool IsLocked { get; set; }

    public abstract int ControlPointCount { get; }
    public abstract ChartPoint ControlPoint(int index);

    /// <summary>Reconstruit la géométrie depuis les deux points de création.</summary>
    public abstract void Reshape(ChartPoint first, ChartPoint second);

    public abstract IManualDrag BeginDrag(int controlPoint);

    /// <summary>
    /// Déplacement de l'objet entier (caractéristique commune à tous les objets dessinés) :
    /// la translation est recalculée depuis la position d'origine à chaque point, sans dérive.
    /// </summary>
    public abstract IManualDrag BeginMove(ChartPoint grab);

    /// <summary>Faux pour une géométrie dégénérée, tolérée pendant un déplacement mais jamais validée.</summary>
    public virtual bool IsGeometryValid => true;

    public abstract ManualHitKind HitTest(Point pixel, Func<ChartPoint, Point> toPixel);

    /// <summary>
    /// Index de manipulation déclenché en saisissant le corps de l'objet (hors points
    /// de contrôle) lorsqu'il est sélectionné ; -1 si le corps n'est pas saisissable.
    /// </summary>
    public virtual int BodyDragHandle(Point pixel, Func<ChartPoint, Point> toPixel) => -1;

    /// <summary>Commande graphique intégrée à l'objet sous le pointeur (ex. cadenas du RR).</summary>
    public virtual ManualObjectCommand CommandAt(Point pixel, Func<ChartPoint, Point> toPixel) =>
        ManualObjectCommand.None;

    /// <summary>Tolérance de sélection : minimale, élargie par l'épaisseur du trait.</summary>
    protected double HitTolerance => Math.Max(
        ChartInteractionMetrics.ObjectHitTolerancePx,
        (this is IManualStroked s ? s.Stroke.Thickness : 0) / 2 + 3);
}

/// <summary>Segment défini par deux points ; ne se prolonge jamais.</summary>
internal sealed class ManualLine : ManualObject, IManualStroked
{
    public ManualLine(
        Guid id,
        string contextKey,
        ChartPoint first,
        ChartPoint second,
        long createdAtDataTimestampNs,
        ManualStroke stroke)
        : base(id, contextKey)
    {
        First = first;
        Second = second;
        CreatedAtDataTimestampNs = createdAtDataTimestampNs;
        Stroke = stroke;
    }

    public ChartPoint First { get; internal set; }
    public ChartPoint Second { get; internal set; }
    public ManualStroke Stroke { get; set; }

    public override ManualDrawingKind Kind => ManualDrawingKind.Line;
    public override int ControlPointCount => 2;
    public override ChartPoint ControlPoint(int index) => index == 0 ? First : Second;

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
            (t, p) =>
            {
                First = new ChartPoint(first.TimestampNs + t, first.PriceFixed + p);
                Second = new ChartPoint(second.TimestampNs + t, second.PriceFixed + p);
            },
            () => (First, Second) = (first, second));
    }

    public override ManualHitKind HitTest(Point pixel, Func<ChartPoint, Point> toPixel) =>
        ManualDrawingController.DistanceToSegment(pixel, toPixel(First), toPixel(Second)) <= HitTolerance
            ? ManualHitKind.Stroke
            : ManualHitKind.None;

    private sealed class Drag(ManualLine line, int index) : IManualDrag
    {
        private readonly ChartPoint _origin = line.ControlPoint(index);

        public bool Move(ChartPoint point)
        {
            Set(point);
            return true;
        }

        public void Cancel() => Set(_origin);

        private void Set(ChartPoint point)
        {
            if (index == 0) line.First = point;
            else line.Second = point;
        }
    }

    public bool IsVertical => First.TimestampNs == Second.TimestampNs;

    /// <summary>Pente en unités de prix par seconde ; absente pour un segment vertical.</summary>
    public double? SlopePerSecond
    {
        get
        {
            if (IsVertical) return null;
            double seconds = (Second.TimestampNs - First.TimestampNs) / 1e9;
            double dPrice = (Second.PriceFixed - First.PriceFixed) / (double)MarketDataFormat.FixedPointScale;
            return dPrice / seconds;
        }
    }

    /// <summary>Niveau de prix du segment à un instant ; absent hors segment ou si vertical.</summary>
    public double? PriceAt(long timestampNs)
    {
        if (IsVertical) return null;
        long t0 = Math.Min(First.TimestampNs, Second.TimestampNs);
        long t1 = Math.Max(First.TimestampNs, Second.TimestampNs);
        if (timestampNs < t0 || timestampNs > t1) return null;
        double f = (timestampNs - First.TimestampNs) / (double)(Second.TimestampNs - First.TimestampNs);
        double p0 = First.PriceFixed;
        double p1 = Second.PriceFixed;
        return (p0 + (p1 - p0) * f) / MarketDataFormat.FixedPointScale;
    }
}

/// <summary>
/// Rectangle aligné sur les axes. Source unique de vérité : quatre limites
/// métier normalisées (Left ≤ Right, Low ≤ High). Les coins en sont dérivés ;
/// ils ne sont jamais stockés. Le texte suit la géométrie (sous la bordure basse).
/// </summary>
internal sealed class ManualRectangle : ManualObject, IManualStroked, IManualFilled, IManualLabeled
{
    // Indices des coins : 0 haut-gauche, 1 haut-droite, 2 bas-gauche, 3 bas-droite.
    // Le coin diagonalement opposé de i est 3 - i.
    public const int TopLeft = 0, TopRight = 1, BottomLeft = 2, BottomRight = 3;

    public ManualRectangle(
        Guid id,
        string contextKey,
        ChartPoint first,
        ChartPoint second,
        long createdAtDataTimestampNs)
        : base(id, contextKey)
    {
        Reshape(first, second);
        CreatedAtDataTimestampNs = createdAtDataTimestampNs;
    }

    public long StartTimestampNs { get; private set; }
    public long EndTimestampNs { get; private set; }
    public long HighFixed { get; private set; }
    public long LowFixed { get; private set; }

    public ManualStroke Stroke { get; set; } = ManualStroke.Default;
    public ManualFill Fill { get; set; } = ManualFill.Default;
    public ManualText Text { get; set; } = ManualText.Default;

    public override ManualDrawingKind Kind => ManualDrawingKind.Rectangle;
    public override int ControlPointCount => 4;

    // Caractéristiques mathématiques (indépendantes du style et du texte).
    public long DurationNs => EndTimestampNs - StartTimestampNs;
    public long HeightFixed => HighFixed - LowFixed;
    public double HighPrice => HighFixed / (double)MarketDataFormat.FixedPointScale;
    public double LowPrice => LowFixed / (double)MarketDataFormat.FixedPointScale;
    public double HeightPrice => HeightFixed / (double)MarketDataFormat.FixedPointScale;
    public double MidpointPrice => (HighPrice + LowPrice) / 2;

    public override bool IsGeometryValid => DurationNs > 0 && HeightFixed > 0;

    public override ChartPoint ControlPoint(int index) => index switch
    {
        TopLeft => new ChartPoint(StartTimestampNs, HighFixed),
        TopRight => new ChartPoint(EndTimestampNs, HighFixed),
        BottomLeft => new ChartPoint(StartTimestampNs, LowFixed),
        BottomRight => new ChartPoint(EndTimestampNs, LowFixed),
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    /// <summary>Normalise deux points diagonalement opposés, dans n'importe quel sens.</summary>
    public override void Reshape(ChartPoint first, ChartPoint second)
    {
        StartTimestampNs = Math.Min(first.TimestampNs, second.TimestampNs);
        EndTimestampNs = Math.Max(first.TimestampNs, second.TimestampNs);
        HighFixed = Math.Max(first.PriceFixed, second.PriceFixed);
        LowFixed = Math.Min(first.PriceFixed, second.PriceFixed);
    }

    public override IManualDrag BeginMove(ChartPoint grab)
    {
        ChartPoint topLeft = ControlPoint(TopLeft), bottomRight = ControlPoint(BottomRight);
        return new Translation(
            grab,
            (t, p) => Reshape(
                new ChartPoint(topLeft.TimestampNs + t, topLeft.PriceFixed + p),
                new ChartPoint(bottomRight.TimestampNs + t, bottomRight.PriceFixed + p)),
            () => Reshape(topLeft, bottomRight));
    }

    /// <summary>Le coin opposé reste fixe ; la géométrie est recalculée depuis (opposé, souris).</summary>
    public override IManualDrag BeginDrag(int controlPoint) => new Drag(this, ControlPoint(3 - controlPoint));

    public override ManualHitKind HitTest(Point pixel, Func<ChartPoint, Point> toPixel) =>
        ManualGeometryHit.Rectangle(
            new Rect(toPixel(ControlPoint(TopLeft)), toPixel(ControlPoint(BottomRight))), pixel, HitTolerance);

    private sealed class Drag(ManualRectangle rectangle, ChartPoint anchor) : IManualDrag
    {
        private readonly ChartPoint _topLeft = rectangle.ControlPoint(TopLeft);
        private readonly ChartPoint _bottomRight = rectangle.ControlPoint(BottomRight);

        public bool Move(ChartPoint point)
        {
            rectangle.Reshape(anchor, point);
            return true;
        }

        public void Cancel() => rectangle.Reshape(_topLeft, _bottomRight);
    }
}

/// <summary>
/// Déplacement d'un objet entier : décalage (temps, prix) entre le point saisi et la souris,
/// appliqué à la géométrie d'origine. <paramref name="priceStep"/> permet d'aligner le décalage
/// de prix (grille de cotation).
/// </summary>
internal sealed class Translation(
    ChartPoint grab,
    Action<long, long> apply,
    Action restore,
    Func<long, long>? priceStep = null) : IManualDrag
{
    public bool Move(ChartPoint point)
    {
        long dp = point.PriceFixed - grab.PriceFixed;
        apply(point.TimestampNs - grab.TimestampNs, priceStep?.Invoke(dp) ?? dp);
        return true;
    }

    public void Cancel() => restore();
}

/// <summary>Géométrie de sélection partagée par les objets rectangulaires.</summary>
internal static class ManualGeometryHit
{
    /// <summary>Trait si proche d'un bord, intérieur sinon, aucun hors du rectangle.</summary>
    public static ManualHitKind Rectangle(Rect rect, Point pixel, double tolerance)
    {
        double dx = Math.Min(Math.Abs(pixel.X - rect.Left), Math.Abs(pixel.X - rect.Right));
        double dy = Math.Min(Math.Abs(pixel.Y - rect.Top), Math.Abs(pixel.Y - rect.Bottom));
        bool withinX = pixel.X >= rect.Left - tolerance && pixel.X <= rect.Right + tolerance;
        bool withinY = pixel.Y >= rect.Top - tolerance && pixel.Y <= rect.Bottom + tolerance;
        if ((withinY && dx <= tolerance) || (withinX && dy <= tolerance))
            return ManualHitKind.Stroke;
        return rect.Contains(pixel) ? ManualHitKind.Interior : ManualHitKind.None;
    }
}

/// <summary>Création et validation des objets par type d'outil.</summary>
internal static class ManualObjectFactory
{
    /// <summary>Nombre de clics nécessaires : le RR est défini par son seul prix d'entrée.</summary>
    public static int PointsRequired(ManualDrawingKind kind) =>
        kind == ManualDrawingKind.RiskReward ? 1 : 2;

    /// <summary>
    /// Crée l'objet d'un outil ; nul si ses prérequis manquent (RR sans réglages
    /// ou sans taille de tick valide : jamais de distance arbitraire).
    /// </summary>
    public static ManualObject? Create(
        ManualDrawingKind kind,
        string contextKey,
        ChartPoint first,
        ChartPoint second,
        ManualCreationSettings? settings = null) =>
        kind switch
        {
            ManualDrawingKind.Line => new ManualLine(Guid.NewGuid(), contextKey, first, second, 0, ManualStroke.Default),
            ManualDrawingKind.Rectangle => new ManualRectangle(Guid.NewGuid(), contextKey, first, second, 0),
            ManualDrawingKind.RiskReward => settings is { CanCreateRiskReward: true }
                ? new ManualRiskReward(Guid.NewGuid(), contextKey, settings, first)
                : null,
            ManualDrawingKind.Fibonacci => new ManualFibonacci(Guid.NewGuid(), contextKey, first, second, 0,
                settings?.Instrument.PriceDecimals() ?? 2),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

    /// <summary>
    /// Ligne : points distincts. Rectangle et Fibonacci : plages temporelle et de prix non
    /// nulles (aucune taille minimale).
    /// </summary>
    public static bool AreValidPoints(ManualDrawingKind kind, ChartPoint first, ChartPoint second) => kind switch
    {
        ManualDrawingKind.Line => first != second,
        ManualDrawingKind.Rectangle or ManualDrawingKind.Fibonacci =>
            first.TimestampNs != second.TimestampNs && first.PriceFixed != second.PriceFixed,
        _ => false
    };
}

internal static class StrokePatternExtensions
{
    /// <summary>Tirets partagés avec les rectangles générés par les patterns.</summary>
    public static DashStyle? ToDashStyle(this StrokePattern pattern) => pattern switch
    {
        StrokePattern.Dashed => new DashStyle(new double[] { 5, 3 }, 0),
        StrokePattern.Dotted => new DashStyle(new double[] { 1, 2 }, 0),
        _ => null
    };
}
