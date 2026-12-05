using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using LucideAvalonia;
using LucideAvalonia.Enum;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace BacktestApp.Controls;

public sealed partial class StrategyTreeControl : UserControl
{
    private static readonly string[] LogicalOperatorLabels = ["AND", "OR"];
    private Guid? _selectedId;
    private Guid? _draggedId;
    private Point _dragOrigin;
    private readonly Dictionary<Guid, Button> _buttons = new();
    private int _nodeCount;
    private int _maxDepth;

    public StrategyTreeControl() => InitializeComponent();

    internal event Action<Guid>? SelectionChanged;
    internal event Action<Guid, string, StrategyLogicalOperator>? GroupChanged;
    internal event Action<Guid, Guid, int>? MoveRequested;
    internal Guid? SelectedId => _selectedId;
    internal int Test_NodeCount => _nodeCount;
    internal int Test_MaxDepth => _maxDepth;

    internal void SetRoot(StrategyGroupExpression root)
    {
        TreePanel.Children.Clear();
        _buttons.Clear();
        _nodeCount = 0;
        _maxDepth = 0;
        TreePanel.Children.Add(CreateGroupNode(root, root.Id, 0, 0, true));
        if (_selectedId.HasValue && !Contains(root, _selectedId.Value))
            _selectedId = null;
    }

    private Control CreateNode(
        StrategyExpression expression,
        Guid parentGroupId,
        int siblingIndex,
        int depth)
    {
        _nodeCount++;
        _maxDepth = Math.Max(_maxDepth, depth);
        return expression is StrategyGroupExpression group
            ? CreateGroupNode(group, parentGroupId, siblingIndex, depth, false)
            : CreateLeafNode(expression, parentGroupId, siblingIndex);
    }

    private Control CreateGroupNode(
        StrategyGroupExpression group,
        Guid parentGroupId,
        int siblingIndex,
        int depth,
        bool isRoot)
    {
        var children = new StackPanel
        {
            Margin = new Thickness(isRoot ? 18 : 20, 3, 0, 0),
            Spacing = 3
        };
        for (int index = 0; index < group.Children.Count; index++)
            children.Children.Add(CreateNode(group.Children[index], group.Id, index, depth + 1));

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,84"),
            ColumnSpacing = 5,
            Tag = (group.Id, parentGroupId, siblingIndex, true)
        };
        header.Children.Add(CreateDragHandle(
            group.Id, parentGroupId, siblingIndex, isRoot));

        var name = new TextBox
        {
            Text = group.Name,
            MinWidth = 120,
            Height = 28,
            Padding = new Thickness(7, 2),
            Tag = group.Id
        };
        AutomationProperties.SetName(name, $"Name of strategy group {group.Name}");
        name.LostFocus += GroupName_LostFocus;
        Grid.SetColumn(name, 1);
        header.Children.Add(name);

        var logicalOperator = new ComboBox
        {
            ItemsSource = LogicalOperatorLabels,
            SelectedIndex = group.Operator == StrategyLogicalOperator.And ? 0 : 1,
            Height = 28,
            Tag = group.Id
        };
        AutomationProperties.SetName(logicalOperator, $"Operator of strategy group {group.Name}");
        logicalOperator.SelectionChanged += GroupOperator_SelectionChanged;
        Grid.SetColumn(logicalOperator, 2);
        header.Children.Add(logicalOperator);

        return new Expander
        {
            IsExpanded = true,
            Header = header,
            Content = children,
            Tag = (group.Id, parentGroupId, siblingIndex, true)
        };
    }

    private Control CreateLeafNode(
        StrategyExpression expression,
        Guid parentGroupId,
        int siblingIndex)
    {
        Button button = CreateSelectionButton(expression.Id, Format(expression));
        button.Tag = (expression.Id, parentGroupId, siblingIndex, false);
        AddDragHandlers(button);
        return button;
    }

    private Button CreateDragHandle(
        Guid id,
        Guid parentGroupId,
        int siblingIndex,
        bool isRoot)
    {
        var button = new Button
        {
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            Content = new Lucide
            {
                Icon = LucideIconNames.GripVertical,
                Width = 13,
                Height = 13,
                StrokeThickness = 1.5
            },
            Tag = (id, parentGroupId, siblingIndex, false),
            IsEnabled = !isRoot,
            Cursor = new Cursor(isRoot ? StandardCursorType.Arrow : StandardCursorType.SizeAll)
        };
        button.Classes.Add("toolbar");
        AutomationProperties.SetName(button, isRoot ? "Root strategy group" : "Drag strategy group");
        button.Click += Node_Click;
        if (!isRoot)
            AddDragHandlers(button);
        _buttons[id] = button;
        return button;
    }

    private Button CreateSelectionButton(Guid id, string text)
    {
        var button = new Button
        {
            Content = text,
            MinHeight = 28,
            Padding = new Thickness(8, 3),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Cursor = new Cursor(StandardCursorType.SizeAll)
        };
        button.Classes.Add("terminal-action");
        button.Classes.Add("strategy-node");
        if (_selectedId == id)
            button.Classes.Add("selected");
        _buttons[id] = button;
        button.Click += Node_Click;
        return button;
    }

    private void AddDragHandlers(Control control)
    {
        control.AddHandler(
            PointerPressedEvent,
            DragHandle_PointerPressed,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        control.AddHandler(
            PointerMovedEvent,
            DragHandle_PointerMoved,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        control.AddHandler(
            PointerReleasedEvent,
            DragHandle_PointerReleased,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
    }

    private void Node_Click(object? sender, RoutedEventArgs e)
    {
        Guid? id = sender switch
        {
            Button { Tag: Guid directId } => directId,
            Button { Tag: ValueTuple<Guid, Guid, int, bool> target } => target.Item1,
            _ => null
        };
        if (id is not Guid selected)
            return;
        if (_selectedId is Guid previous && _buttons.TryGetValue(previous, out Button? old))
            old.Classes.Remove("selected");
        _selectedId = selected;
        if (sender is Button button && !button.Classes.Contains("selected"))
            button.Classes.Add("selected");
        SelectionChanged?.Invoke(selected);
    }

    private void GroupName_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { Tag: Guid id } textBox)
            GroupChanged?.Invoke(id, textBox.Text ?? string.Empty, FindOperator(id));
    }

    private void GroupOperator_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { Tag: Guid id } selector || selector.SelectedIndex < 0)
            return;
        GroupChanged?.Invoke(
            id,
            FindName(id),
            selector.SelectedIndex == 0 ? StrategyLogicalOperator.And : StrategyLogicalOperator.Or);
    }

    private string FindName(Guid id)
    {
        foreach (Visual visual in this.GetVisualDescendants())
            if (visual is TextBox { Tag: Guid candidate } textBox && candidate == id)
                return textBox.Text ?? string.Empty;
        return string.Empty;
    }

    private StrategyLogicalOperator FindOperator(Guid id)
    {
        foreach (Visual visual in this.GetVisualDescendants())
            if (visual is ComboBox { Tag: Guid candidate } selector && candidate == id)
                return selector.SelectedIndex == 1
                    ? StrategyLogicalOperator.Or
                    : StrategyLogicalOperator.And;
        return StrategyLogicalOperator.And;
    }

    private void DragHandle_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
            return;
        _draggedId = sender switch
        {
            Button { Tag: Guid id } => id,
            Button { Tag: ValueTuple<Guid, Guid, int, bool> target } => target.Item1,
            _ => null
        };
        if (!_draggedId.HasValue)
            return;
        _dragOrigin = point.Position;
        e.Pointer.Capture(sender as Control);
        e.Handled = true;
    }

    private void DragHandle_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_draggedId.HasValue)
            return;
        Point current = e.GetPosition(this);
        if (Math.Abs(current.X - _dragOrigin.X) + Math.Abs(current.Y - _dragOrigin.Y) > 4)
            Cursor = new Cursor(StandardCursorType.SizeAll);
    }

    private void DragHandle_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_draggedId is not Guid sourceId)
            return;
        object? hit = this.InputHitTest(e.GetPosition(this));
        if (TryFindDropTarget(hit as Visual, out var target))
        {
            Guid targetGroupId = target.IsGroup ? target.ExpressionId : target.ParentGroupId;
            int targetIndex = target.IsGroup ? int.MaxValue : target.SiblingIndex;
            MoveRequested?.Invoke(sourceId, targetGroupId, targetIndex);
        }
        _draggedId = null;
        Cursor = Cursor.Default;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private static bool TryFindDropTarget(
        Visual? visual,
        out (Guid ExpressionId, Guid ParentGroupId, int SiblingIndex, bool IsGroup) target)
    {
        for (Visual? current = visual; current is not null; current = current.GetVisualParent())
        {
            if (current is Control { Tag: ValueTuple<Guid, Guid, int, bool> value })
            {
                target = value;
                return true;
            }
        }
        target = default;
        return false;
    }

    private static bool Contains(StrategyGroupExpression group, Guid id)
    {
        if (group.Id == id)
            return true;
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
        StrategyGroupExpression group => $"{group.Name}  ·  {FormatLogical(group.Operator)}",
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
