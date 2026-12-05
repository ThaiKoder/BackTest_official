using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace BacktestApp.Controls;

public sealed partial class StrategyTreeControl : UserControl
{
    private Guid? _selectedId;
    private readonly Dictionary<Guid, Button> _buttons = new();
    private int _nodeCount;
    private int _maxDepth;

    public StrategyTreeControl()
    {
        InitializeComponent();
    }

    internal event Action<Guid>? SelectionChanged;
    internal Guid? SelectedId => _selectedId;
    internal int Test_NodeCount => _nodeCount;
    internal int Test_MaxDepth => _maxDepth;

    internal void SetRoot(StrategyGroupExpression root)
    {
        TreePanel.Children.Clear();
        _buttons.Clear();
        _nodeCount = 0;
        _maxDepth = 0;
        foreach (StrategyExpression child in root.Children)
            TreePanel.Children.Add(CreateNode(child, 1));
        if (_selectedId.HasValue && !Contains(root, _selectedId.Value))
            _selectedId = null;
    }

    private Control CreateNode(StrategyExpression expression, int depth)
    {
        _nodeCount++;
        _maxDepth = Math.Max(_maxDepth, depth);
        if (expression is StrategyGroupExpression group)
        {
            var children = new StackPanel
            {
                Margin = new Thickness(18, 2, 0, 0),
                Spacing = 3
            };
            foreach (StrategyExpression child in group.Children)
                children.Children.Add(CreateNode(child, depth + 1));
            return new Expander
            {
                IsExpanded = true,
                Header = CreateSelectionButton(
                    group.Id,
                    $"{group.Name}  ·  {FormatLogical(group.Operator)}"),
                Content = children
            };
        }
        return CreateSelectionButton(expression.Id, Format(expression));
    }

    private Button CreateSelectionButton(Guid id, string text)
    {
        var button = new Button
        {
            Tag = id,
            Content = text,
            MinHeight = 28,
            Padding = new Thickness(8, 3),
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left
        };
        button.Classes.Add("terminal-action");
        button.Classes.Add("strategy-node");
        if (_selectedId == id)
            button.Classes.Add("selected");
        _buttons[id] = button;
        button.Click += Node_Click;
        return button;
    }

    private void Node_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id } button)
            return;
        if (_selectedId is Guid previous && _buttons.TryGetValue(previous, out Button? old))
            old.Classes.Remove("selected");
        _selectedId = id;
        if (!button.Classes.Contains("selected"))
            button.Classes.Add("selected");
        SelectionChanged?.Invoke(id);
    }

    private static bool Contains(StrategyGroupExpression group, Guid id)
    {
        foreach (StrategyExpression child in group.Children)
        {
            if (child.Id == id)
                return true;
            if (child is StrategyGroupExpression nested && Contains(nested, id))
                return true;
        }
        return false;
    }

    internal static string Format(StrategyExpression expression) => expression switch
    {
        StrategyComparisonExpression comparison =>
            $"{FormatField(comparison.Field)}  {FormatComparison(comparison.Operator)}  " +
            FormatValue(comparison.Field, comparison.Threshold),
        StrategyBetweenExpression between =>
            $"{FormatField(between.Field)}  BETWEEN  " +
            $"{FormatValue(between.Field, between.Minimum)}  AND  " +
            FormatValue(between.Field, between.Maximum),
        StrategyGroupExpression group =>
            $"{group.Name}  ·  {FormatLogical(group.Operator)}",
        _ => throw new ArgumentOutOfRangeException(nameof(expression))
    };

    internal static string FormatField(StrategyConditionField field) => field switch
    {
        StrategyConditionField.Open => "O · Open",
        StrategyConditionField.High => "H · High",
        StrategyConditionField.Low => "L · Low",
        StrategyConditionField.Close => "C · Close",
        StrategyConditionField.Volume => "V · Volume",
        _ => throw new ArgumentOutOfRangeException(nameof(field))
    };

    private static string FormatComparison(StrategyComparisonOperator @operator) =>
        @operator switch
        {
            StrategyComparisonOperator.GreaterThan => ">",
            StrategyComparisonOperator.GreaterThanOrEqual => ">=",
            StrategyComparisonOperator.LessThan => "<",
            StrategyComparisonOperator.LessThanOrEqual => "<=",
            StrategyComparisonOperator.Equal => "=",
            _ => throw new ArgumentOutOfRangeException(nameof(@operator))
        };

    private static string FormatLogical(StrategyLogicalOperator @operator) =>
        @operator == StrategyLogicalOperator.And ? "AND" : "OR";

    private static string FormatValue(StrategyConditionField field, long value) =>
        field == StrategyConditionField.Volume
            ? value.ToString("N0", CultureInfo.InvariantCulture)
            : (value / (decimal)MarketDataFormat.FixedPointScale)
                .ToString("0.#########", CultureInfo.InvariantCulture);
}
