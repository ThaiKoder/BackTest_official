using Avalonia.Controls;
using Avalonia.Interactivity;
using BacktestApp.Controls;
using MarketData.Core;
using System;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Views;

public partial class StrategyBuilderControl : UserControl
{
    private static readonly StrategyConditionField[] Fields =
        Enum.GetValues<StrategyConditionField>();
    private static readonly StrategyComparisonOperator[] Operators =
        Enum.GetValues<StrategyComparisonOperator>();
    private static readonly string[] FieldLabels =
        ["O · Open", "H · High", "L · Low", "C · Close", "V · Volume"];
    private static readonly string[] OperatorLabels = [">", ">=", "<", "<=", "=", "!="];

    private readonly StrategyBuilder _builder = new();

    public StrategyBuilderControl()
    {
        InitializeComponent();
        ConditionFieldSelector.ItemsSource = FieldLabels;
        ConditionOperatorSelector.ItemsSource = OperatorLabels;
        ConditionFieldSelector.SelectedIndex = 3;
        ConditionOperatorSelector.SelectedIndex = 0;
        RefreshConditions();
    }

    internal StrategyDefinition? CreatedStrategy { get; private set; }
    internal event Action<StrategyDefinition>? StrategyCreated;

    private void AddCondition_Click(object? sender, RoutedEventArgs e)
    {
        if (ConditionFieldSelector.SelectedIndex is < 0 or >= 5 ||
            ConditionOperatorSelector.SelectedIndex is < 0 or >= 6 ||
            ConditionValueInput.Value is not decimal value)
        {
            StrategyBuilderStatusText.Text = "Condition incomplète.";
            return;
        }

        StrategyConditionField field = Fields[ConditionFieldSelector.SelectedIndex];
        long threshold;
        try
        {
            threshold = field == StrategyConditionField.Volume
                ? decimal.ToInt64(decimal.Round(value, 0, MidpointRounding.AwayFromZero))
                : decimal.ToInt64(value * MarketDataFormat.FixedPointScale);
        }
        catch (OverflowException)
        {
            StrategyBuilderStatusText.Text = "Valeur hors limites.";
            return;
        }

        _builder.AddCondition(new StrategyCondition(
            field,
            Operators[ConditionOperatorSelector.SelectedIndex],
            threshold));
        CreatedStrategy = null;
        RefreshConditions();
        StrategyBuilderStatusText.Text = "Condition ajoutée.";
    }

    private void RemoveCondition_Click(object? sender, RoutedEventArgs e)
    {
        if (!_builder.RemoveConditionAt(StrategyConditionList.SelectedIndex))
        {
            StrategyBuilderStatusText.Text = "Sélectionnez une condition à supprimer.";
            return;
        }

        CreatedStrategy = null;
        RefreshConditions();
        StrategyBuilderStatusText.Text = "Condition supprimée.";
    }

    private void CreateStrategy_Click(object? sender, RoutedEventArgs e)
    {
        if (!_builder.TryCreate(
                StrategyNameInput.Text,
                out StrategyDefinition? strategy,
                out string? error))
        {
            StrategyBuilderStatusText.Text = error;
            return;
        }

        StrategyDefinition created = strategy!;
        CreatedStrategy = created;
        StrategyBuilderStatusText.Text =
            $"Stratégie « {created.Name} » créée avec {created.Conditions.Count} condition(s).";
        StrategyCreated?.Invoke(created);
    }

    private void RefreshConditions()
    {
        StrategyConditionList.ItemsSource = _builder.Conditions
            .Select(FormatCondition)
            .ToArray();
        RemoveStrategyConditionButton.IsEnabled = _builder.Conditions.Count > 0;
        CreateStrategyButton.IsEnabled = _builder.Conditions.Count > 0;
    }

    private static string FormatCondition(StrategyCondition condition)
    {
        string field = FieldLabels[(int)condition.Field];
        string comparison = OperatorLabels[(int)condition.Operator];
        string threshold = condition.Field == StrategyConditionField.Volume
            ? condition.Threshold.ToString("N0", CultureInfo.InvariantCulture)
            : (condition.Threshold / (decimal)MarketDataFormat.FixedPointScale)
                .ToString("0.#########", CultureInfo.InvariantCulture);
        return $"{field}  {comparison}  {threshold}";
    }
}
