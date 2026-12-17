using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Views;
using MarketData.Core.PriceAction;
using System.Text.Json;
using static BacktestApp.Controls.PatternTermKind;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;

namespace DatasetToolTest.BackTestApp.Views;

/// <summary>The common X/Y scenario inside the Strategy Builder: direct manipulation, comparisons, undo and persistence.</summary>
public sealed class StrategyScenarioViewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "strategy-scenario-view-" + Guid.NewGuid().ToString("N"));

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

    private static string Json(StrategyDocument strategy) => JsonSerializer.Serialize(strategy, StrategyDefinitionStore.Options);

    private PatternDocument SavePattern(string name = "Signal")
    {
        var pattern = Bullish(name);
        pattern.Save(new PatternDefinitionStore(_root));
        return pattern;
    }

    private (Window Window, StrategyBuilderView View) Open(StrategyDocument? strategy = null)
    {
        if (strategy != null) new StrategyDefinitionStore(_root).Save(strategy);
        var view = new StrategyBuilderView(new StrategyDefinitionStore(_root), new PatternDefinitionStore(_root));
        var window = new Window { Content = view, Width = 1600, Height = 1000 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        if (strategy != null) Assert.Equal(strategy.Id, view.Current!.Id);
        Assert.False(view.IsDirty, "dirty after load");
        view.ScenarioChart.FitAll();
        Dispatcher.UIThread.RunJobs();
        Assert.False(view.IsDirty, "dirty after fit");
        return (window, view);
    }

    private static Point OnWindow(StrategyBuilderView view, Window window, Point chartPoint) =>
        view.ScenarioChart.TranslatePoint(chartPoint, window)!.Value;

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from, RawInputModifiers.None);
        window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
        window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Tap(Window window, Point at, MouseButton button = MouseButton.Left)
    {
        window.MouseMove(at, RawInputModifiers.None);
        window.MouseDown(at, button, RawInputModifiers.None);
        window.MouseUp(at, button, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static MenuItem[] MenuItems(StrategyBuilderView view) =>
        (view.ScenarioChart.ContextMenu?.ItemsSource as IEnumerable<object>)?.OfType<MenuItem>().ToArray() ?? [];

    private static void Choose(StrategyBuilderView view, Func<string, bool> header)
    {
        var item = MenuItems(view).First(i => header(i.Header?.ToString() ?? ""));
        Assert.True(item.IsEnabled, item.Header?.ToString());
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        view.ScenarioChart.ContextMenu?.Close();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void DraggingAHeader_MovesOnlyTheLayout_AndUndoRedoRestoreIt()
    {
        var strategy = StrategyDocument.New("Deux étapes") with { Steps = [When("A", CloseAbove(1)), When("B", CloseAbove(1))] };
        var (window, view) = Open(strategy);
        try
        {
            string before = Json(view.Current!);
            var b = strategy.Steps[1].Id;
            var chart = view.ScenarioChart;
            long start = view.Scenario!.Step(b)!.StartNanoseconds;
            var header = OnWindow(view, window, chart.HeaderPoint(b));
            Drag(window, header, header + new Point(180, 0));

            Assert.Equal(before, Json(view.Current!));                    // Conditions and order untouched.
            Assert.True(view.Scenario!.Step(b)!.StartNanoseconds > start); // Only the drawing moved.
            Assert.NotNull(view.Layout!.Step(b).StartNanoseconds);
            Assert.True(view.IsDirty);
            Assert.True(view.CanUndo);
            Assert.Equal([strategy.Steps[0].Id, b], view.Scenario.Steps.Select(s => s.StepId));

            view.Undo();
            Dispatcher.UIThread.RunJobs();
            Assert.Null(view.Layout?.Step(b).StartNanoseconds);
            Assert.Equal(start, view.Scenario!.Step(b)!.StartNanoseconds);
            Assert.False(view.IsDirty);
            view.Redo();
            Dispatcher.UIThread.RunJobs();
            Assert.True(view.Scenario!.Step(b)!.StartNanoseconds > start);

            // The layout is saved beside the strategy and loaded again by a new view.
            Click(view, "SaveStrategyButton");
            long moved = view.Scenario.Step(b)!.StartNanoseconds;
            Assert.Equal(before, Json(Assert.Single(new StrategyDefinitionStore(_root).LoadAll())));
            window.Close();
            (window, view) = Open();
            Assert.Equal(moved, view.Scenario!.Step(b)!.StartNanoseconds);
            Assert.False(view.CanUndo);

            Click(view, "DeleteStrategyButton");
            Click(view, "DeleteStrategyButton");
            var layouts = new StrategyScenarioLayoutStore(new StrategyDefinitionStore(_root).FilePath);
            Assert.Equal("Stratégie supprimée : Deux étapes.", view.Status); // Also without any results folder.
            Assert.DoesNotContain(strategy.Id.ToString(), File.ReadAllText(layouts.FilePath));
            Assert.True(layouts.Load(strategy.Id).StepLayouts.IsEmpty);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DraggingAHeaderPastAnotherStep_ChangesTheExecutionOrder_InOneUndoableAction()
    {
        var strategy = StrategyDocument.New("Ordre") with { Steps = [When("A", CloseAbove(1)), When("B", CloseAbove(1)), When("C", CloseAbove(1))] };
        var (window, view) = Open(strategy);
        try
        {
            var (a, b, c) = (strategy.Steps[0].Id, strategy.Steps[1].Id, strategy.Steps[2].Id);
            var chart = view.ScenarioChart;
            var header = OnWindow(view, window, chart.HeaderPoint(c));
            double left = OnWindow(view, window, new Point(chart.HeaderPoint(a).X, 0)).X;
            Drag(window, header, new Point(left - 200, header.Y));

            Assert.Equal([c, a, b], view.Current!.Steps.Select(s => s.Id));          // The order follows the chart.
            Assert.Equal(["C", "A", "B"], view.Scenario!.Steps.OrderBy(s => s.StartNanoseconds).Select(s => s.Name));
            Assert.Equal(json(strategy.Steps[2]), json(view.Current.Steps[0]));        // Conditions untouched.
            Assert.Contains("ordre d'exécution suit le graphique", Find<TextBlock>(view, "ScenarioStatus").Text);
            Assert.Equal("Étape 1 — C", Name(view, "StepCard1"));                      // The list below too.

            view.Undo();                                                               // Position and order together.
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([a, b, c], view.Current!.Steps.Select(s => s.Id));
            Assert.Null(view.Layout?.Step(c).StartNanoseconds);
            Assert.False(view.IsDirty);

            // A move that stays between the same neighbours keeps the order.
            header = OnWindow(view, window, chart.HeaderPoint(c));
            Drag(window, header, header + new Point(60, 0));
            Assert.Equal([a, b, c], view.Current!.Steps.Select(s => s.Id));
        }
        finally { window.Close(); }

        static string json(StrategyStep step) => JsonSerializer.Serialize(step, StrategyDefinitionStore.Options);
    }

    private static string Name(StrategyBuilderView view, string card) =>
        Find<Border>(view, card).GetLogicalDescendants().OfType<TextBlock>().First().Text!;

    [AvaloniaFact]
    public void ACardDraggedInTheList_ChangesTheOrder_AndTheChartFollows_WhileItsButtonsStillWork()
    {
        var strategy = StrategyDocument.New("Liste") with { Steps = [When("A", CloseAbove(1)), When("B", CloseAbove(1)), When("C", CloseAbove(1))] };
        var (window, view) = Open(strategy);
        try
        {
            var (a, b, c) = (strategy.Steps[0].Id, strategy.Steps[1].Id, strategy.Steps[2].Id);
            // C is first placed explicitly on the chart, after B.
            var header = OnWindow(view, window, view.ScenarioChart.HeaderPoint(c));
            Drag(window, header, header + new Point(80, 0));
            Assert.NotNull(view.Layout!.Step(c).StartNanoseconds);

            Point Middle(string name)
            {
                var card = Find<Border>(view, name);
                card.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                return card.TranslatePoint(new Point(card.Bounds.Width / 3, card.Bounds.Height / 2), window)!.Value;
            }
            var third = Middle("StepCard3");
            var first = Middle("StepCard1");
            third = Middle("StepCard3");
            Assert.True(first.Y > 0 && third.Y < window.Height, $"cartes hors fenêtre : {first} {third}");
            // While the card is held, it follows the pointer and the cards it passes slide down to open its place.
            window.MouseMove(third, RawInputModifiers.None);
            window.MouseDown(third, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(new Point(third.X, (third.Y + first.Y) / 2), RawInputModifiers.LeftMouseButton);
            window.MouseMove(first - new Point(0, 30), RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("en position 1", view.Status);
            Assert.True(((TranslateTransform)Find<Border>(view, "StepCard3").RenderTransform!).Y < 0);
            Assert.True(((TranslateTransform)Find<Border>(view, "StepCard1").RenderTransform!).Y > 0);
            Assert.True(((TranslateTransform)Find<Border>(view, "StepCard2").RenderTransform!).Y > 0);
            Assert.Equal([a, b, c], view.Current!.Steps.Select(s => s.Id)); // Nothing changes before the release.
            window.MouseUp(first - new Point(0, 30), MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal([c, a, b], view.Current!.Steps.Select(s => s.Id));
            Assert.Equal("Étape 1 — C", Name(view, "StepCard1"));
            // The chart shows the new order: the explicit position of C no longer contradicts it.
            Assert.Null(view.Layout!.Step(c).StartNanoseconds);
            Assert.Equal([c, a, b], view.Scenario!.Steps.OrderBy(s => s.StartNanoseconds).ThenBy(s => s.Index).Select(s => s.StepId));
            view.Undo();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([a, b, c], view.Current!.Steps.Select(s => s.Id));
            Assert.NotNull(view.Layout!.Step(c).StartNanoseconds);

            // A simple click on a card selects it without moving anything.
            var second = Middle("StepCard2");
            Tap(window, second);
            Assert.Equal(b, view.SelectedStepId);
            Assert.Equal([a, b, c], view.Current!.Steps.Select(s => s.Id));

            // The card commands are Lucide icons, without up/down buttons: a real click runs the command, never a drag.
            Assert.Empty(view.GetLogicalDescendants().OfType<Button>().Where(x => x.Name?.StartsWith("MoveUpStep") == true ||
                x.Name?.StartsWith("MoveDownStep") == true));
            var show = Find<Button>(view, "ShowStep3");
            var card3 = Find<Border>(view, "StepCard3");
            card3.BringIntoView(new Rect(0, 0, card3.Bounds.Width, card3.Bounds.Height + 40)); // Whole card, clear of the scroll bar.
            Dispatcher.UIThread.RunJobs();
            Assert.False(show.Content is string);
            Assert.Equal("Voir sur le graphique", ToolTip.GetTip(show));
            var at = show.TranslatePoint(new Point(show.Bounds.Width / 2, show.Bounds.Height / 2), window)!.Value;
            Tap(window, at);
            Assert.Equal(c, view.SelectedStepId);
            Assert.Equal([a, b, c], view.Current!.Steps.Select(s => s.Id));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ThePriceAxisIsOnTheLeft_AndZoomsLikeTheMainChartWhenDragged()
    {
        var strategy = StrategyDocument.New("Axes") with { Steps = [When("A", CloseAbove(1)), When("B", CloseAbove(1))] };
        var (window, view) = Open(strategy);
        try
        {
            var chart = view.ScenarioChart;
            var step = view.Scenario!.Steps[0];
            // The plot starts after the axis, which has the main chart's width.
            Assert.Equal(ChartPlotLayout.LeftAxisWidth, StrategyScenarioChart.PriceAxisWidth);
            Assert.True(chart.X(step.StartNanoseconds) >= StrategyScenarioChart.PriceAxisWidth);
            Assert.Equal(step.StartNanoseconds, chart.TimeAt(chart.X(step.StartNanoseconds)), 1_000_000_000L);

            // Drag down on the price axis: vertical zoom out around the pressed price (the price under the pointer stays).
            var press = new Point(StrategyScenarioChart.PriceAxisWidth / 2, StrategyScenarioChart.HeaderHeight + 150);
            decimal anchor = chart.PriceAt(press.Y);
            double spread = chart.Y(anchor - 5) - chart.Y(anchor + 5);
            long xBefore = chart.TimeAt(300);
            var at = OnWindow(view, window, press);
            Drag(window, at, at + new Point(0, 60));
            Assert.True(chart.Y(anchor - 5) - chart.Y(anchor + 5) < spread);            // Zoomed out.
            Assert.True(Math.Abs(anchor - chart.PriceAt(press.Y)) < 0.01m);               // Anchor kept.
            Assert.Equal(xBefore, chart.TimeAt(300));                                   // Time untouched.
            Drag(window, at, at - new Point(0, 120));
            Assert.True(chart.Y(anchor - 5) - chart.Y(anchor + 5) > spread * 0.9);      // Zoomed in again.

            // Drag right on the time axis: horizontal zoom in around the pressed instant.
            double width = chart.X(step.EndNanoseconds) - chart.X(step.StartNanoseconds);
            var timeAxis = OnWindow(view, window, new Point(StrategyScenarioChart.PriceAxisWidth + 200, chart.Bounds.Height - 8));
            long instant = chart.TimeAt(StrategyScenarioChart.PriceAxisWidth + 200);
            Drag(window, timeAxis, timeAxis + new Point(50, 0));
            Assert.True(chart.X(step.EndNanoseconds) - chart.X(step.StartNanoseconds) > width);
            Assert.Equal(instant, chart.TimeAt(StrategyScenarioChart.PriceAxisWidth + 200), 1_000_000_000L);
            Assert.Empty(view.Layout?.StepLayouts ?? []);                               // The camera never changes data.
            Assert.False(view.IsDirty);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ComparisonBadgesOnTheSameCandles_NeverOverlap()
    {
        // Five comparisons between the same levels: without placement their badges are drawn at the same place.
        var step = When("Dense", StrategyCondition.All(
            Cmp(P(Close), ">", P(Low)), Cmp(P(Close), ">=", P(Low)), Cmp(P(Close), "!=", P(Low)),
            Cmp(P(Low), "<", P(Close)), Cmp(P(Low), "<=", P(Close))));
        var strategy = StrategyDocument.New("Dense") with { Steps = [step] };
        var (window, view) = Open(strategy);
        try
        {
            view.ScenarioChart.FitAll();
            view.ScenarioChart.ZoomX(0.25); // Zoomed out: everything is close.
            Dispatcher.UIThread.RunJobs();
            var boxes = view.Scenario!.Links.Select(l => view.ScenarioChart.LinkBox(l.ConditionId)).ToArray();
            Assert.Equal(5, boxes.Length);
            Assert.All(boxes, b => Assert.NotNull(b));
            for (int i = 0; i < boxes.Length; i++)
                for (int j = i + 1; j < boxes.Length; j++)
                    Assert.False(boxes[i]!.Value.Intersects(boxes[j]!.Value), $"badges {i} et {j} superposés");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DraggingACandleOrAHandle_RetouchesThePreviewOnly()
    {
        var strategy = StrategyDocument.New("Retouche") with { Steps = [When("A", CloseAbove(1))] };
        var (window, view) = Open(strategy);
        try
        {
            string before = Json(view.Current!);
            var a = strategy.Steps[0].Id;
            var chart = view.ScenarioChart;
            var original = view.Scenario!.Step(a)!.Candle(0)!.Candle;

            var center = OnWindow(view, window, chart.CandleCenter(a, 0));
            Drag(window, center, center - new Point(0, 40));
            var moved = view.Scenario!.Step(a)!.Candle(0)!.Candle;
            Assert.True(moved.High > original.High);
            Assert.Equal(moved.High - original.High, moved.Low - original.Low);
            Assert.True(view.Layout!.Step(a).Edit(0).DeltaY > 0);

            chart.SelectCandle(a, 0);
            Dispatcher.UIThread.RunJobs();
            var upper = OnWindow(view, window, chart.HandlePoint(a, 0, StrategyCandleHandle.UpperWick));
            Drag(window, upper, upper - new Point(0, 30));
            var stretched = view.Scenario!.Step(a)!.Candle(0)!.Candle;
            Assert.True(stretched.High > moved.High);
            Assert.Equal(moved.Low, stretched.Low);
            Assert.True(stretched.IsValid);

            Assert.Equal(before, Json(view.Current!));
            Click(view, "ScenarioResetButton");
            Assert.True(view.Layout!.Step(a).IsDefault);
            Assert.Equal(original.High, view.Scenario!.Step(a)!.Candle(0)!.Candle.High);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TwoClicksInCompareMode_CreateARealComparisonInTheLaterStep()
    {
        var pattern = SavePattern();
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var second = When("Cassure", CloseAbove(1));
        var (window, view) = Open(StrategyDocument.New("Comparaison") with { Steps = [first, second] });
        try
        {
            var chart = view.ScenarioChart;
            Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioCompareButton").IsChecked = true;
            Tap(window, OnWindow(view, window, chart.CharacteristicPoint(first.Id, 0, "High")));
            if (MenuItems(view).Length > 0 && chart.PendingPoint == null) Choose(view, h => h.EndsWith(".High", StringComparison.Ordinal));
            Assert.NotNull(chart.PendingPoint);

            Tap(window, OnWindow(view, window, chart.CharacteristicPoint(second.Id, 0, "Close")));
            if (chart.PendingPoint != null || !MenuItems(view).Any(i => i.Header?.ToString()?.Contains(" > ") == true))
                Choose(view, h => h.EndsWith(".Close", StringComparison.Ordinal));
            // The operator menu proposes the relation seen on the chart first, then the others and the invalidation.
            var operators = MenuItems(view);
            Assert.Contains(operators, i => i.Header?.ToString() == "En condition d'invalidation");
            Choose(view, h => h.Contains(" < ", StringComparison.Ordinal));

            var updated = view.Current!.Steps[1];
            Assert.Equal(2, updated.Validation.Children.Length); // The original leaf AND the new comparison.
            Assert.Equal(second.Validation, updated.Validation.Children[0]);
            var comparison = updated.Validation.Children[1].Comparison!;
            Assert.Equal("<", comparison.Operator);
            Assert.Equal(StrategyTermKind.OccurrencePrice, comparison.Left.Kind);
            Assert.Equal(first.Id, comparison.Left.Occurrence!.StepId);
            Assert.Empty(view.Current.Steps[0].Validation.Children);
            Assert.Empty(view.Diagnostics);
            // The new comparison is drawn as a link between the two steps.
            Assert.Contains(view.Scenario!.Links, l => l.Left != null && l.Right != null && l.Left.StepId != l.Right.StepId);

            view.Undo();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(second.Validation, view.Current!.Steps[1].Validation);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ACharacteristicOfAStepWithoutPattern_IsRefusedFromALaterStep()
    {
        var a = When("A", CloseAbove(1));
        var b = When("B", CloseAbove(1));
        var (window, view) = Open(StrategyDocument.New("Refus") with { Steps = [a, b] });
        try
        {
            string before = Json(view.Current!);
            var left = new StrategyScenarioPoint(a.Id, 0, view.Scenario!.Characteristics(a.Id, 0).First(c => c.Names.Contains("High")).Annotation);
            var right = new StrategyScenarioPoint(b.Id, 0, view.Scenario.Characteristics(b.Id, 0).First(c => c.Names.Contains("Close")).Annotation);
            string? refusal = view.AddComparison((left, "High"), ">", (right, "Close"), false);
            Assert.NotNull(refusal);
            Assert.Contains("pas de pattern", refusal);
            Assert.Equal(before, Json(view.Current!));
            Assert.Contains("non créée", Find<TextBlock>(view, "ScenarioStatus").Text);

            // Inside one step the same two clicks are a valid comparison of its own candles.
            var low = new StrategyScenarioPoint(b.Id, 0, view.Scenario.Characteristics(b.Id, 0).First(c => c.Names.Contains("Low")).Annotation);
            Assert.Null(view.AddComparison((right, "Close"), ">", (low, "Low"), true));
            Assert.Single(view.Current!.Steps[1].Invalidation.Children);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PatternGallery_AddsAPatternStep_AndAPatternConditionToTheSelectedStep()
    {
        var signal = SavePattern("Signal");
        var filter = SavePattern("Filtre");
        var (window, view) = Open(StrategyDocument.New("Galerie") with { Steps = [When("A", CloseAbove(1))] });
        try
        {
            var gallery = view.PatternGallery();
            var buttons = gallery.GetLogicalDescendants().OfType<Button>().ToArray();
            Assert.Contains(buttons, b => b.Name == "AddPatternStep_Signal");
            Assert.False(buttons.Single(b => b.Name == "AddPatternCondition_Filtre").IsEnabled); // No step selected yet.

            view.AddPatternStep(signal);
            var step = view.Current!.Steps[1];
            Assert.Equal(signal.Sequence.Id, step.PatternId);
            Assert.Equal(step.Id, view.SelectedStepId);
            Assert.Equal(StrategyScenarioStepKind.Pattern, view.Scenario!.Step(step.Id)!.Kind);

            view.AddPatternCondition(filter);
            var condition = Assert.Single(view.Current!.Steps[1].Validation.Children).Comparison!;
            Assert.Equal(filter.Sequence.Id, condition.Left.Occurrence!.PatternId);
            Assert.Equal(signal.Sequence.Id, view.Current.Steps[1].PatternId); // Still one trigger pattern.
            Assert.Empty(view.Diagnostics);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void StepMenu_DuplicatesAndDeletesWithConfirmation()
    {
        var pattern = SavePattern();
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var acquired = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), new PatternTerm(High));
        var second = When("Cassure", Cmp(P(Close), ">", acquired));
        var (window, view) = Open(StrategyDocument.New("Menu") with { Steps = [first, second] });
        try
        {
            var chart = view.ScenarioChart;
            Tap(window, OnWindow(view, window, chart.HeaderPoint(second.Id)), MouseButton.Right);
            Choose(view, h => h == "Dupliquer");
            Assert.Equal(["Pattern", "Cassure", "Cassure (copie)"], view.Current!.Steps.Select(s => s.Name));
            var copy = view.Current.Steps[2];
            Assert.NotEqual(second.Id, copy.Id);
            Assert.NotEqual(second.Validation.Id, copy.Validation.Id);
            Assert.Equal(copy.Id, view.SelectedStepId);

            // Deleting a referenced step asks twice and names the dependants.
            Tap(window, OnWindow(view, window, chart.HeaderPoint(first.Id)), MouseButton.Right);
            Choose(view, h => h == "Supprimer…");
            Assert.Equal(3, view.Current!.Steps.Length);
            Assert.Contains("Cassure", Find<TextBlock>(view, "ScenarioStatus").Text);
            Tap(window, OnWindow(view, window, chart.HeaderPoint(first.Id)), MouseButton.Right);
            Choose(view, h => h.StartsWith("Confirmer la suppression", StringComparison.Ordinal) && h.Contains("Cassure"));
            Assert.Equal(["Cassure", "Cassure (copie)"], view.Current!.Steps.Select(s => s.Name));
            Assert.Contains(view.Diagnostics, d => d.StepId == second.Id);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Simulation_RunsTheRealEngineOnTheScenario_AndConstructionComesBackOnTheNextChange()
    {
        var pattern = SavePattern();
        var strategy = StrategyDocument.New("Simulation") with
        {
            Steps = [StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event }]
        };
        var (window, view) = Open(strategy);
        try
        {
            string before = Json(view.Current!);
            Click(view, "ScenarioSimulateButton");
            Assert.Contains(view.ScenarioChart.Marks, m => m.Text == "✓ 1");
            Assert.StartsWith("SIMULATION", view.ScenarioChart.ModeText);
            Assert.Contains("1/1", Find<TextBlock>(view, "ScenarioStatus").Text);
            Assert.Equal(before, Json(view.Current!));

            Click(view, "ScenarioConstructionButton");
            Assert.Empty(view.ScenarioChart.Marks);
            Assert.StartsWith("CONSTRUCTION", view.ScenarioChart.ModeText);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PriceTermsCanBeTypedAsAFormula_AndAnInvalidDraftNeverChangesTheTree()
    {
        var (window, view) = Open(StrategyDocument.New("Formule") with { Steps = [When("A", CloseAbove(1))] });
        try
        {
            Click(view, "AddStepButton");
            Click(view, "AddValidationComparisonButton");
            var formulas = view.GetLogicalDescendants().OfType<TextBox>().Where(t => t.Name == "StrategyFormulaInput").ToArray();
            Assert.Equal(2, formulas.Length); // Close and Open of the default comparison.
            Assert.Equal("Close", formulas[0].Text);

            formulas[0].Text = "N-1.Low + 2 *";
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("Brouillon conservé") == true);
            formulas[0].Text = "N-1.Low + 2";
            Dispatcher.UIThread.RunJobs();
            Click(view, "ApplyComparisonButton");
            Click(view, "ApplyStepButton");

            var comparison = view.Current!.Steps[1].Validation.Comparison ?? view.Current.Steps[1].Validation.Children.Single().Comparison!;
            var expected = new PatternExpressionSyntax(new PatternPresetLibrary()).Parse("N-1.Low + 2").Term;
            Assert.Equal(StrategyTerm.Of(expected!), comparison.Left);
            Assert.Empty(view.Diagnostics);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ACharacteristicIsInsertedAtTheCaretOfTheFormula()
    {
        var box = new TextBox { Text = "Close >  * 1.5" };
        var window = new Window { Content = box };
        window.Show();
        try
        {
            box.SelectionStart = box.SelectionEnd = 8;
            StrategyTermEditor.Insert(box, "N-1.Body");
            Assert.Equal("Close > N-1.Body * 1.5", box.Text);
            Assert.Equal(16, box.CaretIndex);
            box.SelectionStart = 0;
            box.SelectionEnd = 5;
            StrategyTermEditor.Insert(box, "High");
            Assert.Equal("High > N-1.Body * 1.5", box.Text);
        }
        finally { window.Close(); }
    }

    private (PatternDocument Pattern, StrategyStep First, StrategyStep Second) ZoneThenReturn()
    {
        var pattern = SavePattern("FVG");
        var first = StrategyStep.New("FVG") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var zone = pattern.Rectangles.Single();
        var low = StrategyTerm.Object(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), zone.Id, StrategyObjectField.Bottom);
        var second = When("Retour", Cmp(P(Close), ">=", low)) with { Timeframe = 300 };
        return (pattern, first, second);
    }

    [AvaloniaFact]
    public void AComparisonDrawnOnTheChartIsEditedMovedAndDeleted()
    {
        var (_, first, second) = ZoneThenReturn();
        var (window, view) = Open(StrategyDocument.New("Édition") with { Steps = [first, second] });
        try
        {
            var link = Assert.Single(view.Scenario!.Links);
            // A click on its badge opens the comparison menu.
            Dispatcher.UIThread.RunJobs();
            var badge = view.ScenarioChart.LinkBox(link.ConditionId);
            Assert.NotNull(badge);
            Tap(window, OnWindow(view, window, badge!.Value.Center));
            Assert.Contains(MenuItems(view), i => i.Header?.ToString() == "Supprimer la comparaison");
            Choose(view, h => h == "Inverser les opérandes");
            var inverted = view.Current!.Steps[1].Validation.Comparisons().Single();
            Assert.Equal("<=", inverted.Operator);
            Assert.Equal(StrategyTermKind.ObjectField, inverted.Left.Kind);

            link = Assert.Single(view.Scenario!.Links);
            Assert.Null(view.EditComparison(link, c => c with { Operator = "<" }));
            Assert.Equal("<", view.Current!.Steps[1].Validation.Comparisons().Single().Operator);
            Assert.Equal(link.ConditionId, Assert.Single(view.Scenario!.Links).ConditionId); // Same node, same identity.

            view.MoveComparison(Assert.Single(view.Scenario!.Links));
            Assert.Empty(view.Current!.Steps[1].Validation.Comparisons());
            Assert.Single(view.Current.Steps[1].Invalidation.Comparisons());
            Assert.True(Assert.Single(view.Scenario!.Links).Invalidation);

            view.RemoveComparison(Assert.Single(view.Scenario!.Links));
            Assert.Empty(view.Current!.Steps[1].Invalidation.Comparisons());
            Assert.Single(view.Scenario!.Objects); // The rectangle it read is kept.
            Assert.Equal(2, view.Current.Steps.Length);
            view.Undo();
            Dispatcher.UIThread.RunJobs();
            Assert.Single(view.Current!.Steps[1].Invalidation.Comparisons());

        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void StopLossAndTakeProfitArePickedOnTheChart_AndDraggedLevelsRespectTheirExpressions()
    {
        var (pattern, first, second) = ZoneThenReturn();
        var (window, view) = Open(StrategyDocument.New("Déclencheur") with { Steps = [first, second] });
        try
        {
            var bottom = view.Scenario!.Objects.Single();
            var point = new StrategyScenarioPoint(first.Id, 0,
                new PatternAnnotation(PatternAnnotationKind.Level, 0, bottom.Bottom!.Value, bottom.Bottom.Value, "Bottom"), bottom.DrawingId);
            Assert.NotNull(view.SetTradeLevel("TP", point, "Bottom")); // No trigger yet: the Stop Loss creates it.
            Assert.Null(view.SetTradeLevel("SL", point, "Bottom", -2));

            var plan = view.Current!.Position!;
            Assert.Equal(StrategyDirection.Long, plan.Direction);
            Assert.Equal(StrategyTermKind.Subtract, plan.StopLoss.Kind);
            Assert.Equal(StrategyTermKind.ObjectField, plan.StopLoss.Left!.Kind);
            Assert.Equal(first.Id, plan.StopLoss.Left.Occurrence!.StepId);
            Assert.Equal(StrategyTermKind.TickSize, plan.StopLoss.Right!.Right!.Kind);
            Assert.Equal(2m, plan.RiskReward);
            Assert.Empty(view.Diagnostics);

            var trade = view.ScenarioChart.Trade!;
            Assert.True(trade.IsComplete);
            Assert.Equal(bottom.Bottom - 2 * FuturesInstrument.Nq.TickSize, trade.StopLoss);
            Assert.True(trade.IsCoherent);

            // Dragging a TP expressed in R changes the ratio parameter; dragging a computed SL changes nothing.
            view.ScenarioChart.FitTrade();
            Dispatcher.UIThread.RunJobs();
            var tp = OnWindow(view, window, view.ScenarioChart.TradeLevelPoint("TP")!.Value);
            Drag(window, tp, tp - new Point(0, 40));
            Assert.True(view.Current!.Position!.RiskReward > 2m);
            Assert.Equal(plan.StopLoss, view.Current.Position.StopLoss);
            string before = Json(view.Current);
            view.MoveTradeLevel("SL", trade.StopLoss!.Value - 5);
            Assert.Equal(before, Json(view.Current!));
            Assert.Contains("dynamique", Find<TextBlock>(view, "ScenarioStatus").Text);
            view.MoveTradeLevel("Entry", 1);
            Assert.Contains("marché", Find<TextBlock>(view, "ScenarioStatus").Text);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CustomPresetsOfSavedPatterns_AreOfferedAndInsertedInTheChosenContext()
    {
        var library = new PatternPresetLibrary();
        var midpoint = new PatternPreset(Guid.NewGuid(), "Milieu", new PatternExpressionSyntax(library).Parse("(High + Low) / 2").Term!);
        var pattern = Bullish("Avec preset") with { Presets = [.. library.Items, midpoint] };
        pattern.Save(new PatternDefinitionStore(_root));
        var (window, view) = Open(StrategyDocument.New("Presets") with { Steps = [When("A", StrategyCondition.All(CloseAbove(1)))] });
        try
        {
            var panel = view.PresetPanel();
            var gallery = panel.GetLogicalDescendants().OfType<PatternPresetGallery>().Single();
            Assert.Contains(gallery.VisibleItems, i => i.Name == "Milieu");
            Assert.False(view.InsertPreset("Milieu")); // No formula being edited: nothing is guessed.

            Click(view, "EditStep1");
            Click(view, "AddValidationComparisonButton");
            var formula = view.GetLogicalDescendants().OfType<TextBox>().First(t => t.Name == "StrategyFormulaInput");
            formula.Focus();
            formula.Text = "";
            Dispatcher.UIThread.RunJobs();
            Find<ComboBox>(panel, "ScenarioPresetContextInput").SelectedIndex = 1;
            Assert.True(view.InsertPreset("Milieu"));
            Assert.Equal("N-1.Milieu", formula.Text);
            Dispatcher.UIThread.RunJobs();
            Click(view, "ApplyComparisonButton");
            Click(view, "ApplyStepButton");
            var left = view.Current!.Steps[0].Validation.Comparisons().Last().Left;
            Assert.Equal(midpoint.Id, left.Price!.Reference);
            Assert.Equal(1, left.Price.Offset);
            Assert.Empty(view.Diagnostics);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void PresetUnionKeepsDefaultsAndLeavesClashesOut()
    {
        var library = new PatternPresetLibrary();
        var syntax = new PatternExpressionSyntax(library);
        var a = new PatternPreset(Guid.NewGuid(), "Milieu", syntax.Parse("(High + Low) / 2").Term!);
        var sameName = new PatternPreset(Guid.NewGuid(), "milieu", syntax.Parse("High").Term!);
        var body = library.Items.Single(p => p.Name == "Body");
        var adaptedDefault = body with { Expression = syntax.Parse("High - Low").Term! };
        var merged = PatternPresetLibrary.Union([[a], [sameName], [adaptedDefault]], out int skipped);
        Assert.Equal(1, skipped);
        Assert.Contains(merged.Items, p => p.Id == a.Id);
        Assert.DoesNotContain(merged.Items, p => p.Id == sameName.Id);
        Assert.Equal(body, merged.Items.Single(p => p.Id == body.Id)); // A pattern's own adaptation stays in the pattern.
        Assert.Equal(library.Items.Count() + 1, merged.Items.Count());
    }

    [AvaloniaFact]
    public void StepsAreCreatedWhereTheUserClicksOrDropsAPattern()
    {
        var pattern = SavePattern("Signal");
        var (window, view) = Open(StrategyDocument.New("Positions") with { Steps = [When("A", CloseAbove(1))] });
        try
        {
            long at = view.Scenario!.End + 3_600_000_000_000L;
            view.AddStepAt(at);
            Find<TextBox>(view, "StepNameInput").Text = "Ici";
            Click(view, "AddValidationComparisonButton");
            Click(view, "ApplyComparisonButton");
            Click(view, "ApplyStepButton");
            var added = view.Current!.Steps[1];
            Assert.Equal(at, view.Layout!.Step(added.Id).StartNanoseconds);
            Assert.True(view.Scenario!.Step(added.Id)!.StartNanoseconds >= at);
            Assert.Equal(Json(view.Current), Json(view.Current)); // No time condition was created.
            Assert.DoesNotContain(added.Validation.Comparisons(), c => c.Left.Kind is StrategyTermKind.TimeOfDayOf or StrategyTermKind.CurrentTime);

            var chart = view.ScenarioChart;
            chart.DropPattern(pattern.Sequence.Id, new Point(chart.X(at + 7_200_000_000_000L), 200));
            var dropped = view.Current!.Steps[2];
            Assert.Equal(pattern.Sequence.Id, dropped.PatternId);
            Assert.NotNull(view.Layout!.Step(dropped.Id).StartNanoseconds);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void AVariantSpecialisesThePatternLocally_AndTheOriginalIsUnchanged()
    {
        var (pattern, first, second) = ZoneThenReturn();
        var (window, view) = Open(StrategyDocument.New("Variante") with { Steps = [first, second] });
        try
        {
            var store = new PatternDefinitionStore(_root);
            string original = Assert.Single(store.LoadAll()).Json;
            view.CreateVariant(first.Id);
            var saved = store.LoadAll();
            Assert.Equal(2, saved.Count);
            Assert.Equal(original, saved.Single(p => p.Id == pattern.Sequence.Id).Json);
            var variant = saved.Single(p => p.Id != pattern.Sequence.Id);
            Assert.Equal("FVG (variante)", variant.Name);
            Assert.Equal(variant.Id, view.Current!.Steps[0].PatternId);
            var reference = view.Current.Steps[1].Validation.Comparisons().Single().Right.Occurrence!;
            Assert.Equal((first.Id, variant.Id), (reference.StepId, reference.PatternId));
            Assert.Empty(view.Diagnostics);
            Assert.Single(view.Scenario!.Objects);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void MenusLockTheIllustration_PlaceAStepAfterAnother_AndRetouchNumerically()
    {
        var pattern = SavePattern("Signal");
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var high = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), new PatternTerm(High));
        var second = When("Cassure", Cmp(P(High), ">", high));
        var third = When("Fin", CloseAbove(1));
        var (window, view) = Open(StrategyDocument.New("Menus") with { Steps = [first, second, third] });
        try
        {
            var chart = view.ScenarioChart;
            Assert.True(Assert.Single(view.Scenario!.Links, l => l.OwnerStepId == second.Id).Holds); // Aligned automatically.
            Assert.NotNull(view.Scenario.Step(second.Id)!.Adjustment);

            Tap(window, OnWindow(view, window, chart.HeaderPoint(second.Id)), MouseButton.Right);
            Choose(view, h => h.StartsWith("Verrouiller", StringComparison.Ordinal));
            Assert.True(view.Layout!.Step(second.Id).Locked);
            Assert.True(view.Scenario!.Step(second.Id)!.Locked);
            Assert.Contains("aperçu verrouillé", view.Selection(second.Id));
            // The locked step stays still; the earlier step moves instead (§95), so the comparison still holds.
            Assert.Null(view.Scenario.Step(second.Id)!.Adjustment);
            Assert.True(Assert.Single(view.Scenario.Links, l => l.OwnerStepId == second.Id).Holds);
            Assert.NotNull(view.Scenario.Step(first.Id)!.Adjustment);

            Find<CheckBox>(view, "ScenarioAutoAlignInput").IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.True(view.Layout!.Display.ManualOnly);

            Tap(window, OnWindow(view, window, chart.HeaderPoint(third.Id)), MouseButton.Right);
            var placeAfter = MenuItems(view).Single(i => i.Header?.ToString()?.StartsWith("Placer après") == true);
            var target = placeAfter.ItemsSource!.OfType<MenuItem>().Single(i => i.Header?.ToString() == "Après « 1 · Pattern »");
            target.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, target));
            chart.ContextMenu?.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["Pattern", "Fin", "Cassure"], view.Current!.Steps.Select(s => s.Name));

            var editor = view.RetouchEditor(third.Id, 0);
            var window2 = new Window { Content = editor };
            window2.Show();
            Find<NumericUpDown>(editor, "RetouchDeltaBody").Value = 3;
            Find<NumericUpDown>(editor, "RetouchDeltaY").Value = -2;
            Click(editor, "RetouchApplyButton");
            window2.Close();
            Assert.Equal(new StrategyCandleEdit(0, DeltaY: -2, DeltaBody: 3), view.Layout!.Step(third.Id).Edit(0));
        }
        finally { window.Close(); }
    }
}
