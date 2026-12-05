using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using MarketData.Core;

namespace DatasetToolTest.BackTestApp.Controls;

public sealed class StrategyBuilderTests
{
    [Fact]
    public void Builder_Creates_And_Evaluates_Nested_Logical_Groups()
    {
        var builder = new StrategyBuilder();
        Guid signalGroup = builder.AddGroup(
            builder.Root.Id,
            "Signal",
            StrategyLogicalOperator.Or);
        builder.AddComparison(signalGroup, StrategyConditionField.Close,
            StrategyComparisonOperator.GreaterThan,
            100 * MarketDataFormat.FixedPointScale);
        builder.AddComparison(signalGroup, StrategyConditionField.Volume,
            StrategyComparisonOperator.GreaterThanOrEqual, 1_000);
        builder.AddBetween(builder.Root.Id, StrategyConditionField.High,
            1 * MarketDataFormat.FixedPointScale,
            5 * MarketDataFormat.FixedPointScale);

        Assert.True(builder.TryCreate("Nested strategy",
            out StrategyDefinition? strategy, out string? error));

        Assert.Null(error);
        StrategyDefinition created = Assert.IsType<StrategyDefinition>(strategy);
        Assert.Equal(2, created.Root.Children.Count);
        StrategyGroupExpression group = Assert.IsType<StrategyGroupExpression>(
            created.Root.Children[0]);
        Assert.Equal("Signal", group.Name);
        Assert.Equal(StrategyLogicalOperator.Or, group.Operator);
        Assert.True(created.Evaluate(new StrategyEvaluationContext(
            0, 3 * MarketDataFormat.FixedPointScale, 0,
            101 * MarketDataFormat.FixedPointScale, 10)));
        Assert.False(created.Evaluate(new StrategyEvaluationContext(
            0, 7 * MarketDataFormat.FixedPointScale, 0,
            101 * MarketDataFormat.FixedPointScale, 10)));

        Assert.True(builder.Remove(group.Id));
        Assert.Equal(2, created.Root.Children.Count);
        Assert.Single(builder.Root.Children);
    }

    [Fact]
    public void Builder_Rejects_Empty_Or_Single_Child_Nested_Groups()
    {
        var builder = new StrategyBuilder();
        Guid group = builder.AddGroup(builder.Root.Id, "Incomplete",
            StrategyLogicalOperator.And);
        builder.AddComparison(group, StrategyConditionField.Close,
            StrategyComparisonOperator.Equal, 0);

        Assert.False(builder.TryCreate("Invalid",
            out StrategyDefinition? strategy, out string? error));

        Assert.Null(strategy);
        Assert.Contains("two", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Groups_Can_Be_Nested_Recursively()
    {
        var builder = new StrategyBuilder();
        Guid outer = builder.AddGroup(
            builder.Root.Id, "Outer", StrategyLogicalOperator.And);
        Guid inner = builder.AddGroup(
            outer, "Inner", StrategyLogicalOperator.Or);
        builder.AddComparison(inner, StrategyConditionField.Close,
            StrategyComparisonOperator.GreaterThan, 10);
        builder.AddComparison(inner, StrategyConditionField.Close,
            StrategyComparisonOperator.LessThan, -10);
        builder.AddBetween(outer, StrategyConditionField.Volume, 1, 5);

        Assert.True(builder.TryCreate(
            "Recursive", out StrategyDefinition? strategy, out _));
        Assert.Equal(
            [0, 1, 2],
            builder.EnumerateGroups().Select(item => item.Depth));
        Assert.True(strategy!.Evaluate(new StrategyEvaluationContext(
            0, 0, 0, 11, 3)));
    }

    [Theory]
    [InlineData(10, 10, 20, true)]
    [InlineData(20, 10, 20, true)]
    [InlineData(9, 10, 20, false)]
    [InlineData(21, 10, 20, false)]
    public void Between_Is_Inclusive(long value, long minimum, long maximum, bool expected)
    {
        var expression = new StrategyBetweenExpression(Guid.NewGuid(),
            StrategyConditionField.Volume, minimum, maximum);

        Assert.Equal(expected, expression.Evaluate(new StrategyEvaluationContext(
            0, 0, 0, 0, value)));
    }

    [AvaloniaFact]
    public void Control_Builds_An_Indented_Expandable_Tree()
    {
        var control = new StrategyBuilderControl();
        var window = new Window { Content = control };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            control.FindControl<TextBox>("StrategyNameInput")!.Text = "Breakout";
            ComboBox type = control.FindControl<ComboBox>("StrategyNodeTypeSelector")!;
            ComboBox parent = control.FindControl<ComboBox>("ParentGroupSelector")!;
            Button add = control.FindControl<Button>("AddStrategyConditionButton")!;

            type.SelectedIndex = 3;
            control.FindControl<TextBox>("GroupNameInput")!.Text = "Signal";
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, add));
            Assert.Equal(2, parent.ItemCount);

            parent.SelectedIndex = 1;
            type.SelectedIndex = 0;
            control.FindControl<ComboBox>("ConditionFieldSelector")!.SelectedIndex = 1;
            control.FindControl<ComboBox>("ConditionOperatorSelector")!.SelectedIndex = 0;
            control.FindControl<NumericUpDown>("ConditionValueInput")!.Value = 27_500;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, add));
            control.FindControl<NumericUpDown>("ConditionValueInput")!.Value = 27_600;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, add));

            parent.SelectedIndex = 0;
            type.SelectedIndex = 1;
            control.FindControl<NumericUpDown>("ConditionValueInput")!.Value = 27_000;
            control.FindControl<NumericUpDown>("ConditionSecondValueInput")!.Value = 28_000;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, add));
            Dispatcher.UIThread.RunJobs();

            StrategyTreeControl tree = control.FindControl<StrategyTreeControl>(
                "StrategyConditionTree")!;
            Assert.Equal(4, tree.Test_NodeCount);
            Assert.Equal(2, tree.Test_MaxDepth);

            control.FindControl<Button>("CreateStrategyButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            StrategyDefinition created = Assert.IsType<StrategyDefinition>(
                control.CreatedStrategy);
            Assert.Equal(2, created.Root.Children.Count);
            Assert.IsType<StrategyBetweenExpression>(created.Root.Children[1]);
        }
        finally
        {
            window.Close();
        }
    }
}
