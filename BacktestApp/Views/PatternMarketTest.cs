using Avalonia;
using Avalonia.Media;
using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>Outcome of a pattern on one closed bar of the main chart.</summary>
internal enum PatternMarketOutcome { Detected, NotDetected, Missing, Invalid }

/// <summary>
/// Result of a pattern tested on the closed bars of the main chart, with the outcome shown and the bar N in focus.
/// Immutable: the Strategy Builder replaces it, the main chart draws it under its strategy layer.
/// </summary>
internal sealed record PatternMarketTest(ImmutableArray<PriceActionCandle> Bars, ImmutableArray<PatternMarketOutcome> Outcomes,
    int PreviousCandles, PatternMarketOutcome Shown = PatternMarketOutcome.Detected, int? Focus = null)
{
    /// <summary>Offsets from N of the candles of each detection of a pattern with temporal constraints (empty otherwise).</summary>
    internal IReadOnlyDictionary<int, IReadOnlyList<int>> Placements { get; init; } = ImmutableDictionary<int, IReadOnlyList<int>>.Empty;

    /// <summary>The bars of the one in focus, oldest first: its placed candles, otherwise N - x … N.</summary>
    internal int[] FocusBars() => Focus is not int focus ? []
        : Placements.TryGetValue(focus, out var offsets) ? offsets.Select(o => focus - o).Order().ToArray()
        : Enumerable.Range(Math.Max(0, focus - PreviousCandles), Math.Min(focus, PreviousCandles) + 1).ToArray();

    internal static PatternMarketOutcome OutcomeOf(PatternResult<bool> result) =>
        result.Value is bool value ? value ? PatternMarketOutcome.Detected : PatternMarketOutcome.NotDetected
            : result.Missing ? PatternMarketOutcome.Missing : PatternMarketOutcome.Invalid;

    internal int Count(PatternMarketOutcome outcome) => Outcomes.Count(o => o == outcome);

    /// <summary>Rank (from 1) of the bar in focus among the bars of the shown outcome; 0 without focus.</summary>
    internal int FocusRank => Focus is int focus ? Outcomes.Take(focus + 1).Count(o => o == Shown) : 0;

    /// <summary>
    /// Moves the focus to the next or previous bar of the shown outcome. Without focus the latest one comes first, and
    /// both ends are linked.
    /// </summary>
    internal PatternMarketTest Step(int direction)
    {
        int count = Bars.Length;
        if (Count(Shown) == 0) return this with { Focus = null };
        int index = Focus ?? (direction < 0 ? count : count - 1);
        if (Focus == null && direction > 0) index = Outcomes.LastIndexOf(Shown) - 1;
        do index = (index + direction + count) % count;
        while (Outcomes[index] != Shown);
        return this with { Focus = index };
    }

    /// <summary>
    /// Draws a triangle under the Low of each bar N of the shown outcome, and a frame around each run of
    /// consecutive candles of the one in focus.
    /// </summary>
    internal void Render(DrawingContext context, Rect plot, Func<long, double> timeToX, Func<decimal, double> priceToY, long duration)
    {
        var brush = new SolidColorBrush(Shown switch
        {
            PatternMarketOutcome.Detected => ChartPalette.Positive,
            PatternMarketOutcome.NotDetected => ChartPalette.Negative,
            _ => ChartPalette.Text
        });
        using var clip = context.PushClip(plot);
        for (int i = 0; i < Bars.Length; i++)
        {
            if (Outcomes[i] != Shown) continue;
            double x = timeToX(Bars[i].TimestampNanoseconds + duration / 2);
            if (x < plot.Left || x > plot.Right) continue;
            double y = priceToY(Bars[i].Low) + 4;
            double size = i == Focus ? 7 : 4;
            var triangle = new StreamGeometry();
            using (var g = triangle.Open())
            {
                g.BeginFigure(new Point(x, y), true);
                g.LineTo(new Point(x - size, y + size * 1.75));
                g.LineTo(new Point(x + size, y + size * 1.75));
                g.EndFigure(true);
            }
            context.DrawGeometry(brush, null, triangle);
        }
        var indexes = FocusBars();
        for (int first = 0, last; first < indexes.Length; first = last + 1)
        {
            for (last = first; last + 1 < indexes.Length && indexes[last + 1] == indexes[last] + 1; last++) { }
            Frame(context, Bars.AsSpan(indexes[first], last - first + 1), brush, timeToX, priceToY, duration);
        }
    }

    private static void Frame(DrawingContext context, ReadOnlySpan<PriceActionCandle> candles, SolidColorBrush brush,
        Func<long, double> timeToX, Func<decimal, double> priceToY, long duration)
    {
        decimal high = candles[0].High, low = candles[0].Low;
        foreach (var candle in candles)
        {
            high = Math.Max(high, candle.High);
            low = Math.Min(low, candle.Low);
        }
        var frame = new Rect(new Point(timeToX(candles[0].TimestampNanoseconds), priceToY(high) - 4),
            new Point(timeToX(candles[^1].TimestampNanoseconds + duration), priceToY(low) + 4));
        context.DrawRectangle(new SolidColorBrush(brush.Color, 0.12), new Pen(brush, 1.5), frame, 3, 3);
    }
}
