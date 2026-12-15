using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace BacktestApp.Strategy;

/// <summary>Outcome of a fast backtest: the runner that processed the bars and how long it took.</summary>
internal sealed record StrategyFastBacktestResult(StrategyRunner Runner, int EvaluatedBars, TimeSpan Elapsed);

/// <summary>
/// Fast automatic backtest (phase 15): feeds a whole series of closed bars to the same
/// <see cref="StrategyRunner"/> as the visual backtest, with no chart, no per-bar
/// notification and no rendering. Bars before <c>evaluateFrom</c> only warm up the
/// history, exactly as when the visual backtest starts under the Replay cursor, so both
/// produce the same attempts on the same bars.
/// </summary>
internal static class StrategyFastBacktest
{
    internal static StrategyFastBacktestResult Run(StrategyRunner runner, IReadOnlyList<PriceActionCandle> bars,
        int warmupBars = 500, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(bars);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupBars);
        var clock = Stopwatch.StartNew();
        int first = FirstEvaluated(bars, runner.EvaluateFromNanoseconds);
        int start = Math.Max(0, first - Math.Max(warmupBars, runner.WarmupBars));
        for (int i = start; i < bars.Count; i++)
        {
            if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
            var bar = bars[i];
            if (!bar.IsClosed) throw new ArgumentException("Le backtest rapide n'accepte que des bougies clôturées.", nameof(bars));
            runner.Append(bar);
        }
        return new(runner, bars.Count - first, clock.Elapsed);
    }

    /// <summary>Index of the first bar opening at or after <paramref name="from"/> (bars are in time order).</summary>
    private static int FirstEvaluated(IReadOnlyList<PriceActionCandle> bars, long from)
    {
        int low = 0, high = bars.Count;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (bars[middle].TimestampNanoseconds < from) low = middle + 1;
            else high = middle;
        }
        return low;
    }
}
