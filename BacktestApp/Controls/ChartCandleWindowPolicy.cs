using System;

namespace BacktestApp.Controls;

/// <summary>
/// Centralise les limites de visibilité et de préchargement du graphique.
/// </summary>
public sealed class ChartCandleWindowPolicy
{
    public const int NormalVisibleCountValue = 1_024;
    public const int MaximumVisibleCountValue = NormalVisibleCountValue * 6;
    public const int PreloadCountPerSideValue = NormalVisibleCountValue / 2;
    public const int LoadedCapacityValue =
        MaximumVisibleCountValue + 2 * PreloadCountPerSideValue;

    public static ChartCandleWindowPolicy Default { get; } = new();

    public int NormalVisibleCount => NormalVisibleCountValue;
    public int MaximumVisibleCount => MaximumVisibleCountValue;
    public int PreloadCountPerSide => PreloadCountPerSideValue;
    public int LoadedCapacity => LoadedCapacityValue;

    public double ResolveVisibleCountAfterTimeframeChange(
        double previousVisibleCount,
        double requestedVisibleCount,
        bool isFinerTimeframe)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(previousVisibleCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requestedVisibleCount);

        if (isFinerTimeframe && previousVisibleCount > NormalVisibleCount)
            return NormalVisibleCount;

        return Math.Min(requestedVisibleCount, MaximumVisibleCount);
    }

    public double SecondsPerPixelForVisibleCount(
        double plotWidth,
        double candleDurationSeconds,
        double visibleCandleCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(plotWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(candleDurationSeconds);
        ArgumentOutOfRangeException.ThrowIfLessThan(visibleCandleCount, 2);

        return ((visibleCandleCount - 1) * candleDurationSeconds) / plotWidth;
    }

    public double GetVisibleCandleCount(
        double plotWidth,
        double candleDurationSeconds,
        double secondsPerPixel)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(plotWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(candleDurationSeconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(secondsPerPixel);

        return (plotWidth * secondsPerPixel / candleDurationSeconds) + 1;
    }
}
