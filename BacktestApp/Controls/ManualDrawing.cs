using Avalonia.Media;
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
    Line
}

internal enum ManualLineDash
{
    Solid,
    Dashed,
    Dotted
}

/// <summary>
/// Coordonnée métier d'un point : horodatage UTC en nanosecondes et prix en
/// virgule fixe. Représentation volontairement indépendante des pixels et d'une
/// bougie, pour permettre ultérieurement des références dynamiques.
/// </summary>
internal readonly record struct ChartPoint(long TimestampNs, long PriceFixed);

/// <summary>Propriétés purement visuelles, séparées de la géométrie métier.</summary>
internal sealed record ManualLineAppearance(Color Color, double Thickness, ManualLineDash Dash)
{
    public static readonly ManualLineAppearance Default =
        new(Color.FromRgb(0x4D, 0xA3, 0xFF), 2, ManualLineDash.Solid);

    public static readonly double[] Thicknesses = { 1, 2, 3, 4, 5 };
}

/// <summary>
/// Segment dessiné manuellement. La géométrie (deux points métier) est
/// distincte de l'apparence ; seule la géométrie intervient dans les calculs
/// futurs (pente, niveau à un instant, franchissement).
/// </summary>
internal sealed class ManualLine
{
    public ManualLine(
        Guid id,
        string contextKey,
        ChartPoint first,
        ChartPoint second,
        long createdAtDataTimestampNs,
        ManualLineAppearance appearance)
    {
        Id = id;
        ContextKey = contextKey;
        First = first;
        Second = second;
        CreatedAtDataTimestampNs = createdAtDataTimestampNs;
        Appearance = appearance;
    }

    public Guid Id { get; }
    public ChartObjectOrigin Origin => ChartObjectOrigin.Manual;
    public ManualDrawingKind Kind => ManualDrawingKind.Line;

    /// <summary>Contexte de données (dataset) pour lequel la ligne a été tracée.</summary>
    public string ContextKey { get; }

    public ChartPoint First { get; internal set; }
    public ChartPoint Second { get; internal set; }

    /// <summary>
    /// Dernier horodatage de données disponible à la création (borne du Replay
    /// ou dernière bougie) : l'objet n'était pas connu avant cet instant.
    /// </summary>
    public long CreatedAtDataTimestampNs { get; }

    public ManualLineAppearance Appearance { get; internal set; }

    public bool IsVertical => First.TimestampNs == Second.TimestampNs;

    /// <summary>Pente en unités de prix par seconde ; absente pour un segment vertical.</summary>
    public double? SlopePerSecond
    {
        get
        {
            if (IsVertical) return null;
            double seconds = (Second.TimestampNs - First.TimestampNs) / 1e9;
            double dPrice = (Second.PriceFixed - First.PriceFixed) / (double)MarketData.Core.MarketDataFormat.FixedPointScale;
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
        return (p0 + (p1 - p0) * f) / MarketData.Core.MarketDataFormat.FixedPointScale;
    }
}
