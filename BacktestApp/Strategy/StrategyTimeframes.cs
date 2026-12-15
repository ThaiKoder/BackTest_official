using BacktestApp.Timeframes;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Strategy;

/// <summary>
/// Timeframes known when an execution starts: the dataset's base interval, on which the
/// common clock advances, and the chart's timeframe, which replaces every "chart
/// timeframe" choice (null) of the strategy and stays frozen for the whole execution.
/// </summary>
internal sealed record StrategyTimeframes(int BaseSeconds, int ChartSeconds)
{
    /// <summary>Single-timeframe execution: the chart shows the base series.</summary>
    internal static StrategyTimeframes Single(long barDurationNanoseconds)
    {
        if (barDurationNanoseconds <= 0 || barDurationNanoseconds % TimeframeCatalog.Nanoseconds(1) != 0 ||
            barDurationNanoseconds / TimeframeCatalog.Nanoseconds(1) > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(barDurationNanoseconds), "Durée de bougie non exprimable en secondes.");
        int seconds = (int)(barDurationNanoseconds / TimeframeCatalog.Nanoseconds(1));
        return new(seconds, seconds);
    }

    internal int Step(StrategyStep step) => step.Timeframe ?? ChartSeconds;

    internal int Pattern(StrategyStep step) => step.PatternTimeframe ?? Step(step);

    /// <summary>Timeframe of the position plan: the one of the last step.</summary>
    internal int Position(StrategyDocument strategy) => strategy.Steps.IsEmpty ? ChartSeconds : Step(strategy.Steps[^1]);

    internal TimeframeAvailability Availability(int seconds) => TimeframeCatalog.Availability(seconds, BaseSeconds);
}

/// <summary>
/// What an execution must follow, timeframe by timeframe: the timeframe of each step,
/// of its trigger pattern, and which patterns must be detected in which timeframe
/// (triggers, latest-occurrence references, position plan). Every timeframe used by a
/// source is listed so that the common clock builds its series.
/// </summary>
internal sealed class StrategyTimeframePlan
{
    private readonly Dictionary<int, HashSet<Guid>> _patterns = [];

    internal StrategyTimeframePlan(StrategyDocument strategy, StrategyTimeframes timeframes)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        Timeframes = timeframes ?? throw new ArgumentNullException(nameof(timeframes));
        var all = new SortedSet<int> { timeframes.BaseSeconds };
        var steps = ImmutableArray.CreateBuilder<int>();
        var patterns = ImmutableArray.CreateBuilder<int>();
        void Use(int seconds, Guid? pattern = null)
        {
            all.Add(seconds);
            if (!_patterns.TryGetValue(seconds, out var set)) _patterns[seconds] = set = [];
            if (pattern is Guid id && id != Guid.Empty) set.Add(id);
        }
        void Visit(StrategyTerm term, int context)
        {
            foreach (var node in term.Nodes())
            {
                if (node.Timeframe is int own) Use(own);
                if (node.Kind != StrategyTermKind.StepValidatedAt &&
                    node.Occurrence is { Selector: StrategyOccurrenceSelector.Latest } reference)
                    Use(reference.Timeframe ?? context, reference.PatternId);
            }
        }
        foreach (var step in strategy.Steps)
        {
            int seconds = timeframes.Step(step);
            steps.Add(seconds);
            patterns.Add(timeframes.Pattern(step));
            Use(seconds);
            if (step.PatternId is Guid trigger) Use(timeframes.Pattern(step), trigger);
            foreach (var comparison in step.Validation.Comparisons().Concat(step.Invalidation.Comparisons()))
            {
                Visit(comparison.Left, seconds);
                Visit(comparison.Right, seconds);
            }
        }
        PositionSeconds = timeframes.Position(strategy);
        Use(PositionSeconds);
        foreach (var term in strategy.Position?.Terms() ?? []) Visit(term, PositionSeconds);
        StepSeconds = steps.ToImmutable();
        PatternSeconds = patterns.ToImmutable();
        All = [.. all];
    }

    internal StrategyTimeframes Timeframes { get; }

    /// <summary>Timeframe of each step, in step order.</summary>
    internal ImmutableArray<int> StepSeconds { get; }

    /// <summary>Timeframe in which each step detects its trigger pattern (the step's own when it has none).</summary>
    internal ImmutableArray<int> PatternSeconds { get; }

    internal int PositionSeconds { get; }

    /// <summary>Every timeframe followed by the execution, the base interval included, smallest first.</summary>
    internal ImmutableArray<int> All { get; }

    /// <summary>Patterns detected in <paramref name="seconds"/>.</summary>
    internal IReadOnlyCollection<Guid> PatternsIn(int seconds) =>
        _patterns.TryGetValue(seconds, out var set) ? set : [];
}
