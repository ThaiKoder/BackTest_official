using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;

namespace BacktestApp.Strategy;

/// <summary>
/// What a strategy may read at one simulated instant: the simulated clock, the
/// bars (N = the most recent bar) and the instrument. The wall clock of the
/// computer is never read. Prices are computed by the existing Price Action
/// Studio evaluator over the same bars.
/// <para>
/// Two kinds of instant exist. After <see cref="MoveTo"/> N is the latest
/// <b>closed</b> bar (evaluation at the close or on a time event). After
/// <see cref="MoveToBarOpen"/> N is the bar that <b>has just opened</b>: only its
/// open price and open time exist; N − 1 is the latest closed bar.
/// </para>
/// </summary>
internal sealed class StrategyMarketContext
{
    private Func<int, PriceActionCandle> _read = _ => default;

    internal StrategyMarketContext(PatternPresetLibrary presets, FuturesInstrument instrument, long barDurationNanoseconds)
    {
        ArgumentNullException.ThrowIfNull(presets);
        ArgumentNullException.ThrowIfNull(instrument);
        if (barDurationNanoseconds <= 0) throw new ArgumentOutOfRangeException(nameof(barDurationNanoseconds));
        Presets = presets;
        Instrument = instrument;
        BarDurationNanoseconds = barDurationNanoseconds;
        // A one-candle sequence: price terms are evaluated relative to N, offsets reach N − x.
        Prices = PatternPreviewEvaluator.ForMarket(CandleSequencePreview.Create(0), presets, offset => _read(offset));
        Prices.BeginClosedBar(-1, -1);
    }

    internal PatternPresetLibrary Presets { get; }
    internal FuturesInstrument Instrument { get; }
    internal long BarDurationNanoseconds { get; }
    internal PatternPreviewEvaluator Prices { get; }
    internal long CurrentTimeNanoseconds { get; private set; }

    /// <summary>Occurrences of the patterns used by the strategy, with their drawings.</summary>
    internal IStrategyOccurrenceSource? Occurrences { get; set; }

    private readonly Dictionary<Guid, StrategyStepBinding> _steps = [];

    /// <summary>Steps already validated in the current attempt.</summary>
    internal IReadOnlyDictionary<Guid, StrategyStepBinding> Steps => _steps;

    internal void Bind(StrategyStepBinding binding) => _steps[binding.StepId] = binding;

    internal void Unbind(Guid stepId) => _steps.Remove(stepId);

    internal void ClearSteps() => _steps.Clear();

    /// <summary>Number of readable bars, N included (N − (BarCount − 1) is the oldest).</summary>
    internal int BarCount { get; private set; }

    /// <summary>True when N is a bar that has just opened and whose high, low and close do not exist yet.</summary>
    internal bool IsBarOpening { get; private set; }

    /// <summary>
    /// Moves to a simulated instant at which N is the latest closed bar.
    /// A bar whose close lies after <paramref name="currentTimeNanoseconds"/> is
    /// refused: it would expose future data.
    /// </summary>
    internal void MoveTo(long currentTimeNanoseconds, int closedCount, Func<int, PriceActionCandle> closedBarsAgo)
    {
        ArgumentNullException.ThrowIfNull(closedBarsAgo);
        if (closedCount < 0) throw new ArgumentOutOfRangeException(nameof(closedCount));
        if (closedCount > 0 && CloseTimeOf(closedBarsAgo(0)) > currentTimeNanoseconds)
            throw new InvalidOperationException("La bougie N n'est pas encore clôturée à l'instant simulé.");
        Enter(currentTimeNanoseconds, closedCount, closedBarsAgo, false);
    }

    /// <summary>
    /// Moves to the opening of a new bar: the simulated time is its open time and
    /// N exposes only <paramref name="open"/>. The previous closed bar must have
    /// closed before that instant.
    /// </summary>
    internal void MoveToBarOpen(long openTimeNanoseconds, decimal open, int closedCount,
        Func<int, PriceActionCandle> closedBarsAgo)
    {
        ArgumentNullException.ThrowIfNull(closedBarsAgo);
        if (closedCount < 0) throw new ArgumentOutOfRangeException(nameof(closedCount));
        if (closedCount > 0 && CloseTimeOf(closedBarsAgo(0)) >= openTimeNanoseconds)
            throw new InvalidOperationException("La bougie précédente n'est pas clôturée à l'ouverture de N.");
        // Only the open price exists. The validation and the evaluator never let a
        // price expression read the high, low or close of this bar.
        var forming = new PriceActionCandle(openTimeNanoseconds, open, open, open, open, 0, IsClosed: false);
        Enter(openTimeNanoseconds, closedCount + 1,
            offset => offset == 0 ? forming : closedBarsAgo(offset - 1), true);
    }

    private void Enter(long now, int count, Func<int, PriceActionCandle> read, bool opening)
    {
        CurrentTimeNanoseconds = now;
        BarCount = count;
        IsBarOpening = opening;
        _read = read;
        // Clears the price caches: values are only reused within one instant.
        Prices.BeginClosedBar(count - 1, count - 1);
    }

    /// <summary>
    /// Evaluates a price expression with N = the bar of rank <paramref name="rank"/>
    /// (index in this series): N − x and anchored references stay attached to that
    /// bar whatever the current bar is.
    /// </summary>
    internal PatternResult<decimal> PriceAtRank(PatternTerm term, int rank)
    {
        int current = BarCount - 1;
        if (rank < 0 || rank > current) return new(null, "Bougie de l'occurrence hors de la série.");
        Prices.BeginClosedBar(current, rank);
        try { return Prices.Number(term, current - rank); }
        finally { Prices.BeginClosedBar(current, current); }
    }

    internal PriceActionCandle? Bar(int barsAgo) => barsAgo >= 0 && barsAgo < BarCount ? _read(barsAgo) : null;

    /// <summary>Whether N − <paramref name="barsAgo"/> is still forming (only its open exists).</summary>
    internal bool IsForming(int barsAgo) => IsBarOpening && barsAgo == 0;

    /// <summary>Last nanosecond covered by a bar, the same convention as pattern confirmations and the replay cutoff.</summary>
    internal long CloseTimeOf(PriceActionCandle bar) => checked(bar.TimestampNanoseconds + BarDurationNanoseconds - 1);
}
