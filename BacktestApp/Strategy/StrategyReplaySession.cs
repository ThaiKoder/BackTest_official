using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;

namespace BacktestApp.Strategy;

/// <summary>
/// Closed bars of the dataset's base series under the replay cursor and their duration,
/// with the timeframe displayed by the chart, frozen when an execution starts to resolve
/// the steps left on "chart timeframe" (null: the bars themselves are the chart's).
/// </summary>
internal sealed record StrategyReplayInput(IReadOnlyList<PriceActionCandle> Closed, long BarDurationNanoseconds,
    int? ChartTimeframeSeconds = null);

/// <summary>
/// Visual backtest (phase 12): keeps a <see cref="StrategyRunner"/> aligned with the
/// Replay. A step forward appends the bars closed since the last call; a step back
/// rewinds the runner to the bars still closed (later steps, attempts and positions
/// are removed, earlier ones are kept as they were). The runner owns its series: the
/// chart buffer is only read to learn which bars have closed. The bars are those of the
/// base series, so zooming, changing the displayed timeframe or the display limit never
/// changes the results.
/// </summary>
internal sealed class StrategyReplaySession(StrategyRunner runner)
{
    internal StrategyRunner Runner { get; } = runner;

    internal event Action? Changed;

    /// <summary>
    /// Starts at the bar following the last closed one; earlier bars only warm up the
    /// history: at least <paramref name="warmupBars"/> base bars and the runner's own
    /// warm-up (about a hundred bars of its largest timeframe).
    /// </summary>
    internal static StrategyReplaySession Start(StrategyRunnerFactory factory, StrategyReplayInput input, int warmupBars = 500)
    {
        var closed = input.Closed;
        long start = closed.Count == 0 ? long.MinValue : checked(closed[^1].TimestampNanoseconds + input.BarDurationNanoseconds);
        var session = new StrategyReplaySession(factory(input.BarDurationNanoseconds, start));
        int first = Math.Max(0, closed.Count - Math.Max(warmupBars, session.Runner.WarmupBars));
        for (int i = first; i < closed.Count; i++) session.Runner.Append(closed[i]);
        return session;
    }

    /// <summary>
    /// Chart indicator start: the last <paramref name="historyBars"/> closed bars are evaluated too,
    /// each with only the bars before it (no look-ahead), then the Replay is followed like
    /// <see cref="Start"/>. Earlier bars are not read: conditions needing them are simply false.
    /// </summary>
    internal static StrategyReplaySession Scan(StrategyRunnerFactory factory, StrategyReplayInput input, int historyBars)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(historyBars);
        var closed = input.Closed;
        int first = Math.Max(0, closed.Count - historyBars);
        long from = closed.Count == 0 ? long.MinValue : closed[first].TimestampNanoseconds;
        var session = new StrategyReplaySession(factory(input.BarDurationNanoseconds, from));
        for (int i = first; i < closed.Count; i++) session.Runner.Append(closed[i]);
        return session;
    }

    /// <summary>Aligns the runner on <paramref name="closed"/>; returns whether anything changed.</summary>
    internal bool Sync(IReadOnlyList<PriceActionCandle> closed)
    {
        if (closed.Count == 0) return false;
        bool changed = false;
        var bars = Runner.Bars;
        long last = closed[^1].TimestampNanoseconds;
        if (bars.Count != 0 && bars[^1].TimestampNanoseconds > last)
        {
            int keep = bars.Count;
            while (keep > 0 && bars[keep - 1].TimestampNanoseconds > last) keep--;
            Runner.Rewind(keep);
            changed = true;
        }
        long after = bars.Count == 0 ? long.MinValue : bars[^1].TimestampNanoseconds;
        // Bars are in time order: only those after the runner's last one are visited.
        int low = 0, high = closed.Count;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (closed[middle].TimestampNanoseconds <= after) low = middle + 1;
            else high = middle;
        }
        for (int i = low; i < closed.Count; i++)
        {
            Runner.Append(closed[i]);
            changed = true;
        }
        if (changed) Changed?.Invoke();
        return changed;
    }
}

/// <summary>Creates a runner for a bar duration, evaluating from a given instant.</summary>
internal delegate StrategyRunner StrategyRunnerFactory(long barDurationNanoseconds, long evaluateFromNanoseconds);
