using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Controls;

internal sealed record PatternComparison(Guid CandleId, PatternTerm Left, string Operator,
    PatternTerm Right, decimal Tolerance = 0)
{
    internal static readonly string[] Operators = ["==", "!=", ">", ">=", "<", "<=", "≈"];

    internal IEnumerable<PatternTerm> Terms() => Left.Nodes().Concat(Right.Nodes());

    internal long RequiredHistory(CandleSequencePreview sequence)
    {
        int owner = sequence.Candles.Single(c => c.Id == CandleId).BarsAgo;
        return Terms().Where(t => t.Kind is PatternTermKind.Open or PatternTermKind.High
                or PatternTermKind.Low or PatternTermKind.Close or PatternTermKind.Preset)
            .Select(t => (long)t.Offset + (t.FromN ? 0 : owner)).Append(owner)
            .Max();
    }

    internal string Describe(PatternPresetLibrary library) =>
        $"{Left.Describe(library.Resolve)} {Operator} {Right.Describe(library.Resolve)}" +
        (Operator == "≈" ? $" (± {Tolerance})" : "");
}

internal sealed record PatternRule(Guid Id, PatternComparison? Comparison,
    ImmutableArray<PatternRule> Children, bool UseOr = false, bool Negated = false)
{
    internal static PatternRule Group(ImmutableArray<PatternRule> children) =>
        new(Guid.NewGuid(), null, children);

    internal IEnumerable<PatternRule> Leaves() => Comparison != null
        ? [this] : Children.SelectMany(child => child.Leaves());

    internal IEnumerable<PatternComparison> Comparisons() => Leaves().Select(c => c.Comparison!);

    internal PatternRule Replace(PatternRule rule) => Id == rule.Id ? rule :
        this with { Children = Children.Select(c => c.Replace(rule)).ToImmutableArray() };

    internal PatternRule Remove(Guid id) => this with
    {
        Children = Children.Where(c => c.Id != id).Select(c => c.Remove(id))
            .Where(c => c.Comparison != null || !c.Children.IsEmpty).ToImmutableArray()
    };
}
