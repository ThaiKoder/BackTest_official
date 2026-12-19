using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Views;
using MarketData.Core.PriceAction;

namespace DatasetToolTest.BackTestApp.Views;

/// <summary>
/// Free construction in the Strategy Builder view (refonte §7–14, §32): free candle objects drawn on the scenario
/// chart, the generic selection (click, Ctrl, rectangle, groups), the contextual bar and its creation popups, with
/// presets published only on request and every change undoable.
/// </summary>
public sealed class StrategyFreeConstructionViewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "strategy-free-construction-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static T Find<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Click(Control root, string name)
    {
        var button = Find<Button>(root, name);
        Assert.True(button.IsEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Dispatcher.UIThread.RunJobs();
    }

    private (Window Window, StrategyBuilderView View) Open()
    {
        var view = new StrategyBuilderView(new StrategyDefinitionStore(_root), new PatternDefinitionStore(_root));
        var window = new Window { Content = view, Width = 1600, Height = 1000 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    /// <summary>A construction with <paramref name="count"/> free candle objects, returned in creation order.</summary>
    private static Guid[] Objects(StrategyBuilderView view, int count)
    {
        for (int i = 0; i < count; i++) view.AddFreeCandles();
        var objects = view.Current!.Space.ObjectList.ToArray();
        Assert.Equal(count, objects.Length);
        return objects;
    }

    private static StrategyScenarioPoint Point(StrategyBuilderView view, Guid drawnId, int barsAgo, string name) =>
        new(drawnId, barsAgo, view.Scenario!.Characteristics(drawnId, barsAgo).First(c => c.Names.Contains(name)).Annotation);

    [AvaloniaFact]
    public void LineTool_DragKeepsFirstPrice_AndEditingTheSelectedLinePreservesItsId()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.ResizeLocalPattern(id, 2);
            var before = view.Current;
            var chart = view.ScenarioChart;
            var tool = Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioLineButton");
            void Gesture(Control control, Point start, Point end)
            {
                var from = control.TranslatePoint(start, window)!.Value;
                var to = control.TranslatePoint(end, window)!.Value;
                window.MouseMove(from, RawInputModifiers.None);
                window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
            // The tool is in the panel of the « Objets graphiques » family, opened by its single toolbar button.
            var family = Find<Button>(view, "ToolGraphicsButton");
            var center = new Point(family.Bounds.Width / 2, family.Bounds.Height / 2);
            Gesture(family, center, center);
            Assert.True(view.GraphicToolFamily.Menu.IsOpen);
            var panel = TopLevel.GetTopLevel(tool)!;
            var onTool = tool.TranslatePoint(new Point(tool.Bounds.Width / 2, tool.Bounds.Height / 2), panel)!.Value;
            panel.MouseDown(onTool, MouseButton.Left, RawInputModifiers.None);
            panel.MouseUp(onTool, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(view.GraphicToolFamily.Menu.IsOpen);
            Assert.True(chart.DrawingLine);
            Assert.Equal(1, Find<ComboBox>(view, "RectangleList").SelectedIndex);
            Assert.False(Find<ComboBox>(view, "HeightModeBox").IsVisible);
            chart.FitAll();
            Gesture(chart, chart.CharacteristicPoint(id, 2, "Low"), chart.CharacteristicPoint(id, 1, "High"));
            Assert.Same(before, view.Current);
            var first = view.Scenario!.Step(id)!.Candle(2)!.Candle;
            Assert.True(chart.DraftShape!.IsLine);
            Assert.Equal(first.Low, chart.DraftShape.Top);
            Click(view, "ApplyRectangle");
            var line = Assert.Single(view.Scenario!.Objects);
            Assert.True(line.IsLine);
            Assert.Equal(first.Low, line.Top);
            var drawing = Assert.Single(view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id].Rectangles);
            Assert.Equal((-2, -1), (drawing.Left, drawing.Right));
            Assert.Equal(new RectangleLevel(first.Id, CandleCharacteristic.Low), drawing.Top);
            Assert.False(tool.IsChecked);
            Assert.Null(chart.DraftShape);

            Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioSelectButton").IsChecked = true;
            chart.FitAll();
            var at = chart.ComponentBounds().Single(c => c.Element.Kind == StrategyElementKind.Drawing).Bounds.Center;
            Gesture(chart, at, at);
            Assert.Equal(drawing.Id, Assert.Single(view.ConstructionSelection.Items).Id);
            tool.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            // The tool creates, even with the line selected; clicking the line configures it.
            Assert.Equal(1, Find<ComboBox>(view, "RectangleList").SelectedIndex);
            tool.IsChecked = false;
            Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioSelectButton").IsChecked = false;
            chart.FitAll();
            Dispatcher.UIThread.RunJobs();
            at = chart.ComponentBounds().Single(c => c.Element.Kind == StrategyElementKind.Drawing).Bounds.Center;
            Gesture(chart, at, at);
            Assert.Equal(2, Find<ComboBox>(view, "RectangleList").SelectedIndex);
            Assert.False(Find<ComboBox>(view, "RectangleList").IsVisible);
            Click(view, "PickLinePrice");
            chart.FitAll();
            var high = chart.CharacteristicPoint(id, 0, "High");
            Gesture(chart, high, high);
            Click(view, "ApplyRectangle");
            var edited = Assert.Single(view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id].Rectangles);
            Assert.Equal((drawing.Id, -2, -1), (edited.Id, edited.Left, edited.Right));
            Assert.Equal(new RectangleLevel(view.Scenario!.Step(id)!.Candle(0)!.Candle.Id, CandleCharacteristic.High), edited.Top);
            view.Undo();
            Assert.Equal(line, Assert.Single(view.Scenario!.Objects));
            view.Undo();
            Assert.Empty(view.Scenario!.Objects);
            view.Redo();
            Assert.Equal(line, Assert.Single(view.Scenario!.Objects));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LineTool_SingleCandle_SwitchesToolsAndSavesTheDynamicLevel()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            var chart = view.ScenarioChart;
            var line = Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioLineButton");
            var rectangle = Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioRectangleButton");
            rectangle.IsChecked = true;
            line.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.False(rectangle.IsChecked);
            Assert.True(line.IsChecked);
            chart.FitAll();
            var at = chart.TranslatePoint(chart.CharacteristicPoint(id, 0, "Low"), window)!.Value;
            window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Click(view, "ApplyRectangle");
            Click(view, "SaveStrategyButton");
            var saved = Assert.Single(new StrategyDefinitionStore(_root).Constructions().LoadAll());
            var pattern = saved.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id];
            var item = Assert.Single(pattern.Rectangles);
            Assert.True(item.Options.IsLine);
            Assert.Equal((0, 1), (item.Left, item.Right));
            Assert.Equal(new RectangleLevel(pattern.Sequence.Candles.Single().Id, CandleCharacteristic.Low), item.Top);
            line.IsChecked = true;
            rectangle.IsChecked = true;
            Assert.False(line.IsChecked);
            Assert.False(chart.DrawingLine);
            Assert.Null(chart.DraftShape);
            Assert.False(Find<Button>(view, "ApplyRectangle").IsEnabled);
            rectangle.IsChecked = false;
            Assert.Null(chart.DraftShape);
            Assert.Equal(item.Id, Assert.Single(view.Scenario!.Objects).DrawingId);
        }
        finally { window.Close(); }
    }

    private static void DragLevels(Window window, StrategyBuilderView view, Guid id, int start, string first, int end, string last)
    {
        var chart = view.ScenarioChart;
        chart.FitAll();
        Dispatcher.UIThread.RunJobs();
        var from = chart.TranslatePoint(chart.CharacteristicPoint(id, start, first), window)!.Value;
        var to = chart.TranslatePoint(chart.CharacteristicPoint(id, end, last), window)!.Value;
        window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(0, "Low", 2, "High", -2, 0, "TopLeftBottomRight")]
    [InlineData(2, "Low", 0, "High", -2, 0, "TopRightBottomLeft")]
    [InlineData(0, "High", 2, "Low", -2, 0, "TopRightBottomLeft")]
    [InlineData(0, "Low", 0, "High", -1, 0, "Right")]
    [InlineData(1, "Low", 1, "High", -1, 0, "Left")]
    public void RectangleTool_DetectsAnchorsAcrossThreeCandles(int start, string first, int end, string last,
        int left, int right, string mode)
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.ResizeLocalPattern(id, 2);
            Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioRectangleButton").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            DragLevels(window, view, id, start, first, end, last);
            Assert.NotNull(view.ScenarioChart.DraftShape);
            Click(view, "ApplyRectangle");
            var rect = Assert.Single(view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id].Rectangles);
            Assert.Equal(mode, rect.Anchors.ToString());
            Assert.Equal((left, right), (rect.Left, rect.Right));
            var step = view.Scenario!.Step(id)!;
            Assert.Equal(new RectangleLevel(step.Candle(first == "High" ? start : end)!.Candle.Id, CandleCharacteristic.High), rect.Top);
            Assert.Equal(new RectangleLevel(step.Candle(first == "Low" ? start : end)!.Candle.Id, CandleCharacteristic.Low), rect.Bottom);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(true, "Top")]
    [InlineData(false, "Bottom")]
    public void RectangleTool_EqualPricesDefineHorizontalEdge(bool high, string edge)
    {
        var sequence = CandleSequencePreview.Create(2);
        var pattern = PatternDocument.New([]) with { Name = "Test", Sequence = sequence };
        var editor = new PriceActionPatternBuilderCanvas();
        PatternRectangle? draft = null;
        editor.HostDrawingEditor(pattern, sequence, PatternDrawingKind.Rectangle, null,
            (item, _) => draft = item, (_, _) => null, () => { });
        var zone = high ? CandleInteractionZone.High : CandleInteractionZone.Low;
        foreach (var candle in new[] { sequence.Candles[2], sequence.Candles[0] })
        {
            var field = candle.Resolve(zone);
            editor.PickDrawingPoint(new(sequence.Id, candle.Id, candle.BarsAgo, candle.ReferenceLabel,
                zone, field, candle.Value(field), field.ToString(), [field]), false);
        }
        Assert.NotNull(draft);
        Assert.Equal(edge, draft.Anchors.ToString());
        Assert.Equal((-2, 0), (draft.Left, draft.Right));
        Assert.Equal(new RectangleLevel(sequence.Candles[2].Id, CandleCharacteristic.High), draft.Top);
        Assert.Equal(new RectangleLevel(sequence.Candles[2].Id, CandleCharacteristic.Low), draft.Bottom);
    }

    [AvaloniaFact]
    public void RectangleTool_LocalStepKeepsDynamicPositionReferenceAndRefusesDeletion()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.SelectElement(id, false);
            Assert.Empty(view.CreateStepFromSelection("Signal"));
            var step = Assert.Single(view.Current!.Steps);
            var tool = Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioRectangleButton");
            tool.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            DragLevels(window, view, step.Id, 0, "High", 0, "Low");
            Click(view, "ApplyRectangle");
            var zone = Assert.Single(view.Scenario!.Objects);
            Assert.Equal(step.Id, zone.StepId);
            view.AddCandleStep(); // Only a subsequent step can read the detected pattern's drawing.
            view.SelectElement(step.Id, false);
            var point = new StrategyScenarioPoint(step.Id, 0,
                new PatternAnnotation(PatternAnnotationKind.Level, 0, zone.Bottom!.Value, zone.Bottom.Value, "Bottom"), zone.DrawingId);
            Assert.Null(view.SetTradeLevel("SL", point, "Bottom"));
            Assert.True(view.ConfigureDrawing(step.Id, zone.DrawingId));
            Find<TextBox>(view, "RightBar").Text = "4";
            Dispatcher.UIThread.RunJobs();
            Click(view, "ApplyRectangle");
            Assert.Equal(zone.DrawingId, Assert.Single(view.Scenario!.Objects).DrawingId);
            Assert.Equal(zone.DrawingId, view.Current!.Position!.StopLoss.DrawingId);
            var before = view.Current;
            Assert.True(view.ConfigureDrawing(step.Id, zone.DrawingId));
            Dispatcher.UIThread.RunJobs();
            Click(view, "RemoveRectangle");
            Assert.Contains("Suppression impossible", Find<TextBlock>(view, "RectangleHint").Text);
            Assert.Same(before, view.Current);
            Assert.True(Find<DockPanel>(view, "ScenarioDrawingPanel").IsVisible);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(tool.IsChecked);
            Assert.Null(view.ScenarioChart.DraftShape);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void RectangleTool_DragOnOneCandle_UsesStudioOptions_AndPersistsOnlyInConstruction()
    {
        var (window, view) = Open();
        try
        {
            var ids = Objects(view, 2);
            var chart = view.ScenarioChart;
            var tool = Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioRectangleButton");
            tool.IsChecked = true;
            var picker = Find<ComboBox>(view, "DrawingOwnerInput");
            Assert.Equal(-1, picker.SelectedIndex);
            picker.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            chart.FitAll();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ids[1], chart.DrawingOwner);
            var from = chart.TranslatePoint(chart.CharacteristicPoint(ids[1], 0, "High"), window)!.Value;
            var to = chart.TranslatePoint(chart.CharacteristicPoint(ids[1], 0, "Low"), window)!.Value;
            window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(chart.DraftShape);
            Find<ComboBox>(view, "WidthModeBox").SelectedIndex = (int)WidthMode.BarsRight;
            Find<TextBox>(view, "WidthValue").Text = "3";
            Find<ComboBox>(view, "HeightModeBox").SelectedIndex = (int)HeightMode.TicksDown;
            Find<TextBox>(view, "HeightValue").Text = "8";
            Dispatcher.UIThread.RunJobs();
            Click(view, "ApplyRectangle");
            var drawn = Assert.Single(view.Scenario!.Objects);
            Assert.Equal(ids[1], drawn.StepId);
            Assert.Equal(2m, drawn.Top - drawn.Bottom);
            Click(view, "SaveStrategyButton");
            var store = new StrategyDefinitionStore(_root);
            Assert.Empty(store.LoadAll());
            var saved = Assert.Single(store.Constructions().LoadAll()).WithLocalPatterns(new Dictionary<Guid, PatternDocument>());
            Assert.Empty(saved[ids[0]].Rectangles);
            var rect = Assert.Single(saved[ids[1]].Rectangles);
            Assert.Equal((WidthMode.BarsRight, 3, HeightMode.TicksDown, 8m),
                (rect.Options.Width, rect.Options.Span, rect.Options.Height, rect.Options.Distance));
            Assert.True(view.ConfigureDrawing(ids[1], drawn.DrawingId));
            Click(view, "RemoveRectangle");
            Assert.Empty(view.Scenario!.Objects);
            view.Undo();
            Assert.Equal(drawn.DrawingId, Assert.Single(view.Scenario!.Objects).DrawingId);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void RectangleTool_PicksTwoLevelsOnFreeCandles_PreviewsAndCommitsOnlyOnApply()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.ResizeLocalPattern(id, 2);
            var chart = view.ScenarioChart;
            var original = view.Current;
            var tool = Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioRectangleButton");
            void Tap(Control target, Point position)
            {
                var root = TopLevel.GetTopLevel(target)!;                    // The window, or the popup of the tool family.
                var at = target.TranslatePoint(position, root)!.Value;
                root.MouseMove(at, RawInputModifiers.None);
                root.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
                root.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
            Click(view, "ToolGraphicsButton");
            Tap(tool, new Point(tool.Bounds.Width / 2, tool.Bounds.Height / 2));
            Assert.True(Find<DockPanel>(view, "ScenarioDrawingPanel").IsVisible);
            Assert.False(Find<ComboBox>(view, "AnchorMode").IsVisible);
            Assert.False(Find<Button>(view, "ApplyRectangle").IsEnabled);
            chart.FitAll();
            Dispatcher.UIThread.RunJobs();
            Tap(chart, chart.CharacteristicPoint(id, 1, "High"));
            Tap(chart, chart.CharacteristicPoint(id, 1, "High"));
            Assert.False(Find<Button>(view, "ApplyRectangle").IsEnabled);
            Tap(chart, chart.CharacteristicPoint(id, 0, "Low"));
            Assert.NotNull(chart.DraftShape);
            Assert.Same(original, view.Current);
            Assert.Empty(view.Scenario!.Objects);
            Click(view, "ApplyRectangle");
            Assert.False(tool.IsChecked);
            Assert.Null(chart.DraftShape);
            var shape = Assert.Single(view.Scenario!.Objects);
            var pattern = view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id];
            var rect = Assert.Single(pattern.Rectangles);
            Assert.Equal((-1, 0), (rect.Left, rect.Right));
            Assert.Equal(new RectangleLevel(view.Scenario.Step(id)!.Candle(1)!.Candle.Id, CandleCharacteristic.High), rect.Top);
            Assert.Equal(new RectangleLevel(view.Scenario.Step(id)!.Candle(0)!.Candle.Id, CandleCharacteristic.Low), rect.Bottom);
            Assert.Equal(rect.Id, shape.DrawingId);
            view.Undo();
            Assert.Same(original, view.Current);
            view.Redo();
            Assert.Equal(rect.Id, Assert.Single(view.Scenario!.Objects).DrawingId);
            Assert.True(view.ConfigureDrawing(id, rect.Id));
            Find<TextBox>(view, "RightBar").Text = "-2";
            Dispatcher.UIThread.RunJobs();
            Assert.False(Find<Button>(view, "ApplyRectangle").IsEnabled);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.Equal(shape, Assert.Single(view.Scenario!.Objects));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Drawing_ClickOpensItsPanel_AndSettingsPopupHoldsAppearanceExtensionsAndInvalidation()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.ResizeLocalPattern(id, 2);
            var chart = view.ScenarioChart;
            Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioRectangleButton").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            DragLevels(window, view, id, 2, "High", 0, "Low");
            Click(view, "ApplyRectangle");
            var shape = Assert.Single(view.Scenario!.Objects);
            var panel = Find<DockPanel>(view, "ScenarioDrawingPanel");
            Point Inside()
            {
                chart.FitAll();
                Dispatcher.UIThread.RunJobs();
                var bounds = chart.ComponentBounds().Single(c => c.Element.Kind == StrategyElementKind.Drawing).Bounds;
                // Between two candles: a candle keeps its own click and menu.
                var x = (chart.CharacteristicPoint(id, 2, "High").X + chart.CharacteristicPoint(id, 1, "High").X) / 2;
                return chart.TranslatePoint(new Point(x, bounds.Center.Y), window)!.Value;
            }
            void Press(MouseButton button)
            {
                var at = Inside();
                window.MouseDown(at, button, RawInputModifiers.None);
                window.MouseUp(at, button, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }

            Press(MouseButton.Left);
            Assert.True(panel.IsVisible);
            Assert.False(Find<ComboBox>(view, "RectangleList").IsVisible);
            // Appearance, extensions and invalidations are no longer duplicated in the panel.
            Assert.DoesNotContain(panel.GetLogicalDescendants().OfType<StackPanel>(), p => p.Name == "DrawingSettings");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(panel.IsVisible);

            Press(MouseButton.Right);
            MenuItem Settings() => chart.ContextMenu!.Items.OfType<MenuItem>().Single(i => i.Header as string == "Paramètres…");
            Window OpenSettings()
            {
                Settings().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                chart.ContextMenu!.Close();
                Dispatcher.UIThread.RunJobs();
                return Assert.Single(window.OwnedWindows);
            }
            var popup = OpenSettings();
            Assert.Equal(["Apparence", "Prolongements", "Invalidation"],
                popup.GetLogicalDescendants().OfType<Expander>().Select(e => (string)e.Header!));
            CheckBox Fill() => popup.GetLogicalDescendants().OfType<CheckBox>().Single(c => c.Content as string == "Remplissage");
            void Uncheck()
            {
                var box = Fill();
                box.IsChecked = false;
                box.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, box));
                Dispatcher.UIThread.RunJobs();
            }

            Uncheck();
            Assert.False(chart.DraftShape!.Style.ShowFill);
            Click(popup, "CancelDrawingSettings");
            Assert.Empty(window.OwnedWindows);
            Assert.True(chart.DraftShape!.Style.ShowFill);

            popup = OpenSettings();
            Assert.True(Fill().IsChecked);
            Uncheck();
            Click(popup, "ApplyDrawingSettings");
            Assert.Empty(window.OwnedWindows);
            Assert.False(panel.IsVisible);
            var saved = Assert.Single(view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id].Rectangles);
            Assert.Equal((shape.DrawingId, false), (saved.Id, saved.Options.Style.ShowFill));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void GreenAndRedCandles_HaveTheWickAndBodyProportionsOfTheMathematicalPresets()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            CandlePreviewConfiguration Drawn() => view.Scenario!.Step(id)!.Candles.Single().Candle;

            view.SetCandleDirection(id, 0, CandleDirectionConstraint.Bullish);
            var up = Drawn();
            Assert.Equal(0.24m, (up.Close - up.Open) / (up.High - up.Low));
            Assert.Equal(0.64m, (up.High - up.Close) / (up.High - up.Low)); // Long upper wick.

            view.SetCandleDirection(id, 0, CandleDirectionConstraint.Bearish);
            var down = Drawn();
            Assert.Equal(0.25m, (down.Open - down.Close) / (down.High - down.Low));
            Assert.Equal(2m / 3, (down.Close - down.Low) / (down.High - down.Low), 10); // Long lower wick.

            // A drawing matter only: the saved pattern keeps its own prices.
            var saved = view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id].Sequence.Candles.Single();
            Assert.NotEqual(saved.Open, down.Open);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void FreeCandles_AreDrawnOnTheChart_AndEditedLikeAPattern_WithoutAnyStep()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            Assert.Equal(StrategyConstructionKind.Draft, view.Current!.Kind);
            Assert.Empty(view.Current.Steps);
            var drawn = view.Scenario!.Step(id)!;
            Assert.True(drawn.Free);
            Assert.Single(drawn.Candles);
            // An incomplete construction is kept as is: it only cannot run yet.
            Assert.Equal(["Ajoutez au moins une étape."], view.Diagnostics.Select(d => d.Message));

            // The Pattern Builder's candle commands act on the free object's own local pattern.
            view.ResizeLocalPattern(id, 1);
            view.SetCandleDirection(id, 0, CandleDirectionConstraint.Bullish);
            var pattern = view.Current.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id];
            Assert.Equal(1, pattern.Sequence.PreviousCandleCount);
            Assert.Equal(CandleDirectionConstraint.Bullish, pattern.Sequence.Candles.Single(c => c.BarsAgo == 0).Direction);
            Assert.Equal(2, view.Scenario!.Step(id)!.Candles.Length);

            // A comparison between two of its characteristics joins its pattern conditions (no step needed).
            Assert.Null(view.AddComparison((Point(view, id, 0, "Low"), "Low"), ">", (Point(view, id, 1, "High"), "High"), false));
            pattern = view.Current.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id];
            Assert.Single(pattern.Conditions.Comparisons());
            Assert.Empty(view.Current.Steps);

            view.Undo();
            pattern = view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id];
            Assert.Empty(pattern.Conditions.Comparisons());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Selection_ByClickCtrlAndRectangle_ShowsTheContextualBar_WithTheAllowedCommandsOnly()
    {
        var (window, view) = Open();
        try
        {
            var objects = Objects(view, 2);
            var chart = view.ScenarioChart;
            Assert.True(view.ConstructionSelection.IsEmpty);
            Assert.False(view.SelectionBar.IsVisible);
            view.SelectElement(objects[1], false);
            Assert.Equal([StrategyElementRef.Candles(objects[1])], view.ConstructionSelection.Items);
            view.SelectElement(Guid.Empty, false);
            Assert.False(view.SelectionBar.IsVisible);

            view.SelectElement(objects[0], false);
            Assert.Equal([StrategyElementRef.Candles(objects[0])], view.ConstructionSelection.Items);
            Assert.True(view.SelectionBar.IsVisible);
            Assert.Contains(objects[0], chart.SelectedElements);
            Assert.True(Find<Button>(view, "CreatePatternButton").IsEnabled);
            Assert.True(Find<Button>(view, "CreateStepButton").IsEnabled);
            // Free candles are not steps: a strategy is offered only with the explicit « une étape par objet ».
            Click(view, "CreateStrategyButton");
            Assert.True(Find<CheckBox>(view, "CreationStructureInput").IsVisible);
            Assert.NotEmpty(view.CreateStrategyFromSelection(new("Libre", Regroup: true, SaveAsPreset: false)));
            Assert.Empty(view.Current!.Steps);

            view.SelectElement(objects[1], true);
            Assert.Equal(2, view.ConstructionSelection.Items.Length);
            view.SelectElement(objects[0], true);                                 // Ctrl+click again removes it.
            Assert.Equal([StrategyElementRef.Candles(objects[1])], view.ConstructionSelection.Items);

            view.SelectElement(Guid.Empty, false);                                // Background: cleared.
            Assert.True(view.ConstructionSelection.IsEmpty);
            Assert.False(view.SelectionBar.IsVisible);
            Assert.Empty(chart.SelectedElements);

            view.SelectInside(objects, false);
            Assert.Equal(2, view.ConstructionSelection.Items.Length);
            Assert.False(Find<Button>(view, "DuplicateSelectionButton").IsEnabled); // One element at a time.

            // Project charter: the bar and the popup use the Strategy Builder's shared styles, never local colours.
            Assert.Contains("menu-surface", view.SelectionBar.Classes);
            Assert.Contains("menu-surface", view.CreationPanel.Classes);
            Assert.True(view.TryFindResource("Color.Surface.Elevated", out var surface));
            Assert.Same(surface, view.SelectionBar.Background);
            Assert.Contains("menu-item", Find<Button>(view, "CreatePatternButton").Classes);
            Assert.Contains("danger", Find<Button>(view, "DeleteSelectionButton").Classes);
            Assert.Contains("popup-error", Find<TextBlock>(view, "CreationProblems").Classes);

            // Explicitly chosen, each free object becomes one step of the new strategy group.
            Assert.Empty(view.CreateStrategyFromSelection(new("Libre", Regroup: true, SaveAsPreset: false), structureObjects: true));
            Assert.Equal(2, view.Current!.Steps.Length);
            Assert.Empty(view.Current.Space.ObjectList);
            Assert.Equal(StrategyGroupKind.Strategy, Assert.Single(view.Current.Space.GroupList).Kind);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void SelectionTool_SelectsOnlyTheTarget_AndOffersCreationFromTheChart()
    {
        var (window, view) = Open();
        try
        {
            var ids = Objects(view, 2);
            var chart = view.ScenarioChart;
            chart.FitAll();
            Dispatcher.UIThread.RunJobs();
            var tool = Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioSelectButton");
            var compare = Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioCompareButton");
            void Press(Control control, Point point, RawInputModifiers keys = RawInputModifiers.None)
            {
                var at = control.TranslatePoint(point, window)!.Value;
                window.MouseMove(at, keys);
                window.MouseDown(at, MouseButton.Left, keys);
                window.MouseUp(at, MouseButton.Left, keys);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.False(chart.RectangleSelection);
            Press(tool, new Point(tool.Bounds.Width / 2, tool.Bounds.Height / 2));
            Assert.True(chart.RectangleSelection);
            Assert.False(view.SelectionBar.IsVisible);
            var first = chart.CandleCenter(ids[0], 0);
            var second = chart.CandleCenter(ids[1], 0);
            Press(chart, first);
            Assert.Equal([ids[0]], chart.SelectedElements);
            Assert.True(view.SelectionBar.IsVisible);
            foreach (string name in new[] { "CreatePatternButton", "CreateStepButton", "CreateStrategyButton" })
            {
                var button = Find<Button>(view, name);
                Assert.True(button.IsEnabled);
                Press(button, new Point(button.Bounds.Width / 2, button.Bounds.Height / 2));
                Assert.True(view.CreationPanel.IsVisible, name);
                Click(view, "CreationCancelButton");
            }
            Press(chart, second, RawInputModifiers.Control);
            Assert.Equal(2, chart.SelectedElements.Count);
            var from = chart.TranslatePoint(new Point((first.X + second.X) / 2, chart.Plot.Top + 8), window)!.Value;
            var to = chart.TranslatePoint(first, window)!.Value;
            window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([ids[0]], chart.SelectedElements);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(chart.RectangleSelection);
            Assert.Empty(chart.SelectedElements);
            Assert.Null(chart.SelectedStep);
            Assert.False(view.SelectionBar.IsVisible);
            tool.IsChecked = true;
            compare.IsChecked = true;
            Assert.False(chart.RectangleSelection);
            tool.IsChecked = true;
            Assert.False(compare.IsChecked);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CtrlClick_TogglesIndividualCandles_AndAConditionCannotBeSplit()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.ResizeLocalPattern(id, 2);
            Assert.Null(view.AddComparison((Point(view, id, 0, "Low"), "Low"), ">", (Point(view, id, 1, "High"), "High"), false));
            var source = view.Current;
            var chart = view.ScenarioChart;
            chart.FitAll();
            Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioSelectButton").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            void Pick(int bar, RawInputModifiers keys)
            {
                var at = chart.TranslatePoint(chart.CandleCenter(id, bar), window)!.Value;
                window.MouseDown(at, MouseButton.Left, keys);
                window.MouseUp(at, MouseButton.Left, keys);
                Dispatcher.UIThread.RunJobs();
            }
            Pick(0, RawInputModifiers.None);
            var current = Assert.Single(view.ConstructionSelection.Items);
            Assert.Equal(StrategyElementKind.Candle, current.Kind);
            Pick(2, RawInputModifiers.Control);
            Assert.Equal(2, view.ConstructionSelection.Items.Length);
            Pick(2, RawInputModifiers.Control);
            Assert.Equal(current, Assert.Single(view.ConstructionSelection.Items));
            Assert.NotEmpty(view.CreatePatternFromSelection(new("Partiel", true, false)));
            Assert.Same(source, view.Current);
            Pick(1, RawInputModifiers.Control);
            Assert.Empty(view.CreatePatternFromSelection(new("Liées", true, false)));
            var group = Assert.Single(view.Current!.Space.GroupList);
            var pattern = view.Current.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[group.Members[0].Id];
            Assert.Equal(2, pattern.Sequence.Candles.Count);
            Assert.Single(pattern.Conditions.Comparisons());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CandleSelection_UsesOnlyTheChosenBars_AndKeepsTheRestOnUndo()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.ResizeLocalPattern(id, 3);
            var source = view.Current!;
            var chart = view.ScenarioChart;
            chart.FitAll();
            Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioSelectButton").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            var step = view.Scenario!.Step(id)!;
            var expected = new[] { step.Candle(2)!.Candle.Id, step.Candle(1)!.Candle.Id };
            Point At(int bar) => chart.TranslatePoint(chart.CandleCenter(id, bar), window)!.Value;
            var from = At(2);
            var to = At(1);
            window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(to + new Vector(0, 3), RawInputModifiers.LeftMouseButton);
            window.MouseUp(to + new Vector(0, 3), MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(expected, view.ConstructionSelection.Items.Select(e => e.Id));
            Assert.Empty(chart.SelectedElements);
            Assert.Equal(2, chart.SelectedComponents.Count);
            Assert.Empty(view.CreateStrategyFromSelection(new("Copie", false, true), structureObjects: true));
            Assert.Same(source, view.Current);
            var copy = Assert.Single(new StrategyDefinitionStore(_root).LoadAll());
            Assert.Equal(2, Assert.Single(copy.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())).Value.Sequence.Candles.Count);
            Assert.Empty(view.CreateStepFromSelection("Milieu"));
            var created = Assert.Single(view.Current!.Steps);
            Assert.Equal(expected, view.Scenario!.Step(created.Id)!.Candles.Select(c => c.Candle.Id));
            Assert.Equal(2, view.Current.Space.ObjectList.Length);
            Assert.Equal(2, view.Scenario.Free.Sum(s => s.Candles.Length));
            view.Undo();
            Assert.Equal(source, view.Current);
            Assert.Equal(4, Assert.Single(view.Scenario!.Free).Candles.Length);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CreatePatternPopup_NeedsAtLeastOneChoice_ThenGroupsTheObjects_WithAnOutline_AndUndo()
    {
        var (window, view) = Open();
        try
        {
            var objects = Objects(view, 2);
            view.SelectInside(objects, false);
            Click(view, "CreatePatternButton");
            Assert.True(view.CreationPanel.IsVisible);
            Find<CheckBox>(view, "CreationRegroupInput").IsChecked = false;
            Find<CheckBox>(view, "CreationPresetInput").IsChecked = false;
            Assert.False(Find<Button>(view, "CreationConfirmButton").IsEnabled);   // Neither choice: no validation.
            Assert.Contains("regrouper", Find<TextBlock>(view, "CreationProblems").Text);

            Find<CheckBox>(view, "CreationRegroupInput").IsChecked = true;
            Find<TextBox>(view, "CreationNameInput").Text = "Double";
            Click(view, "CreationConfirmButton");
            Assert.False(view.CreationPanel.IsVisible);

            var group = Assert.Single(view.Current!.Space.GroupList);
            Assert.Equal(StrategyGroupKind.Pattern, group.Kind);
            Assert.Equal("Double", group.Name);
            Assert.Equal([StrategyElementRef.Group(group.Id)], view.ConstructionSelection.Items);
            var outline = Assert.Single(view.ScenarioChart.Groups);
            Assert.True(outline.Selected);
            Assert.NotEmpty(outline.Members);
            Assert.Empty(new PatternDefinitionStore(_root).LoadAll());           // Nothing published without asking.

            view.Undo();
            Assert.Empty(view.Current!.Space.GroupList);
            Assert.Equal(2, view.Current.Space.ObjectList.Length);
            Assert.Empty(view.ScenarioChart.Groups);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PresetOnly_PublishesThePattern_AndLeavesTheConstructionUnchanged()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            var before = view.Current!;
            view.SelectElement(id, false);
            Assert.Empty(view.CreatePatternFromSelection(new("Marteau", Regroup: false, SaveAsPreset: true)));
            var saved = Assert.Single(new PatternDefinitionStore(_root).LoadAll());
            Assert.Equal("Marteau", saved.Name);
            Assert.NotEqual(id, saved.Id);                               // The preset is independent.
            Assert.Same(before, view.Current);
        }
        finally { window.Close(); }
    }

    private static CandleDirectionConstraint SavedDirection(PatternDefinitionStore store, string name) =>
        PatternDocument.Load(store.LoadAll().Single(e => e.Name == name)).Sequence.Candles.Single().Direction;

    /// <summary>A free object holding the library pattern « Marteau » (Both), opened from the library.</summary>
    private Guid OpenMarteau(StrategyBuilderView view, out PatternDefinitionStore store)
    {
        store = new PatternDefinitionStore(_root);
        (PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = "Marteau" }).Save(store);
        var id = Objects(view, 1)[0];
        view.SelectElement(id, false);
        view.OpenPatternInConstruction(PatternDocument.Load(Assert.Single(store.LoadAll())));
        return id;
    }

    [AvaloniaFact]
    public void ALoadedPattern_ChangedThenSaved_UpdatesTheLibrary_AgainAfterAnotherChange_AReopeningAndFromAStep()
    {
        var (window, view) = Open();
        try
        {
            var id = OpenMarteau(view, out var store);
            var entry = Assert.Single(store.LoadAll());
            Click(view, "SaveStrategyButton");
            Assert.Equal(entry, Assert.Single(store.LoadAll()));                 // Nothing changed: not rewritten.

            view.SetCandleDirection(id, 0, CandleDirectionConstraint.Bullish);
            Click(view, "SaveStrategyButton");
            Assert.Equal((entry.Id, "Marteau"), (Assert.Single(store.LoadAll()).Id, store.LoadAll()[0].Name));
            Assert.Equal(CandleDirectionConstraint.Bullish, SavedDirection(store, "Marteau"));

            view.SetCandleDirection(id, 0, CandleDirectionConstraint.Both);
            Click(view, "SaveStrategyButton");
            Assert.Equal(CandleDirectionConstraint.Both, SavedDirection(store, "Marteau"));
            Assert.False(Find<Border>(view, "ReplacePanel").IsVisible);
        }
        finally { window.Close(); }

        (window, view) = Open();                                                 // The link is saved with the construction.
        try
        {
            var store = new PatternDefinitionStore(_root);
            view.SelectElement(Assert.Single(view.Current!.Space.ObjectList), false);
            Assert.Empty(view.CreateStepFromSelection("Étape A"));
            view.SetCandleDirection(Assert.Single(view.Current!.Steps).Id, 0, CandleDirectionConstraint.Bearish);
            Click(view, "SaveStrategyButton");
            Assert.Equal(CandleDirectionConstraint.Bearish, SavedDirection(store, "Marteau"));
            Assert.Single(store.LoadAll());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ALoadedPattern_ChangedElsewhereMeanwhile_IsReplacedOnlyAfterConfirmation()
    {
        var (window, view) = Open();
        try
        {
            var id = OpenMarteau(view, out var store);
            var other = PatternDocument.Load(Assert.Single(store.LoadAll()));
            (other with { Sequence = other.Sequence with { Candles = [other.Sequence.Candles[0] with { Direction = CandleDirectionConstraint.Bearish }] } }).Save(store);

            view.SetCandleDirection(id, 0, CandleDirectionConstraint.Bullish);
            Click(view, "SaveStrategyButton");
            Assert.False(view.IsDirty);                                          // The construction itself is saved.
            Assert.Equal(CandleDirectionConstraint.Bearish, SavedDirection(store, "Marteau"));
            Assert.True(Find<Border>(view, "ReplacePanel").IsVisible);
            Click(view, "ReplaceConfirmButton");
            Assert.Equal(CandleDirectionConstraint.Bullish, SavedDirection(store, "Marteau"));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void AnotherPatternOrStrategyOfTheSameName_IsReplacedOnlyAfterConfirmation()
    {
        var (window, view) = Open();
        try
        {
            OpenMarteau(view, out var store);
            var entry = Assert.Single(store.LoadAll());
            view.AddFreeCandles();
            var other = view.Current!.Space.ObjectList[^1];
            view.SetCandleDirection(other, 0, CandleDirectionConstraint.Bullish);
            view.SelectElement(other, false);
            Click(view, "CreatePatternButton");
            Find<TextBox>(view, "CreationNameInput").Text = "marteau";
            Find<CheckBox>(view, "CreationRegroupInput").IsChecked = false;
            Find<CheckBox>(view, "CreationPresetInput").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Click(view, "CreationConfirmButton");
            Assert.Contains("remplacer", Find<TextBlock>(view, "ReplaceQuestion").Text);
            Click(view, "ReplaceCancelButton");
            Assert.Equal(entry, Assert.Single(store.LoadAll()));
            Click(view, "CreationConfirmButton");
            Click(view, "ReplaceConfirmButton");
            Assert.Equal(entry.Id, Assert.Single(store.LoadAll()).Id);
            Assert.Equal(CandleDirectionConstraint.Bullish, SavedDirection(store, "Marteau"));
            Assert.False(view.CreationPanel.IsVisible);

            Assert.Empty(view.CreateStepFromSelection("Étape A"));
            var step = Assert.Single(view.Current!.Steps);
            view.SelectElement(step.Id, false);
            Assert.Empty(view.CreateStrategyFromSelection(new("Rupture", Regroup: false, SaveAsPreset: true)));
            var presets = new StrategyDefinitionStore(_root);
            var preset = Assert.Single(presets.LoadAll());
            Assert.NotEmpty(view.CreateStrategyFromSelection(new("Rupture", Regroup: false, SaveAsPreset: true)));
            Assert.Equal(preset.Steps[0].Id, Assert.Single(presets.LoadAll()).Steps[0].Id);
            Click(view, "ReplaceConfirmButton");
            var replaced = Assert.Single(presets.LoadAll());
            Assert.Equal(preset.Id, replaced.Id);
            Assert.NotEqual(preset.Steps[0].Id, replaced.Steps[0].Id);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Save_AppliesTheStepStillBeingEdited_AndNeverDropsANewDrawing()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.SelectElement(id, false);
            Assert.Empty(view.CreateStepFromSelection("Étape A"));
            Click(view, "SaveStrategyButton");
            view.SetMode(false);
            Dispatcher.UIThread.RunJobs();
            Click(view, "EditStep1");
            Dispatcher.UIThread.RunJobs();
            Find<TextBox>(view, "StepNameInput").Text = "Étape B";
            Dispatcher.UIThread.RunJobs();
            Click(view, "SaveStrategyButton");
            Assert.Equal("Étape B", Assert.Single(new StrategyDefinitionStore(_root).Constructions().LoadAll()).Steps[0].Name);

            view.SetMode(true);
            Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioRectangleButton").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            var chart = view.ScenarioChart;
            chart.FitAll();
            DragLevels(window, view, view.Current!.Steps[0].Id, 0, "High", 0, "Low");
            Assert.NotNull(chart.DraftShape);
            Click(view, "SaveStrategyButton");
            Assert.True(Find<DockPanel>(view, "ScenarioDrawingPanel").IsVisible);
            Assert.NotNull(chart.DraftShape);
            Click(view, "ApplyRectangle");
            var drawing = Assert.Single(view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id].Rectangles);
            Click(view, "SaveStrategyButton");

            // A changed drawing is applied by saving.
            Assert.True(view.ConfigureDrawing(view.Current!.Steps[0].Id, drawing.Id));
            Find<ComboBox>(view, "WidthModeBox").SelectedIndex = (int)WidthMode.OpenRight;
            Dispatcher.UIThread.RunJobs();
            Click(view, "SaveStrategyButton");
            Assert.Equal(WidthMode.OpenRight, Assert.Single(view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id].Rectangles).Options.Width);
            Assert.False(view.IsDirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CreateStep_FromAFreeObject_ThenAStrategyPreset_AndRefusedComparisonsBetweenObjectAndStep()
    {
        var (window, view) = Open();
        try
        {
            var objects = Objects(view, 2);
            view.SelectElement(objects[0], false);
            Assert.Empty(view.CreateStepFromSelection("Impulsion"));
            var step = Assert.Single(view.Current!.Steps);
            Assert.Equal(objects[0], step.PatternId);
            Assert.DoesNotContain(objects[0], view.Current.Space.ObjectList);
            Assert.Equal([StrategyElementRef.Step(step.Id)], view.ConstructionSelection.Items);
            Assert.False(view.Scenario!.Step(step.Id)!.Free);

            // A free object is not a step: a comparison with a step's candles is refused, nothing is invented.
            var refusal = view.AddComparison((Point(view, step.Id, 0, "High"), "High"), "<", (Point(view, objects[1], 0, "Low"), "Low"), false);
            Assert.Contains("n'est pas une étape", refusal);

            Assert.True(Find<Button>(view, "CreateStrategyButton").IsEnabled);
            var problems = view.CreateStrategyFromSelection(new("Rupture", Regroup: false, SaveAsPreset: true));
            Assert.Empty(problems);
            var preset = Assert.Single(new StrategyDefinitionStore(_root).LoadAll());
            Assert.Equal("Rupture", preset.Name);
            Assert.NotEqual(view.Current!.Id, preset.Id);
            Assert.Empty(view.Current.Space.GroupList);                         // Only the preset was asked for.
            // The selector manages constructions only (refonte §15): the preset is not listed there.
            Assert.DoesNotContain(Find<ListBox>(view, "StrategyList").Items.Cast<object>(), e => e.ToString()!.Contains("Rupture"));
            Assert.Empty(new StrategyDefinitionStore(_root).Constructions().LoadAll());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DuplicateDissociateAndDelete_FromTheContextualBar()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.SelectElement(id, false);
            Click(view, "DuplicateSelectionButton");
            Assert.Equal(2, view.Current!.Space.ObjectList.Length);
            var copy = view.Current.Space.ObjectList.Single(o => o != id);
            Assert.Equal([StrategyElementRef.Candles(copy)], view.ConstructionSelection.Items);

            view.SelectElement(id, false);
            Assert.Empty(view.CreateStepFromSelection("Étape 1"));
            Assert.True(Find<Button>(view, "DissociateSelectionButton").IsEnabled);
            Click(view, "DissociateSelectionButton");
            Assert.Empty(view.Current!.Steps);
            Assert.Contains(id, view.Current.Space.ObjectList);                // Its candles are kept as a free object.

            view.SelectInside([id, copy], false);
            Click(view, "DeleteSelectionButton");
            Assert.Empty(view.Current!.Space.ObjectList);
            Assert.True(view.ConstructionSelection.IsEmpty);
            Assert.Empty(view.Scenario!.Free);

            view.Undo();
            Assert.Equal(2, view.Current!.Space.ObjectList.Length);
        }
        finally { window.Close(); }
    }

    private static MenuItem[] RightClick(Window window, StrategyBuilderView view, Point chartPoint)
    {
        view.ScenarioChart.ContextMenu?.Close();
        var at = view.ScenarioChart.TranslatePoint(chartPoint, window)!.Value;
        window.MouseMove(at, RawInputModifiers.None);
        window.MouseDown(at, MouseButton.Right, RawInputModifiers.None);
        window.MouseUp(at, MouseButton.Right, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        return (view.ScenarioChart.ContextMenu?.ItemsSource as IEnumerable<object>)?.OfType<MenuItem>().ToArray() ?? [];
    }

    private static void Choose(StrategyBuilderView view, MenuItem[] items, string header)
    {
        var item = items.Single(i => Equals(i.Header, header));
        Assert.True(item.IsEnabled, header);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        view.ScenarioChart.ContextMenu?.Close();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void ASelectedGroup_HasItsOwnMenu_IsEnteredByDoubleClick_AndIsSavedInThePresetsOnRequest()
    {
        var (window, view) = Open();
        try
        {
            var objects = Objects(view, 2);
            view.SelectElement(objects[0], false);
            view.SelectElement(objects[1], true);
            Assert.Empty(view.CreatePatternFromSelection(new("Double", Regroup: true, SaveAsPreset: false)));
            var group = Assert.Single(view.ConstructionSelection.Items);
            Assert.Equal(StrategyElementKind.Group, group.Kind);
            Click(view, "CreateStrategyButton");
            Assert.True(Find<CheckBox>(view, "CreationStructureInput").IsVisible);
            Click(view, "CreationCancelButton");
            var joined = Assert.Single(view.Current!.Space.ObjectList);
            view.ScenarioChart.FitAll();
            Dispatcher.UIThread.RunJobs();

            // Refonte §16: modify, duplicate, dissociate, save in the presets, delete — nothing else.
            var items = RightClick(window, view, view.ScenarioChart.HeaderPoint(joined));
            Assert.Equal(["Modifier (entrer dans le groupe)", "Dupliquer", "Dissocier", "Enregistrer dans les presets", "Supprimer"],
                items.Skip(1).Select(i => i.Header?.ToString()));
            var before = view.Current;
            Choose(view, items, "Enregistrer dans les presets");
            var preset = Assert.Single(new PatternDefinitionStore(_root).LoadAll());
            Assert.Equal("Double", preset.Name);
            Assert.NotEqual(joined, preset.Id);                          // An independent copy…
            Assert.Same(before, view.Current);                            // …and the construction is unchanged.

            // A double click on the group enters it; its components are then selected one by one.
            Assert.True(view.EnterGroupAt(joined));
            Assert.Equal(group, view.ConstructionSelection.Focus);
            Assert.False(view.EnterGroupAt(joined));                      // Inside, nothing more to enter.
            items = RightClick(window, view, view.ScenarioChart.HeaderPoint(joined));
            Assert.DoesNotContain(items, i => Equals(i.Header, "Enregistrer dans les presets"));

            // A strategy group that cannot run is not published: its diagnostic is given, nothing is written.
            view.SelectElement(Guid.Empty, false);
            view.SelectElement(joined, false);
            Assert.Empty(view.CreateStepFromSelection("Étape"));
            Assert.Empty(view.CreateStrategyFromSelection(new("Locale", Regroup: true, SaveAsPreset: false)));
            Assert.Empty(view.PublishSelectedGroup());
            var strategy = Assert.Single(new StrategyDefinitionStore(_root).LoadAll());
            Assert.Equal(("Locale", StrategyConstructionKind.Strategy), (strategy.Name, strategy.Kind));
            Assert.NotEqual(view.Current!.Id, strategy.Id);
            Assert.Null(strategy.Workspace);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TheMenuOfAFreeObject_KeepsItsEssentialActions_AndItsCandleMenuUsesInputs()
    {
        var (window, view) = Open();
        try
        {
            var id = Objects(view, 1)[0];
            view.SelectElement(Guid.Empty, false);
            view.ScenarioChart.FitAll();
            Dispatcher.UIThread.RunJobs();
            var items = RightClick(window, view, view.ScenarioChart.HeaderPoint(id));
            Assert.Equal(["Placer automatiquement", "Dupliquer", "Supprimer"], items.Select(i => i.Header).OfType<string>());
            var name = items.Select(i => i.Header).OfType<Control>().SelectMany(c => c.GetLogicalDescendants()).OfType<TextBox>()
                .Single(t => t.Name == "ObjectNameInput");
            name.Text = "Impulsion";
            name.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Impulsion", view.Scenario!.Step(id)!.Name);

            items = RightClick(window, view, view.ScenarioChart.CandleCenter(id, 0));
            Assert.DoesNotContain(items, i => i.ItemsSource != null);    // No cascading sub-menu.
            view.ScenarioChart.ContextMenu?.Close();
            var history = view.CandleBar.GetLogicalDescendants().OfType<NumericUpDown>().Single(n => n.Name == "PreviousCandlesInput");
            history.Value = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(3, view.Scenario!.Step(id)!.Candles.Length);
            view.ScenarioChart.ContextMenu?.Close();
        }
        finally { window.Close(); }
    }

    private static void Press(Control card, string label)
    {
        var button = card.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, label));
        Assert.True(button.IsEnabled, label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Dispatcher.UIThread.RunJobs();
    }

    private static Border[] Cards(StrategyBuilderView view, string name) =>
        view.GetLogicalDescendants().OfType<Border>().Where(b => b.Name == name).ToArray();

    [AvaloniaFact]
    public void TheManuelMode_ShowsFreeObjectsAndGroups_FromTheSameDocument_AndItsCommandsReachTheChart()
    {
        var (window, view) = Open();
        try
        {
            var objects = Objects(view, 2);
            view.SelectElement(objects[0], false);
            view.SelectElement(objects[1], true);
            Assert.Empty(view.CreatePatternFromSelection(new("Double", Regroup: true, SaveAsPreset: false)));

            // Refonte §22: no second model; the free objects and the groups are kept in the Manuel mode too.
            view.SetMode(false);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(Cards(view, "FreeObjectCard"));
            var group = Assert.Single(Cards(view, "GroupCard"));
            Assert.Contains(group.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Double") == true);

            Press(group, "Dissocier");
            Assert.Empty(view.Current!.Space.GroupList);
            Assert.Equal(2, Cards(view, "FreeObjectCard").Length);
            Assert.Empty(Cards(view, "GroupCard"));

            Press(Cards(view, "FreeObjectCard")[0], "Créer une étape");
            var step = Assert.Single(view.Current!.Steps);
            Assert.Single(Cards(view, "FreeObjectCard"));

            // The same change is at once on the chart.
            view.SetMode(true);
            Dispatcher.UIThread.RunJobs();
            Assert.False(view.Scenario!.Step(step.Id)!.Free);
            Assert.Single(view.Scenario.Free);

            view.Undo();
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(view.Current!.Steps);
            Assert.Equal(2, view.Scenario!.Free.Length);
        }
        finally { window.Close(); }
    }
}
