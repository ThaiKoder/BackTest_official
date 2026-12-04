using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace BacktestApp.Controls;

internal enum StrategyConditionField : byte
{
    Open,
    High,
    Low,
    Close,
    Volume
}

internal enum StrategyComparisonOperator : byte
{
    GreaterThan,
    GreaterThanOrEqual,
    LessThan,
    LessThanOrEqual,
    Equal,
    NotEqual
}

internal sealed record StrategyCondition(
    StrategyConditionField Field,
    StrategyComparisonOperator Operator,
    long Threshold);

internal sealed record StrategyDefinition(
    string Name,
    IReadOnlyList<StrategyCondition> Conditions);

/// <summary>
/// Builds validated strategy definitions independently from the Avalonia view.
/// Price thresholds stay fixed-point; volume thresholds remain raw integers.
/// </summary>
internal sealed class StrategyBuilder
{
    private readonly List<StrategyCondition> _conditions = new();

    internal IReadOnlyList<StrategyCondition> Conditions => _conditions;

    internal void AddCondition(StrategyCondition condition) =>
        _conditions.Add(condition ?? throw new ArgumentNullException(nameof(condition)));

    internal bool RemoveConditionAt(int index)
    {
        if ((uint)index >= (uint)_conditions.Count)
            return false;

        _conditions.RemoveAt(index);
        return true;
    }

    internal bool TryCreate(
        string? name,
        out StrategyDefinition? strategy,
        out string? error)
    {
        string normalizedName = name?.Trim() ?? string.Empty;
        if (normalizedName.Length == 0)
        {
            strategy = null;
            error = "A strategy name is required.";
            return false;
        }
        if (_conditions.Count == 0)
        {
            strategy = null;
            error = "Add at least one condition.";
            return false;
        }

        strategy = new StrategyDefinition(
            normalizedName,
            new ReadOnlyCollection<StrategyCondition>(_conditions.ToArray()));
        error = null;
        return true;
    }
}
