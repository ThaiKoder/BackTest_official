using Avalonia;
using System;

namespace BacktestApp.Controls;

internal enum CandleSnapKind
{
    High = 0,
    Low = 1,
    BodyHigh = 2,
    BodyLow = 3
}

/// <summary>Accès aux bougies réellement affichées (bornées par le Replay).</summary>
internal interface ICandleSnapSource
{
    /// <summary>Dernier index affiché ; -1 si aucune bougie. Les bougies futures du Replay sont exclues.</summary>
    int LastIndex { get; }
    long TimestampNs(int index);
    long Open(int index);
    long High(int index);
    long Low(int index);
    long Close(int index);
}

/// <summary>Point d'accroche ciblé, avec les coordonnées métier exactes de la bougie.</summary>
internal readonly record struct CandleSnapHit(
    int CandleIndex,
    CandleSnapKind Kind,
    ChartPoint Point,
    Point Anchor,
    double BodyLeft,
    double BodyRight,
    double Distance)
{
    public bool IsBodyBorder => Kind is CandleSnapKind.BodyHigh or CandleSnapKind.BodyLow;
}

/// <summary>
/// Recherche du point d'accroche le plus pertinent. Les mèches s'accrochent à
/// leur extrémité (distance au point), les corps à leur bordure horizontale
/// (distance au segment). Les égalités sont départagées de façon déterministe
/// (High, Low, BodyHigh, BodyLow) ; la recherche reste locale à la souris.
/// </summary>
internal static class CandleSnapResolver
{
    private const double TieEpsilon = 1e-6;

    public static CandleSnapHit? Resolve(
        ICandleSnapSource source,
        Point mouse,
        long mouseTimestampNs,
        double snapDistancePx,
        double bodyWidthPx,
        Func<long, double> timestampToX,
        Func<long, double> priceFixedToY)
    {
        int last = source.LastIndex;
        if (last < 0) return null;

        int center = FindNearest(source, last, mouseTimestampNs);
        double reach = snapDistancePx + bodyWidthPx / 2;

        CandleSnapHit? best = null;
        for (int i = center; i >= 0; i--)
        {
            if (Math.Abs(timestampToX(source.TimestampNs(i)) - mouse.X) > reach) break;
            Consider(source, i, mouse, snapDistancePx, bodyWidthPx, timestampToX, priceFixedToY, ref best);
        }
        for (int i = center + 1; i <= last; i++)
        {
            if (Math.Abs(timestampToX(source.TimestampNs(i)) - mouse.X) > reach) break;
            Consider(source, i, mouse, snapDistancePx, bodyWidthPx, timestampToX, priceFixedToY, ref best);
        }
        return best;
    }

    private static void Consider(
        ICandleSnapSource source,
        int index,
        Point mouse,
        double snapDistancePx,
        double bodyWidthPx,
        Func<long, double> timestampToX,
        Func<long, double> priceFixedToY,
        ref CandleSnapHit? best)
    {
        long ts = source.TimestampNs(index);
        long open = source.Open(index), close = source.Close(index);
        // Corps : BodyHigh/BodyLow dérivent de la direction réelle (Open/Close).
        long bodyHigh = Math.Max(open, close);
        long bodyLow = Math.Min(open, close);
        double x = timestampToX(ts);
        double left = x - bodyWidthPx / 2, right = x + bodyWidthPx / 2;

        Test(CandleSnapKind.High, source.High(index), true, index, ts, x, left, right, mouse, snapDistancePx, priceFixedToY, ref best);
        Test(CandleSnapKind.Low, source.Low(index), true, index, ts, x, left, right, mouse, snapDistancePx, priceFixedToY, ref best);
        Test(CandleSnapKind.BodyHigh, bodyHigh, false, index, ts, x, left, right, mouse, snapDistancePx, priceFixedToY, ref best);
        Test(CandleSnapKind.BodyLow, bodyLow, false, index, ts, x, left, right, mouse, snapDistancePx, priceFixedToY, ref best);
    }

    private static void Test(
        CandleSnapKind kind, long priceFixed, bool wickTip, int index, long ts,
        double x, double left, double right, Point mouse, double snapDistancePx,
        Func<long, double> priceFixedToY, ref CandleSnapHit? best)
    {
        double y = priceFixedToY(priceFixed);
        double distance = wickTip
            ? ManualDrawingController.Distance(mouse, new Point(x, y))
            : ManualDrawingController.DistanceToSegment(
                mouse, new Point(left, y), new Point(right, y));
        if (distance > snapDistancePx) return;
        var hit = new CandleSnapHit(
            index, kind, new ChartPoint(ts, priceFixed), new Point(x, y), left, right, distance);
        if (best is null || IsBetter(hit, best.Value)) best = hit;
    }

    private static bool IsBetter(CandleSnapHit candidate, CandleSnapHit current)
    {
        if (candidate.Distance < current.Distance - TieEpsilon) return true;
        if (candidate.Distance > current.Distance + TieEpsilon) return false;
        // Égalité : niveau identique -> priorité du type ; sinon bougie la plus ancienne.
        if (candidate.CandleIndex != current.CandleIndex)
            return candidate.CandleIndex < current.CandleIndex;
        return candidate.Kind < current.Kind;
    }

    private static int FindNearest(ICandleSnapSource source, int last, long timestampNs)
    {
        int lo = 0, hi = last;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (source.TimestampNs(mid) < timestampNs) lo = mid + 1;
            else hi = mid;
        }
        if (lo > 0 &&
            timestampNs - source.TimestampNs(lo - 1) <= source.TimestampNs(lo) - timestampNs)
            return lo - 1;
        return lo;
    }
}
