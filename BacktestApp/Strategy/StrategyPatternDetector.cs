using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;

namespace BacktestApp.Strategy;

/// <summary>
/// Turns a saved Price Action Studio pattern into strategy <see cref="StrategySignalKind.Event"/>s.
/// The pattern is evaluated exactly as on the chart (<see cref="PatternPreviewEvaluator"/>
/// over its validated document, direction constraints included), on the closed
/// bars of the strategy context, and never on a bar still forming. It needs no
/// drawing and does not depend on the chart buffer.
/// </summary>
internal sealed class StrategyPatternDetector
{
    private readonly PatternPresetLibrary _library;
    private readonly PatternPreviewEvaluator _evaluator;
    private StrategyMarketContext? _context;

    internal StrategyPatternDetector(PatternDocument document, long barDurationNanoseconds = 0)
    {
        ArgumentNullException.ThrowIfNull(document);
        _library = document.Validate();
        DefinitionId = document.Sequence.Id;
        Name = string.IsNullOrWhiteSpace(document.Name) ? "Sans nom" : document.Name;
        _evaluator = PatternPreviewEvaluator.ForMarket(document.Sequence, _library,
            offset => _context!.Bar(offset) ?? throw new ArgumentOutOfRangeException(null, "Historique insuffisant."),
            barDurationNanoseconds);
    }

    /// <summary>Offsets from N of the candles of a detection with temporal constraints (null: consecutive bars).</summary>
    internal IReadOnlyList<int>? Placement(int rank) => _evaluator.Placement(rank);

    internal Guid DefinitionId { get; }
    internal string Name { get; }

    /// <summary>
    /// Evaluates the pattern with N = the latest closed bar of <paramref name="context"/>.
    /// On a detection, <paramref name="detection"/> identifies it deterministically:
    /// definition, timestamp of N and rank among earlier bars sharing that timestamp.
    /// </summary>
    internal PatternResult<bool> Detect(StrategyMarketContext context, out StrategyEvent? detection)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.IsBarOpening)
            throw new InvalidOperationException("Un pattern de Price Action Studio se confirme à la clôture de N.");
        detection = null;
        _context = context;
        _evaluator.BeginClosedBar(context.BarCount - 1, context.BarCount - 1);
        var result = _evaluator.Evaluate(_library.Conditions);
        if (result.Value != true) return result;

        var n = context.Bar(0)!.Value;
        int ordinal = 0;
        while (context.Bar(ordinal + 1) is { } previous && previous.TimestampNanoseconds == n.TimestampNanoseconds)
            ordinal++;
        detection = new(new(DefinitionId, n.TimestampNanoseconds, ordinal), context.CloseTimeOf(n));
        return result;
    }
}
