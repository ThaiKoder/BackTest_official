using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

internal sealed partial class PriceActionNodeCanvas : UserControl
{
    private static readonly IReadOnlyDictionary<IndicatorValueType, string> PortColors =
        new Dictionary<IndicatorValueType, string>
        {
            [IndicatorValueType.Number] = "#4EA1FF",
            [IndicatorValueType.Boolean] = "#F5C451",
            [IndicatorValueType.Point] = "#B783FF",
            [IndicatorValueType.Zone] = "#37C99B",
            [IndicatorValueType.Segment] = "#FF8A65",
            [IndicatorValueType.Series] = "#56D6E4"
        };

    private PriceActionConfigurationStore? _store;
    private IReadOnlyList<PriceActionCatalogEntry> _catalog = [];
    private readonly HashSet<Guid> _selection = [];
    private readonly Stack<Snapshot> _undo = [];
    private readonly Stack<Snapshot> _redo = [];
    private PortReference? _pendingOutput;
    private Guid? _dragNode;
    private Point _dragPointer;
    private PriceActionNodeVisual? _dragVisual;
    private double _zoom = 1;
    private bool _catalogDragActive;
    private const string CatalogDragFormat = "BacktestApp.PriceAction.CatalogId";

    internal event Action<Guid?>? SelectedNodeChanged;
    internal event Action<string>? StatusChanged;
    internal int Test_NodeCount => _store?.Items.Count ?? 0;
    internal string Test_HumanPort(string key) => HumanPort(key);
    internal void Test_MoveNode(Guid id, double x, double y)
    {
        if (_store is null)
        {
            throw new InvalidOperationException("The visual graph is not initialized.");
        }
        PushUndo();
        PriceActionNodeVisual visual = _store.Items.First(item => item.Id == id).Visual ??
            PriceActionNodeVisual.Default(0);
        _store.UpdateVisual(id, visual with { X = x, Y = y });
    }
    internal void Test_Undo() => Undo_Click(null, new RoutedEventArgs());

    public PriceActionNodeCanvas()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(GraphCanvas, true);
        DragDrop.AddDragOverHandler(GraphCanvas, GraphCanvas_DragOver);
        DragDrop.AddDropHandler(GraphCanvas, GraphCanvas_Drop);
        UpdateZoom();
    }

    internal async void BeginCatalogDrag(PointerEventArgs e, string catalogId)
    {
        if (_catalogDragActive || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        _catalogDragActive = true;
        try
        {
#pragma warning disable CS0618
            var data = new DataObject();
            data.Set(CatalogDragFormat, catalogId);
            await DragDrop.DoDragDrop(e, data, DragDropEffects.Copy);
#pragma warning restore CS0618
        }
        finally
        {
            _catalogDragActive = false;
        }
    }

    internal void Initialize(
        PriceActionConfigurationStore store,
        IReadOnlyList<PriceActionCatalogEntry> catalog)
    {
        if (_store is not null)
        {
            _store.Changed -= Store_Changed;
        }
        _store = store;
        _catalog = catalog;
        _store.Changed += Store_Changed;
        Rebuild();
    }

    private void Store_Changed(object? sender, EventArgs e)
    {
        _selection.RemoveWhere(id => _store?.Items.All(item => item.Id != id) != false);
        Rebuild();
    }

    private void Rebuild()
    {
        GraphCanvas.Children.Clear();
        if (_store is null)
        {
            return;
        }
        foreach (PriceActionWorkspaceConnection connection in _store.Connections)
        {
            AddConnectionPath(connection);
        }
        foreach (PriceActionWorkspaceConfiguration configuration in _store.Items
                     .OrderBy(item => (item.Visual ?? PriceActionNodeVisual.Default(0)).ZIndex))
        {
            AddNode(configuration);
        }
    }

    private void AddConnectionPath(PriceActionWorkspaceConnection connection)
    {
        if (_store is null)
        {
            return;
        }
        PriceActionWorkspaceConfiguration source = _store.Items.First(item =>
            item.Id == connection.SourceConfigurationId);
        PriceActionWorkspaceConfiguration target = _store.Items.First(item =>
            item.Id == connection.TargetConfigurationId);
        PriceActionCatalogEntry sourceEntry = Entry(source);
        PriceActionCatalogEntry targetEntry = Entry(target);
        PriceActionNodeVisual sourceVisual = source.Visual ?? PriceActionNodeVisual.Default(0);
        PriceActionNodeVisual targetVisual = target.Visual ?? PriceActionNodeVisual.Default(0);
        int sourceIndex = Math.Max(0, sourceEntry.Outputs.ToList().FindIndex(port =>
            port.Key == connection.SourceOutputKey));
        int targetIndex = Math.Max(0, targetEntry.Inputs.ToList().FindIndex(port =>
            port.Key == connection.TargetInputKey));
        double x1 = sourceVisual.X + sourceVisual.Width;
        double y1 = sourceVisual.Y + 92 + sourceIndex * 25;
        double x2 = targetVisual.X;
        double y2 = targetVisual.Y + 92 + targetIndex * 25;
        double bend = Math.Max(70, Math.Abs(x2 - x1) * 0.45);
        IndicatorValueType type = sourceEntry.Outputs[sourceIndex].ValueType;
        string geometry = FormattableString.Invariant(
            $"M {x1},{y1} C {x1 + bend},{y1} {x2 - bend},{y2} {x2},{y2}");
        var path = new Path
        {
            Data = Geometry.Parse(geometry),
            Stroke = Brush.Parse(ColorFor(type)),
            StrokeThickness = 2,
            Opacity = 0.82,
            Tag = connection
        };
        ToolTip.SetTip(path,
            $"{source.Name} · {HumanPort(connection.SourceOutputKey)} → " +
            $"{target.Name} · {HumanPort(connection.TargetInputKey)}\nClick to remove");
        path.PointerPressed += Connection_PointerPressed;
        GraphCanvas.Children.Add(path);
    }

    private void AddNode(PriceActionWorkspaceConfiguration configuration)
    {
        PriceActionCatalogEntry entry = Entry(configuration);
        PriceActionNodeVisual visual = configuration.Visual ?? PriceActionNodeVisual.Default(0);
        var card = new Border
        {
            Width = visual.Width,
            Background = Brush.Parse("#151C27"),
            BorderBrush = Brush.Parse(_selection.Contains(configuration.Id) ? "#4EA1FF" : "#334155"),
            BorderThickness = new Thickness(_selection.Contains(configuration.Id) ? 2 : 1),
            CornerRadius = new CornerRadius(6),
            Tag = configuration.Id
        };
        var content = new StackPanel();
        Border header = CreateHeader(configuration, entry);
        content.Children.Add(header);
        if (!visual.IsCollapsed)
        {
            if (IsCandle(entry))
            {
                content.Children.Add(CreateCandleBody(configuration, entry));
            }
            else if (IsRectangle(entry))
            {
                content.Children.Add(CreateShapeBody(configuration, entry, rectangle: true));
            }
            else if (IsLine(entry))
            {
                content.Children.Add(CreateShapeBody(configuration, entry, rectangle: false));
            }
            else
            {
                content.Children.Add(CreatePortBody(configuration, entry));
            }
            content.Children.Add(CreateOutputFooter(configuration));
        }
        card.Child = content;
        card.PointerPressed += Card_PointerPressed;
        Canvas.SetLeft(card, visual.X);
        Canvas.SetTop(card, visual.Y);
        card.SetValue(Panel.ZIndexProperty, visual.ZIndex + 10);
        GraphCanvas.Children.Add(card);
    }

    private Border CreateHeader(
        PriceActionWorkspaceConfiguration configuration,
        PriceActionCatalogEntry entry)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var labels = new StackPanel { Margin = new Thickness(10, 7) };
        var nameEditor = new TextBox
        {
            Text = configuration.Name,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush.Parse("#F3F6FA"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Tag = configuration.Id
        };
        nameEditor.PointerPressed += (_, args) => args.Handled = true;
        nameEditor.LostFocus += NameEditor_LostFocus;
        labels.Children.Add(nameEditor);
        labels.Children.Add(new TextBlock
        {
            Text = FriendlyNodeType(configuration, entry),
            FontSize = 10,
            Foreground = Brush.Parse("#91A0B5")
        });
        var collapse = new Button
        {
            Content = (configuration.Visual?.IsCollapsed ?? false) ? "+" : "−",
            Margin = new Thickness(4),
            Padding = new Thickness(7, 2),
            Tag = configuration.Id
        };
        Grid.SetColumn(collapse, 1);
        collapse.Click += Collapse_Click;
        grid.Children.Add(labels);
        grid.Children.Add(collapse);
        var header = new Border { Background = Brush.Parse("#202A38"), Child = grid };
        header.PointerPressed += Header_PointerPressed;
        header.PointerMoved += Header_PointerMoved;
        header.PointerReleased += Header_PointerReleased;
        return header;
    }

    private Control CreateOutputFooter(PriceActionWorkspaceConfiguration configuration)
    {
        string destination = configuration.Display.IsVisible
            ? configuration.Display.Kind == IndicatorDisplayKind.NumericSeries
                ? "OUTPUT · chart series"
                : "OUTPUT · main chart"
            : "CALCULATION ONLY · hidden";
        return new Border
        {
            Background = Brush.Parse("#101721"),
            Padding = new Thickness(9, 5),
            Child = new TextBlock
            {
                Text = destination,
                FontSize = 9,
                Foreground = Brush.Parse(configuration.Display.IsVisible
                    ? "#37C99B"
                    : "#7F8B9D")
            }
        };
    }

    private void NameEditor_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (_store is null || sender is not TextBox { Tag: Guid id } editor)
        {
            return;
        }
        PriceActionWorkspaceConfiguration node = _store.Items.First(item => item.Id == id);
        string name = editor.Text?.Trim() ?? string.Empty;
        if (name.Length == 0 || name == node.Name)
        {
            editor.Text = node.Name;
            return;
        }
        PushUndo();
        _store.Update(node with { Name = name });
        StatusChanged?.Invoke($"Node renamed to {name}.");
    }

    private Control CreatePortBody(
        PriceActionWorkspaceConfiguration configuration,
        PriceActionCatalogEntry entry)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            Margin = new Thickness(7, 7, 7, 10)
        };
        var inputs = new StackPanel { Spacing = 3 };
        var outputs = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Right };
        string? formula = DescribeFormula(configuration, entry);
        if (formula is not null)
        {
            var formulaText = new TextBlock
            {
                Text = formula,
                FontSize = 10,
                Foreground = Brush.Parse("#D8E0EA"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(3, 0, 3, 6)
            };
            Grid.SetColumnSpan(formulaText, 2);
            grid.RowDefinitions = new RowDefinitions("Auto,Auto");
            grid.Children.Add(formulaText);
            Grid.SetRow(inputs, 1);
            Grid.SetRow(outputs, 1);
        }
        foreach (IndicatorPortDefinition input in entry.Inputs)
        {
            inputs.Children.Add(CreatePortButton(configuration.Id, input, isOutput: false));
        }
        foreach (IndicatorPortDefinition output in entry.Outputs)
        {
            outputs.Children.Add(CreatePortButton(configuration.Id, output, isOutput: true));
        }
        grid.Children.Add(inputs);
        Grid.SetColumn(outputs, 1);
        grid.Children.Add(outputs);
        return grid;
    }

    private Control CreateCandleBody(
        PriceActionWorkspaceConfiguration configuration,
        PriceActionCatalogEntry entry)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("62,*"),
            Height = 158,
            Margin = new Thickness(10, 6, 8, 10)
        };
        var candle = new Canvas { Width = 60, Height = 145 };
        candle.Children.Add(new Line
        {
            StartPoint = new Point(30, 8), EndPoint = new Point(30, 137),
            Stroke = Brush.Parse("#20B486"), StrokeThickness = 3
        });
        var body = new Rectangle
        {
            Width = 28, Height = 58, Fill = Brush.Parse("#163F37"),
            Stroke = Brush.Parse("#20B486"), StrokeThickness = 2
        };
        Canvas.SetLeft(body, 16);
        Canvas.SetTop(body, 43);
        candle.Children.Add(body);
        grid.Children.Add(candle);
        var ports = new StackPanel { Spacing = 2 };
        Grid.SetColumn(ports, 1);
        string[] preferred =
        [
            CandleBuilderOutputKeys.High, CandleBuilderOutputKeys.HighPoint,
            CandleBuilderOutputKeys.Close, CandleBuilderOutputKeys.ClosePoint,
            CandleBuilderOutputKeys.Open, CandleBuilderOutputKeys.OpenPoint,
            CandleBuilderOutputKeys.Low, CandleBuilderOutputKeys.LowPoint,
            CandleBuilderOutputKeys.Volume
        ];
        foreach (string key in preferred)
        {
            IndicatorPortDefinition? output = entry.Outputs.FirstOrDefault(port => port.Key == key);
            if (output is not null)
            {
                ports.Children.Add(CreatePortButton(configuration.Id, output, isOutput: true));
            }
        }
        grid.Children.Add(ports);
        return grid;
    }

    private Control CreateShapeBody(
        PriceActionWorkspaceConfiguration configuration,
        PriceActionCatalogEntry entry,
        bool rectangle)
    {
        var panel = new StackPanel { Margin = new Thickness(8, 8, 8, 10), Spacing = 5 };
        var preview = new Canvas { Height = 64 };
        Shape shape = rectangle
            ? new Rectangle
            {
                Width = 120, Height = 45, Fill = Brush.Parse("#183B35"),
                Stroke = Brush.Parse("#37C99B"), StrokeThickness = 2
            }
            : new Line
            {
                StartPoint = new Point(18, 50), EndPoint = new Point(150, 12),
                Stroke = Brush.Parse("#FF8A65"), StrokeThickness = 3
            };
        if (shape is Rectangle)
        {
            Canvas.SetLeft(shape, 40);
            Canvas.SetTop(shape, 9);
        }
        preview.Children.Add(shape);
        panel.Children.Add(preview);
        panel.Children.Add(CreatePortBody(configuration, entry));
        return panel;
    }

    private Button CreatePortButton(
        Guid nodeId,
        IndicatorPortDefinition port,
        bool isOutput)
    {
        string label = HumanPort(port.Key);
        var button = new Button
        {
            Content = isOutput ? $"{label}  ●" : $"●  {label}",
            FontSize = 10,
            Padding = new Thickness(4, 2),
            HorizontalAlignment = isOutput ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Foreground = Brush.Parse(ColorFor(port.ValueType)),
            Background = Brushes.Transparent,
            Tag = new PortReference(nodeId, port.Key, port.ValueType, isOutput)
        };
        if (!isOutput && _store is not null && !_store.Connections.Any(connection =>
                connection.TargetConfigurationId == nodeId &&
                connection.TargetInputKey == port.Key))
        {
            button.Background = Brush.Parse("#351C24");
            button.BorderBrush = Brush.Parse("#7A3345");
        }
        ToolTip.SetTip(button, $"{label} · {port.ValueType}");
        button.Click += Port_Click;
        return button;
    }

    private void Port_Click(object? sender, RoutedEventArgs e)
    {
        if (_store is null || sender is not Button { Tag: PortReference port })
        {
            return;
        }
        if (port.IsOutput)
        {
            _pendingOutput = port;
            StatusChanged?.Invoke($"Output selected: {HumanPort(port.Key)}. Choose an input port.");
            return;
        }
        if (_pendingOutput is null)
        {
            StatusChanged?.Invoke("Choose an output port first, then an input port.");
            return;
        }
        try
        {
            PushUndo();
            _store.AddConnection(new PriceActionWorkspaceConnection(
                _pendingOutput.NodeId, _pendingOutput.Key, port.NodeId, port.Key), _catalog);
            StatusChanged?.Invoke(
                $"Connected {HumanPort(_pendingOutput.Key)} → {HumanPort(port.Key)}.");
            _pendingOutput = null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException)
        {
            if (_undo.Count > 0)
            {
                _undo.Pop();
            }
            StatusChanged?.Invoke(exception.Message);
        }
    }

    private void Card_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: Guid id })
        {
            return;
        }
        GraphCanvas.Focus();
        bool extend = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (!extend)
        {
            _selection.Clear();
        }
        if (!_selection.Add(id) && extend)
        {
            _selection.Remove(id);
        }
        SelectedNodeChanged?.Invoke(_selection.Count == 1 ? _selection.Single() : null);
        Rebuild();
        e.Handled = true;
    }

    private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_store is null || sender is not Border header ||
            header.Parent is not StackPanel || header.Parent.Parent is not Border { Tag: Guid id })
        {
            return;
        }
        _dragNode = id;
        _dragPointer = e.GetPosition(GraphCanvas);
        _dragVisual = _store.Items.First(item => item.Id == id).Visual ??
            PriceActionNodeVisual.Default(0);
        PushUndo();
        e.Pointer.Capture(header);
        e.Handled = true;
    }

    private void Header_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragNode is null || _dragVisual is null || sender is not Border header ||
            header.Parent?.Parent is not Border card)
        {
            return;
        }
        Point current = e.GetPosition(GraphCanvas);
        Canvas.SetLeft(card, Math.Max(0, _dragVisual.X + current.X - _dragPointer.X));
        Canvas.SetTop(card, Math.Max(0, _dragVisual.Y + current.Y - _dragPointer.Y));
    }

    private void Header_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_store is not null && _dragNode is Guid id && _dragVisual is not null &&
            sender is Border header && header.Parent?.Parent is Border card)
        {
            _store.UpdateVisual(id, _dragVisual with
            {
                X = Canvas.GetLeft(card),
                Y = Canvas.GetTop(card)
            });
            e.Pointer.Capture(null);
        }
        _dragNode = null;
        _dragVisual = null;
    }

    private void Collapse_Click(object? sender, RoutedEventArgs e)
    {
        if (_store is null || sender is not Button { Tag: Guid id })
        {
            return;
        }
        PushUndo();
        PriceActionNodeVisual visual = _store.Items.First(item => item.Id == id).Visual ??
            PriceActionNodeVisual.Default(0);
        _store.UpdateVisual(id, visual with { IsCollapsed = !visual.IsCollapsed });
    }

    private void Connection_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_store is not null && sender is Path { Tag: PriceActionWorkspaceConnection connection })
        {
            PushUndo();
            _store.RemoveConnection(connection);
            StatusChanged?.Invoke("Connection removed.");
            e.Handled = true;
        }
    }

    private void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (_store is null || _selection.Count == 0)
        {
            return;
        }
        PushUndo();
        foreach (Guid id in _selection.ToArray())
        {
            _store.Remove(id);
        }
        _selection.Clear();
        SelectedNodeChanged?.Invoke(null);
    }

    private void Duplicate_Click(object? sender, RoutedEventArgs e)
    {
        if (_store is null || _selection.Count == 0)
        {
            return;
        }
        PushUndo();
        Guid[] duplicates = _selection.Select(id => _store.Duplicate(id).Id).ToArray();
        _selection.Clear();
        foreach (Guid id in duplicates)
        {
            _selection.Add(id);
        }
        Rebuild();
    }

    private void PushUndo()
    {
        if (_store is null)
        {
            return;
        }
        _undo.Push(Capture());
        _redo.Clear();
    }

    private Snapshot Capture() => new(
        _store!.Items.ToArray(),
        _store.Connections.ToArray());

    private void Undo_Click(object? sender, RoutedEventArgs e)
    {
        if (_store is null || _undo.Count == 0)
        {
            return;
        }
        _redo.Push(Capture());
        Snapshot state = _undo.Pop();
        _store.Replace(state.Nodes, state.Connections);
    }

    private void Redo_Click(object? sender, RoutedEventArgs e)
    {
        if (_store is null || _redo.Count == 0)
        {
            return;
        }
        _undo.Push(Capture());
        Snapshot state = _redo.Pop();
        _store.Replace(state.Nodes, state.Connections);
    }

    private void ZoomIn_Click(object? sender, RoutedEventArgs e) => SetZoom(_zoom + 0.1);
    private void ZoomOut_Click(object? sender, RoutedEventArgs e) => SetZoom(_zoom - 0.1);
    private void Center_Click(object? sender, RoutedEventArgs e)
    {
        GraphScroll.Offset = new Vector(0, 0);
        SetZoom(1);
    }
    private void SetZoom(double value)
    {
        _zoom = Math.Clamp(value, 0.5, 1.8);
        UpdateZoom();
    }
    private void UpdateZoom()
    {
        GraphCanvas.RenderTransform = new ScaleTransform(_zoom, _zoom);
        GraphCanvas.RenderTransformOrigin = RelativePoint.TopLeft;
        ZoomText.Text = $"{_zoom:P0} · click output, then input · Ctrl+click selects several";
    }

    private void GraphCanvas_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            SetZoom(_zoom + Math.Sign(e.Delta.Y) * 0.1);
            e.Handled = true;
        }
    }

    private void GraphCanvas_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            Delete_Click(null, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Undo_Click(null, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Y && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Redo_Click(null, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void GraphCanvas_DragOver(object? sender, DragEventArgs e)
    {
#pragma warning disable CS0618
        e.DragEffects = e.Data.Contains(CatalogDragFormat)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
#pragma warning restore CS0618
        e.Handled = true;
    }

    private void GraphCanvas_Drop(object? sender, DragEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
#pragma warning disable CS0618
        string? catalogId = e.Data.Get(CatalogDragFormat) as string;
#pragma warning restore CS0618
        PriceActionCatalogEntry? entry = _catalog.FirstOrDefault(item => item.Id == catalogId);
        if (entry is null)
        {
            return;
        }
        try
        {
            PushUndo();
            PriceActionWorkspaceConfiguration added = _store.Add(
                entry,
                entry.Parameters.ToDictionary(item => item.Key, item => item.DefaultValue),
                entry.DefaultDisplay,
                name: entry.Name);
            Point position = e.GetPosition(GraphCanvas);
            _store.UpdateVisual(added.Id, added.Visual! with
            {
                X = Math.Max(0, position.X / _zoom - 100),
                Y = Math.Max(0, position.Y / _zoom - 30)
            });
            _selection.Clear();
            _selection.Add(added.Id);
            SelectedNodeChanged?.Invoke(added.Id);
            StatusChanged?.Invoke($"{entry.Name} added to the visual graph.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            StatusChanged?.Invoke(exception.Message);
        }
        e.Handled = true;
    }

    private PriceActionCatalogEntry Entry(PriceActionWorkspaceConfiguration configuration) =>
        _catalog.First(item => item.Id == configuration.CatalogId);

    private static bool IsCandle(PriceActionCatalogEntry entry) =>
        entry.Id.StartsWith("source.candle.", StringComparison.Ordinal);
    private static bool IsRectangle(PriceActionCatalogEntry entry) =>
        entry.Id.Contains("rectangle", StringComparison.Ordinal);
    private static bool IsLine(PriceActionCatalogEntry entry) =>
        entry.Id.Contains("segment", StringComparison.Ordinal) ||
        entry.DefaultDisplay.Kind is IndicatorDisplayKind.Line or IndicatorDisplayKind.HorizontalLine;

    private static string FriendlyNodeType(
        PriceActionWorkspaceConfiguration configuration,
        PriceActionCatalogEntry entry)
    {
        if (entry.Id == "source.candle.current")
        {
            return "Current candle · OHLC points";
        }
        if (entry.Id == "source.candle.select" &&
            configuration.Parameters.TryGetValue("barsAgo", out object? barsAgo))
        {
            return $"Candle -{barsAgo} · OHLC points";
        }
        return entry.Category;
    }

    private string? DescribeFormula(
        PriceActionWorkspaceConfiguration configuration,
        PriceActionCatalogEntry entry)
    {
        if (_store is null || entry.Id != "operator.comparison")
        {
            return null;
        }
        string ValueFor(string input)
        {
            PriceActionWorkspaceConnection? connection = _store.Connections.FirstOrDefault(item =>
                item.TargetConfigurationId == configuration.Id && item.TargetInputKey == input);
            if (connection is null)
            {
                return input == "left" ? "Value A" : "Value B";
            }
            PriceActionWorkspaceConfiguration source = _store.Items.First(item =>
                item.Id == connection.SourceConfigurationId);
            return $"{HumanPort(connection.SourceOutputKey)} of {source.Name}";
        }
        string operation = configuration.Parameters.TryGetValue("operation", out object? value)
            ? value?.ToString() switch
            {
                "GreaterThan" => ">",
                "GreaterOrEqual" => "≥",
                "LessThan" => "<",
                "LessOrEqual" => "≤",
                "Equal" => "=",
                "NotEqual" => "≠",
                "ApproximatelyEqual" => "≈",
                _ => "?"
            }
            : "?";
        return $"{ValueFor("left")} {operation} {ValueFor("right")}";
    }

    private static string HumanPort(string key) => key switch
    {
        "left" => "Value A",
        "right" => "Value B",
        "result" => "Result (true / false)",
        "condition" => "Draw if",
        "first" => "Start point",
        "second" => "Opposite point",
        CandleBuilderOutputKeys.Open => "Open",
        CandleBuilderOutputKeys.High => "High",
        CandleBuilderOutputKeys.Low => "Low",
        CandleBuilderOutputKeys.Close => "Close",
        CandleBuilderOutputKeys.Volume => "Volume",
        CandleBuilderOutputKeys.OpenPoint => "Open point",
        CandleBuilderOutputKeys.HighPoint => "High point",
        CandleBuilderOutputKeys.LowPoint => "Low point",
        CandleBuilderOutputKeys.ClosePoint => "Close point",
        "rectangle" => "Rectangle",
        "segment" => "Line",
        _ => key.Replace('_', ' ')
    };

    private static string ColorFor(IndicatorValueType type) =>
        PortColors.TryGetValue(type, out string? color) ? color : "#AAB5C4";

    private sealed record PortReference(
        Guid NodeId,
        string Key,
        IndicatorValueType Type,
        bool IsOutput);
    private sealed record Snapshot(
        IReadOnlyList<PriceActionWorkspaceConfiguration> Nodes,
        IReadOnlyList<PriceActionWorkspaceConnection> Connections);
}
