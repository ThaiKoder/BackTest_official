using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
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
}
