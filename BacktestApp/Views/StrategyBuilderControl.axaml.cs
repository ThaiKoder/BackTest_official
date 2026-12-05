using Avalonia.Controls;
using Avalonia.Interactivity;
using BacktestApp.Controls;
using MarketData.Core;
using System;
using System.Linq;

namespace BacktestApp.Views;

public partial class StrategyBuilderControl : UserControl
{
    private enum StrategyNodeType : byte
    {
        Comparison,
        Between,
        AndGroup,
        OrGroup
    }

    private sealed record GroupChoice(Guid Id, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly StrategyConditionField[] Fields =
        Enum.GetValues<StrategyConditionField>();
    private static readonly StrategyComparisonOperator[] Operators =
        Enum.GetValues<StrategyComparisonOperator>();
    private static readonly string[] FieldLabels =
        ["O · Open", "H · High", "L · Low", "C · Close", "V · Volume"];
    private static readonly string[] OperatorLabels = [">", ">=", "<", "<=", "="];
    private static readonly string[] NodeTypeLabels =
        ["Condition", "BETWEEN", "Groupe AND", "Groupe OR"];

    private readonly StrategyBuilder _builder = new();

    public StrategyBuilderControl()
    {
        InitializeComponent();
        ConditionFieldSelector.ItemsSource = FieldLabels;
        ConditionOperatorSelector.ItemsSource = OperatorLabels;
        StrategyNodeTypeSelector.ItemsSource = NodeTypeLabels;
        ConditionFieldSelector.SelectedIndex = 3;
        ConditionOperatorSelector.SelectedIndex = 0;
        StrategyNodeTypeSelector.SelectedIndex = 0;
        StrategyConditionTree.SelectionChanged += Tree_SelectionChanged;
        StrategyConditionTree.GroupChanged += Tree_GroupChanged;
        StrategyConditionTree.MoveRequested += Tree_MoveRequested;
        RefreshTree();
        RefreshEditorVisibility();
    }

    internal StrategyDefinition? CreatedStrategy { get; private set; }
    internal event Action<StrategyDefinition>? StrategyCreated;
    internal event Action? StrategyReset;

    private void StrategyNodeTypeSelector_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e) => RefreshEditorVisibility();

    private void AddCondition_Click(object? sender, RoutedEventArgs e)
    {
        if (ParentGroupSelector.SelectedItem is not GroupChoice parent ||
            StrategyNodeTypeSelector.SelectedIndex is < 0 or > 3)
        {
            StrategyBuilderStatusText.Text = "Sélectionnez un groupe parent.";
            return;
        }

        StrategyNodeType type = (StrategyNodeType)StrategyNodeTypeSelector.SelectedIndex;
        try
        {
            switch (type)
            {
                case StrategyNodeType.Comparison:
                    AddComparison(parent.Id);
                    break;
                case StrategyNodeType.Between:
                    AddBetween(parent.Id);
                    break;
                case StrategyNodeType.AndGroup:
                case StrategyNodeType.OrGroup:
                    _builder.AddGroup(
                        parent.Id,
                        GroupNameInput.Text,
                        type == StrategyNodeType.AndGroup
                            ? StrategyLogicalOperator.And
                            : StrategyLogicalOperator.Or);
                    GroupNameInput.Text = string.Empty;
                    break;
            }
        }
        catch (Exception exception) when (
            exception is OverflowException or ArgumentException)
        {
            StrategyBuilderStatusText.Text = exception.Message;
            return;
        }

        CreatedStrategy = null;
        RefreshTree(parent.Id);
        StrategyBuilderStatusText.Text = "Élément ajouté.";
    }

    private void AddComparison(Guid parentId)
    {
        if (!TryReadField(out StrategyConditionField field) ||
            ConditionOperatorSelector.SelectedIndex is < 0 or >= 5 ||
            ConditionValueInput.Value is not decimal value)
        {
            throw new ArgumentException("Condition incomplète.");
        }
        _builder.AddComparison(
            parentId,
            field,
            Operators[ConditionOperatorSelector.SelectedIndex],
            ConvertValue(field, value));
    }

    private void AddBetween(Guid parentId)
    {
        if (!TryReadField(out StrategyConditionField field) ||
            ConditionValueInput.Value is not decimal minimum ||
            ConditionSecondValueInput.Value is not decimal maximum)
        {
            throw new ArgumentException("BETWEEN incomplet.");
        }
        _builder.AddBetween(
            parentId,
            field,
            ConvertValue(field, minimum),
            ConvertValue(field, maximum));
    }

    private void RemoveCondition_Click(object? sender, RoutedEventArgs e)
    {
        if (StrategyConditionTree.SelectedId is not Guid selected ||
            !_builder.Remove(selected))
        {
            StrategyBuilderStatusText.Text = "Sélectionnez un élément à supprimer.";
            return;
        }

        CreatedStrategy = null;
        RefreshTree();
        StrategyBuilderStatusText.Text = "Élément supprimé.";
    }

    private void ResetStrategy_Click(object? sender, RoutedEventArgs e)
    {
        _builder.Reset();
        CreatedStrategy = null;
        StrategyNameInput.Text = string.Empty;
        RefreshTree();
        StrategyBuilderStatusText.Text = "Stratégie réinitialisée.";
        StrategyReset?.Invoke();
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
        int nodeCount = CountNodes(created.Root);
        StrategyBuilderStatusText.Text =
            $"Stratégie « {created.Name} » créée avec {nodeCount} élément(s).";
        StrategyCreated?.Invoke(created);
    }

    private void Tree_SelectionChanged(Guid id)
    {
        RemoveStrategyConditionButton.IsEnabled = true;
    }

    private void Tree_GroupChanged(
        Guid id,
        string name,
        StrategyLogicalOperator @operator)
    {
        if (!_builder.UpdateGroup(id, name, @operator))
            return;
        CreatedStrategy = null;
        RefreshGroupChoices(id);
        StrategyBuilderStatusText.Text = "Groupe mis à jour.";
    }

    private void Tree_MoveRequested(Guid sourceId, Guid targetGroupId, int targetIndex)
    {
        if (!_builder.Move(sourceId, targetGroupId, targetIndex))
        {
            StrategyBuilderStatusText.Text =
                "Déplacement impossible : une imbrication ne peut pas se contenir elle-même.";
            return;
        }
        CreatedStrategy = null;
        RefreshTree(targetGroupId);
        StrategyBuilderStatusText.Text = "Ordre des conditions mis à jour.";
    }

    private void RefreshTree(Guid? preferredParent = null)
    {
        RefreshGroupChoices(preferredParent);
        StrategyConditionTree.SetRoot(_builder.Root);
        RemoveStrategyConditionButton.IsEnabled =
            StrategyConditionTree.SelectedId.HasValue;
        CreateStrategyButton.IsEnabled = _builder.Root.Children.Count > 0;
    }

    private void RefreshGroupChoices(Guid? preferredParent = null)
    {
        Guid selectedParent = preferredParent ??
            (ParentGroupSelector.SelectedItem as GroupChoice)?.Id ??
            _builder.Root.Id;
        GroupChoice[] groups = _builder.EnumerateGroups()
            .Select(item => new GroupChoice(
                item.Group.Id,
                item.Depth == 0
                    ? $"{item.Group.Name} · " +
                      item.Group.Operator.ToString().ToUpperInvariant()
                    : $"{new string(' ', item.Depth * 3)}↳ " +
                      $"{item.Group.Name} · {item.Group.Operator.ToString().ToUpperInvariant()}"))
            .ToArray();
        ParentGroupSelector.ItemsSource = groups;
        ParentGroupSelector.SelectedItem = groups.FirstOrDefault(group =>
            group.Id == selectedParent) ?? groups[0];
    }

    private void RefreshEditorVisibility()
    {
        StrategyNodeType type = StrategyNodeTypeSelector.SelectedIndex is >= 0 and <= 3
            ? (StrategyNodeType)StrategyNodeTypeSelector.SelectedIndex
            : StrategyNodeType.Comparison;
        bool isGroup = type is StrategyNodeType.AndGroup or StrategyNodeType.OrGroup;
        bool isBetween = type == StrategyNodeType.Between;
        ConditionFieldSelector.IsVisible = !isGroup;
        ConditionOperatorSelector.IsVisible = type == StrategyNodeType.Comparison;
        ConditionValueInput.IsVisible = !isGroup;
        ConditionSecondValueInput.IsVisible = isBetween;
        GroupNameLabel.IsVisible = isGroup;
        GroupNameInput.IsVisible = isGroup;
    }

    private bool TryReadField(out StrategyConditionField field)
    {
        int index = ConditionFieldSelector.SelectedIndex;
        if (index is < 0 or >= 5)
        {
            field = default;
            return false;
        }
        field = Fields[index];
        return true;
    }

    private static long ConvertValue(StrategyConditionField field, decimal value) =>
        field == StrategyConditionField.Volume
            ? decimal.ToInt64(decimal.Round(value, 0, MidpointRounding.AwayFromZero))
            : decimal.ToInt64(value * MarketDataFormat.FixedPointScale);

    private static int CountNodes(StrategyGroupExpression group) =>
        group.Children.Sum(child => 1 +
            (child is StrategyGroupExpression nested ? CountNodes(nested) : 0));
}
