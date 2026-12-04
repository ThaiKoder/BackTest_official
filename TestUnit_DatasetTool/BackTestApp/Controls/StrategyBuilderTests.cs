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
    public void Builder_Creates_An_Immutable_Named_Strategy_From_Conditions()
    {
        var builder = new StrategyBuilder();
        builder.AddCondition(new StrategyCondition(
            StrategyConditionField.Close,
            StrategyComparisonOperator.GreaterThan,
            100 * MarketDataFormat.FixedPointScale));
        builder.AddCondition(new StrategyCondition(
            StrategyConditionField.Volume,
            StrategyComparisonOperator.GreaterThanOrEqual,
            1_000));

        Assert.True(builder.TryCreate("Momentum", out StrategyDefinition? strategy,
            out string? error));

        Assert.Null(error);
        StrategyDefinition created = Assert.IsType<StrategyDefinition>(strategy);
        Assert.Equal("Momentum", created.Name);
        Assert.Equal(2, created.Conditions.Count);
        builder.RemoveConditionAt(0);
        Assert.Equal(2, created.Conditions.Count);
        Assert.Single(builder.Conditions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Builder_Rejects_Missing_Name_Or_Conditions(string name)
    {
        var builder = new StrategyBuilder();

        Assert.False(builder.TryCreate(name, out StrategyDefinition? strategy,
            out string? error));

        Assert.Null(strategy);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [AvaloniaFact]
    public void Control_Adds_Removes_And_Creates_A_Strategy()
    {
        var control = new StrategyBuilderControl();
        var window = new Window { Content = control };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            control.FindControl<TextBox>("StrategyNameInput")!.Text = "Breakout";
            control.FindControl<ComboBox>("ConditionFieldSelector")!.SelectedIndex = 1;
            control.FindControl<ComboBox>("ConditionOperatorSelector")!.SelectedIndex = 0;
            control.FindControl<NumericUpDown>("ConditionValueInput")!.Value = 27_500;
            Button add = control.FindControl<Button>("AddStrategyConditionButton")!;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, add));

            ListBox conditions = control.FindControl<ListBox>("StrategyConditionList")!;
            Assert.Single(conditions.Items.Cast<object>());
            Button create = control.FindControl<Button>("CreateStrategyButton")!;
            create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, create));

            StrategyDefinition created = Assert.IsType<StrategyDefinition>(
                control.CreatedStrategy);
            StrategyCondition condition = Assert.Single(created.Conditions);
            Assert.Equal(StrategyConditionField.High, condition.Field);
            Assert.Equal(
                27_500 * MarketDataFormat.FixedPointScale,
                condition.Threshold);

            conditions.SelectedIndex = 0;
            Button remove = control.FindControl<Button>(
                "RemoveStrategyConditionButton")!;
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, remove));
            Assert.Empty(conditions.Items.Cast<object>());
        }
        finally
        {
            window.Close();
        }
    }
}
