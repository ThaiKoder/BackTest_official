using System;
using System.Collections.Generic;
using System.Linq;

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
    Equal
}

internal enum StrategyLogicalOperator : byte
{
    And,
    Or
}

internal readonly record struct StrategyEvaluationContext(
    long Open,
    long High,
    long Low,
    long Close,
    long Volume)
{
    internal long GetValue(StrategyConditionField field) => field switch
    {
        StrategyConditionField.Open => Open,
        StrategyConditionField.High => High,
        StrategyConditionField.Low => Low,
        StrategyConditionField.Close => Close,
        StrategyConditionField.Volume => Volume,
        _ => throw new ArgumentOutOfRangeException(nameof(field))
    };
}

internal abstract record StrategyExpression(Guid Id)
{
    internal abstract bool Evaluate(StrategyEvaluationContext context);
}

internal sealed record StrategyComparisonExpression(
    Guid Id,
    StrategyConditionField Field,
    StrategyComparisonOperator Operator,
    long Threshold) : StrategyExpression(Id)
{
    internal override bool Evaluate(StrategyEvaluationContext context)
    {
        long value = context.GetValue(Field);
        return Operator switch
        {
            StrategyComparisonOperator.GreaterThan => value > Threshold,
            StrategyComparisonOperator.GreaterThanOrEqual => value >= Threshold,
            StrategyComparisonOperator.LessThan => value < Threshold,
            StrategyComparisonOperator.LessThanOrEqual => value <= Threshold,
            StrategyComparisonOperator.Equal => value == Threshold,
            _ => throw new ArgumentOutOfRangeException(nameof(Operator))
        };
    }
}

internal sealed record StrategyBetweenExpression : StrategyExpression
{
    internal StrategyBetweenExpression(
        Guid id,
        StrategyConditionField field,
        long minimum,
        long maximum) : base(id)
    {
        if (minimum > maximum)
            throw new ArgumentException("BETWEEN minimum cannot exceed maximum.");
        Field = field;
        Minimum = minimum;
        Maximum = maximum;
    }

    internal StrategyConditionField Field { get; }
    internal long Minimum { get; }
    internal long Maximum { get; }

    internal override bool Evaluate(StrategyEvaluationContext context)
    {
        long value = context.GetValue(Field);
        return value >= Minimum && value <= Maximum;
    }
}

internal sealed record StrategyGroupExpression : StrategyExpression
{
    internal StrategyGroupExpression(
        Guid id,
        string name,
        StrategyLogicalOperator @operator,
        IReadOnlyList<StrategyExpression> children) : base(id)
    {
        Name = string.IsNullOrWhiteSpace(name) ? "Group" : name.Trim();
        Operator = @operator;
        Children = Array.AsReadOnly(children.ToArray());
    }

    internal string Name { get; }
    internal StrategyLogicalOperator Operator { get; }
    internal IReadOnlyList<StrategyExpression> Children { get; }

    internal override bool Evaluate(StrategyEvaluationContext context)
    {
        if (Children.Count == 0)
            return false;
        return Operator == StrategyLogicalOperator.And
            ? Children.All(child => child.Evaluate(context))
            : Children.Any(child => child.Evaluate(context));
    }

    internal StrategyGroupExpression WithChildren(
        IEnumerable<StrategyExpression> children) =>
        new(Id, Name, Operator, children.ToArray());
}

internal sealed record StrategyDefinition(
    string Name,
    StrategyGroupExpression Root)
{
    internal bool Evaluate(StrategyEvaluationContext context) =>
        Root.Evaluate(context);
}

/// <summary>
/// Builds an immutable logical expression tree independently from the Avalonia
/// view. The root is an AND group; named nested AND/OR groups act as explicit
/// parentheses.
/// </summary>
internal sealed class StrategyBuilder
{
    internal StrategyBuilder()
    {
        Root = new StrategyGroupExpression(
            Guid.NewGuid(),
            "Root",
            StrategyLogicalOperator.And,
            []);
    }

    internal StrategyGroupExpression Root { get; private set; }

    internal Guid AddComparison(
        Guid parentGroupId,
        StrategyConditionField field,
        StrategyComparisonOperator @operator,
        long threshold)
    {
        var expression = new StrategyComparisonExpression(
            Guid.NewGuid(), field, @operator, threshold);
        Add(parentGroupId, expression);
        return expression.Id;
    }

    internal Guid AddBetween(
        Guid parentGroupId,
        StrategyConditionField field,
        long minimum,
        long maximum)
    {
        var expression = new StrategyBetweenExpression(
            Guid.NewGuid(), field, minimum, maximum);
        Add(parentGroupId, expression);
        return expression.Id;
    }

    internal Guid AddGroup(
        Guid parentGroupId,
        string? name,
        StrategyLogicalOperator @operator)
    {
        var group = new StrategyGroupExpression(
            Guid.NewGuid(), name ?? string.Empty, @operator, []);
        Add(parentGroupId, group);
        return group.Id;
    }

    internal bool Remove(Guid expressionId)
    {
        if (expressionId == Root.Id)
            return false;
        Root = RemoveRecursive(Root, expressionId, out bool removed);
        return removed;
    }

    internal IEnumerable<(StrategyGroupExpression Group, int Depth)> EnumerateGroups()
        => EnumerateGroups(Root, 0);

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
        if (Root.Children.Count == 0)
        {
            strategy = null;
            error = "Add at least one condition.";
            return false;
        }
        StrategyGroupExpression? incomplete = FindIncompleteNestedGroup(Root, true);
        if (incomplete is not null)
        {
            strategy = null;
            error = $"Group '{incomplete.Name}' requires at least two conditions.";
            return false;
        }

        strategy = new StrategyDefinition(normalizedName, Root);
        error = null;
        return true;
    }

    private void Add(Guid parentGroupId, StrategyExpression expression)
    {
        Root = AddRecursive(Root, parentGroupId, expression, out bool added);
        if (!added)
            throw new ArgumentException("Unknown parent strategy group.", nameof(parentGroupId));
    }

    private static StrategyGroupExpression AddRecursive(
        StrategyGroupExpression group,
        Guid parentGroupId,
        StrategyExpression expression,
        out bool added)
    {
        if (group.Id == parentGroupId)
        {
            added = true;
            return group.WithChildren(group.Children.Append(expression));
        }

        var children = group.Children.ToArray();
        for (int index = 0; index < children.Length; index++)
        {
            if (children[index] is not StrategyGroupExpression childGroup)
                continue;
            StrategyGroupExpression replacement = AddRecursive(
                childGroup, parentGroupId, expression, out added);
            if (!added)
                continue;
            children[index] = replacement;
            return group.WithChildren(children);
        }
        added = false;
        return group;
    }

    private static StrategyGroupExpression RemoveRecursive(
        StrategyGroupExpression group,
        Guid expressionId,
        out bool removed)
    {
        int directIndex = group.Children
            .Select((child, index) => (child, index))
            .FirstOrDefault(item => item.child.Id == expressionId, (null!, -1))
            .index;
        if (directIndex >= 0)
        {
            removed = true;
            return group.WithChildren(group.Children.Where((_, index) =>
                index != directIndex));
        }

        var children = group.Children.ToArray();
        for (int index = 0; index < children.Length; index++)
        {
            if (children[index] is not StrategyGroupExpression childGroup)
                continue;
            StrategyGroupExpression replacement = RemoveRecursive(
                childGroup, expressionId, out removed);
            if (!removed)
                continue;
            children[index] = replacement;
            return group.WithChildren(children);
        }
        removed = false;
        return group;
    }

    private static IEnumerable<(StrategyGroupExpression Group, int Depth)>
        EnumerateGroups(StrategyGroupExpression group, int depth)
    {
        yield return (group, depth);
        foreach (StrategyGroupExpression child in group.Children
                     .OfType<StrategyGroupExpression>())
        {
            foreach ((StrategyGroupExpression nested, int nestedDepth) in
                     EnumerateGroups(child, depth + 1))
            {
                yield return (nested, nestedDepth);
            }
        }
    }

    private static StrategyGroupExpression? FindIncompleteNestedGroup(
        StrategyGroupExpression group,
        bool isRoot)
    {
        if (!isRoot && group.Children.Count < 2)
            return group;
        foreach (StrategyGroupExpression child in group.Children
                     .OfType<StrategyGroupExpression>())
        {
            StrategyGroupExpression? incomplete =
                FindIncompleteNestedGroup(child, false);
            if (incomplete is not null)
                return incomplete;
        }
        return null;
    }
}
