using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;

namespace BacktestApp.Strategy;

/// <summary>Closed bars visible under the replay cursor and their duration, as given by the chart.</summary>
internal sealed record StrategyReplayInput(IReadOnlyList<PriceActionCandle> Closed, long BarDurationNanoseconds);

/// <summary>
/// Visual backtest (phase 12): keeps a <see cref="StrategyRunner"/> aligned with the
/// Replay. A step forward appends the bars closed since the last call; a step back
/// rewinds the runner to the bars still closed (later steps, attempts and positions
/// are removed, earlier ones are kept as they were). The runner owns its series: the
/// chart buffer is only read to learn which bars have closed.
/// </summary>
internal sealed class StrategyReplaySession(StrategyRunner runner)
{
    internal StrategyRunner Runner { get; } = runner;

    internal event Action? Changed;

    /// <summary>Starts at the bar following the last closed one; earlier bars only warm up the history.</summary>
    internal static StrategyReplaySession Start(StrategyRunnerFactory factory, StrategyReplayInput input, int warmupBars = 500)
    {
        var closed = input.Closed;
        long start = closed.Count == 0 ? long.MinValue : checked(closed[^1].TimestampNanoseconds + input.BarDurationNanoseconds);
        var session = new StrategyReplaySession(factory(input.BarDurationNanoseconds, start));
        int first = Math.Max(0, closed.Count - warmupBars);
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
        foreach (var bar in closed)
        {
            if (bar.TimestampNanoseconds <= after) continue;
            Runner.Append(bar);
            changed = true;
        }
        if (changed) Changed?.Invoke();
        return changed;
    }
}

/// <summary>Creates a runner for a bar duration, evaluating from a given instant.</summary>
internal delegate StrategyRunner StrategyRunnerFactory(long barDurationNanoseconds, long evaluateFromNanoseconds);
