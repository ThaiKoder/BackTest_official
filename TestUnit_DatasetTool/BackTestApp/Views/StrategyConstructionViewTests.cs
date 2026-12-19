using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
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

/// <summary>
/// Common construction in the Strategy Builder (§14–18, scenarios A, H and J; refonte §6, §14): a construction started
/// in the free workspace, its free candles turned into a step, its local pattern edited on the scenario chart and in
/// Price Action Studio's editor, then published as pattern or strategy presets only on request, without starting
/// again and without overwriting what is already saved.
/// </summary>
public sealed class StrategyConstructionViewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "strategy-construction-" + Guid.NewGuid().ToString("N"));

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

    /// <summary>« Nouvelle construction », then its free candle object (selected) becomes the step « N ».</summary>
    private static StrategyStep StartWithAStep(StrategyBuilderView view)
    {
        Click(view, "NewConstructionButton");
        view.SelectElement(Assert.Single(view.Current!.Space.ObjectList), false);
        Assert.Empty(view.CreateStepFromSelection("N"));
        return Assert.Single(view.Current!.Steps);
    }

    private static PatternDocument LocalPattern(StrategyBuilderView view, Guid stepId)
    {
        var id = view.Current!.Steps.Single(s => s.Id == stepId).PatternId!.Value;
        Assert.True(view.Current.IsLocalPattern(id));
        return view.Current.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id];
    }

    [AvaloniaFact]
    public void ANewConstruction_StartsLikeAPattern_AndItsCandlesAreEditedOnTheScenarioChart()
    {
        var (window, view) = Open();
        try
        {
            // The first free candle is available without starting a selection.
            Click(view, "NewConstructionButton");
            Assert.Empty(view.Current!.Steps);
            var free = Assert.Single(view.Current.Space.ObjectList);
            Assert.True(view.ConstructionSelection.IsEmpty);
            Assert.False(view.SelectionBar.IsVisible);
            view.SelectElement(free, false);
            Assert.Equal([StrategyElementRef.Candles(free)], view.ConstructionSelection.Items);
            Assert.Equal(["Ajoutez au moins une étape."], view.Diagnostics.Select(d => d.Message));
            Assert.Single(view.Scenario!.Step(free)!.Candles);
            Assert.Null(view.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "NewStrategyButton"));

            Assert.Empty(view.CreateStepFromSelection("N"));
            var construction = view.Current!;
            Assert.Equal(StrategyConstructionKind.Draft, construction.Kind);
            var step = Assert.Single(construction.Steps);
            Assert.Equal(free, step.PatternId);                          // The object itself becomes the step's pattern.
            Assert.Empty(construction.Space.ObjectList);
            var pattern = LocalPattern(view, step.Id);
            var n = Assert.Single(pattern.Sequence.Candles);
            Assert.Equal(CandleDirectionConstraint.Both, n.Direction);
            Assert.Empty(view.Diagnostics);
            Assert.Null(construction.Position);                       // No trigger, no position required (§28).
            Assert.Single(view.Scenario!.Step(step.Id)!.Candles);

            // Historical candles and directions are part of the local pattern's definition (§19–21).
            view.ResizeLocalPattern(step.Id, 2);
            view.SetCandleDirection(step.Id, 0, CandleDirectionConstraint.Bullish);
            view.SetCandleDirection(step.Id, 1, CandleDirectionConstraint.Bearish);
            pattern = LocalPattern(view, step.Id);
            Assert.Equal(2, pattern.Sequence.PreviousCandleCount);
            Assert.Equal([CandleDirectionConstraint.Both, CandleDirectionConstraint.Bearish, CandleDirectionConstraint.Bullish],
                pattern.Sequence.Candles.Select(c => c.Direction));
            var drawn = view.Scenario!.Step(step.Id)!;
            Assert.Equal(3, drawn.Candles.Length);
            Assert.Equal(CandleDirectionConstraint.Bullish, drawn.Candle(0)!.Candle.Direction);
            Assert.True(drawn.Candle(0)!.Candle.Close > drawn.Candle(0)!.Candle.Open);
            Assert.True(drawn.Candle(1)!.Candle.Close < drawn.Candle(1)!.Candle.Open);
            view.ResizeLocalPattern(step.Id, 1);
            Assert.Equal(1, LocalPattern(view, step.Id).Sequence.PreviousCandleCount);

            view.Undo();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, LocalPattern(view, step.Id).Sequence.PreviousCandleCount);
            Assert.Empty(new PatternDefinitionStore(_root).LoadAll()); // The library never sees a draft.
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void AComparisonClickedOnTheCandlesOfALocalPattern_JoinsItsConditions_AndTheCandlesAdapt()
    {
        var (window, view) = Open();
        try
        {
            StartWithAStep(view);
            var step = view.Current!.Steps[0];
            view.ResizeLocalPattern(step.Id, 1);
            var before = view.Scenario!.Step(step.Id)!;
            Assert.False(before.Candle(0)!.Candle.Low > before.Candle(1)!.Candle.High);
            StrategyScenarioPoint Point(int barsAgo, string name) =>
                new(step.Id, barsAgo, view.Scenario!.Characteristics(step.Id, barsAgo).First(c => c.Names.Contains(name)).Annotation);

            Assert.Null(view.AddComparison((Point(0, "Low"), "Low"), ">", (Point(1, "High"), "High"), false));

            // Same path as « Ajouter une comparaison… »: a condition of the local pattern, not of the strategy step.
            var comparison = Assert.Single(LocalPattern(view, step.Id).Conditions.Comparisons());
            Assert.Equal(">", comparison.Operator);
            Assert.True(view.Current!.Steps[0].Validation.IsEmpty);
            var after = view.Scenario!.Step(step.Id)!;
            Assert.True(after.Candle(0)!.Candle.Low > after.Candle(1)!.Candle.High);       // The candles adapt.
            Assert.Equal(before.Candle(1)!.Candle.High, after.Candle(1)!.Candle.High);     // The earlier candle stays.
            Assert.Contains("pattern local", Find<TextBlock>(view, "ScenarioStatus").Text);

            view.Undo();
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(LocalPattern(view, step.Id).Conditions.Comparisons());

            // An invalidation has no equivalent in a pattern: it stays a comparison of the strategy step.
            Assert.Null(view.AddComparison((Point(0, "Low"), "Low"), "<", (Point(1, "Low"), "Low"), true));
            Assert.Empty(LocalPattern(view, step.Id).Conditions.Comparisons());
            Assert.Single(view.Current!.Steps[0].Invalidation.Children);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PresetsMathematiques_OpensPriceActionStudiosPresetWindow_OnTheLocalPattern()
    {
        var (window, view) = Open();
        try
        {
            Assert.Equal("Presets mathématiques", Find<Button>(view, "ScenarioPresetsButton").Content);
            StartWithAStep(view);
            var step = view.Current!.Steps[0];
            Click(view, "ScenarioPresetsButton");
            var presets = Assert.IsType<PatternPresetWindow>(Assert.Single(window.OwnedWindows));
            Assert.Equal("Presets mathématiques", presets.Title);
            Click(view, "ScenarioPresetsButton");                       // Same as Price Action Studio: activated, not reopened.
            Assert.Single(window.OwnedWindows);

            // A preset saved in the window is applied live to the local pattern, and undone like any change.
            presets.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Nouveau"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            presets.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Name == "PresetName").Text = "Milieu";
            presets.Editor.Load("(High + Low) / 2");
            presets.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Enregistrer"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(LocalPattern(view, step.Id).Presets, p => p.Name == "Milieu");
            Assert.Empty(new PatternDefinitionStore(_root).LoadAll());   // The library is not touched.
            presets.Close();
            view.Undo();
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(LocalPattern(view, step.Id).Presets, p => p.Name == "Milieu");
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Patterns_OpensPriceActionStudiosLibrary_AndTheOpenedPatternBecomesTheStepsLocalPattern()
    {
        var store = new PatternDefinitionStore(_root);
        var saved = PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = "Enregistré" };
        saved = saved with { Sequence = saved.Sequence.Resize(2) };
        saved.Save(store);
        var (window, view) = Open();
        try
        {
            Assert.Equal("Patterns…", Find<Button>(view, "ScenarioPatternsButton").Content);
            StartWithAStep(view);
            var step = view.Current!.Steps[0];
            Guid draft = step.PatternId!.Value;
            Click(view, "ScenarioPatternsButton");
            var library = Assert.IsType<PatternLibraryWindow>(Assert.Single(window.OwnedWindows));
            Assert.Equal("Patterns enregistrés", library.Title);
            Assert.Contains(library.VisibleEntries, e => e.Definition.Name == "Enregistré");
            library.Close();
            Dispatcher.UIThread.RunJobs();

            // What « Ouvrir » returns: the step takes a local copy, the former draft pattern is dropped.
            view.OpenPatternInConstruction(PatternDocument.Load(store.LoadAll().Single()));
            var local = LocalPattern(view, step.Id);
            Assert.Equal("Enregistré", local.Name);
            Assert.Equal(2, local.Sequence.PreviousCandleCount);
            Assert.NotEqual(saved.Sequence.Id, local.Sequence.Id);
            Assert.False(view.Current!.IsLocalPattern(draft));
            Assert.Equal(saved.Sequence.Id, Assert.Single(store.LoadAll()).Id); // The saved pattern is unchanged.
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TheLocalPattern_IsEditedByPriceActionStudiosEditor_AndSavedIntoTheStepOnly()
    {
        var (window, view) = Open();
        try
        {
            StartWithAStep(view);
            var step = view.Current!.Steps[0];
            view.EditLocalPattern(step.Id);
            Dispatcher.UIThread.RunJobs();
            var editor = view.LocalPatternEditor!;
            Assert.True(editor.IsLocal);
            Assert.False(Find<Button>(editor, "PatternsButton").IsVisible);

            // A condition with ≈ and tolerance, written in the editor's own model, then « Enregistrer ».
            var edited = editor.CapturePattern();
            var n = edited.Sequence.Candles.Single().Id;
            var rule = PatternRule.Group([new(Guid.NewGuid(), new(n, new(PatternTermKind.Close), "≈", new(PatternTermKind.Open), 0.5m), [])]);
            editor.Test_Edit(edited with { Conditions = rule, Sequence = PatternDocument.Link(edited.Sequence, rule) });
            Click(editor, "SavePatternButton");
            var local = LocalPattern(view, step.Id);
            var comparison = Assert.Single(local.Conditions.Comparisons());
            Assert.Equal(("≈", 0.5m), (comparison.Operator, comparison.Tolerance));
            Assert.Equal(edited.Sequence.Id, local.Sequence.Id);
            Assert.True(view.IsDirty);
            Assert.Empty(new PatternDefinitionStore(_root).LoadAll());
            Assert.Contains("étape", Find<TextBlock>(editor, "PatternMessage").Text);
            Assert.Empty(view.Diagnostics);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void AConstruction_PublishesItsPatternAndAStrategyPreset_OnlyOnRequest_AndStaysIndependentOfThem()
    {
        var (window, view) = Open();
        try
        {
            var first = StartWithAStep(view);
            view.SetCandleDirection(first.Id, 0, CandleDirectionConstraint.Bullish);
            Find<TextBox>(view, "StrategyNameInput").Text = "Bougie verte";
            Dispatcher.UIThread.RunJobs();

            // Saving the construction publishes nothing (refonte §14): constructions and presets are separate files.
            Click(view, "SaveStrategyButton");
            var presets = new StrategyDefinitionStore(_root);
            Assert.Empty(presets.LoadAll());
            Assert.Empty(new PatternDefinitionStore(_root).LoadAll());
            Assert.Equal("Bougie verte", Assert.Single(presets.Constructions().LoadAll()).Name);

            // Scenario A: the step's pattern is published on request (step menu), as an independent copy.
            view.PublishLocalPattern(first.Id, "Bougie verte");
            var saved = Assert.Single(new PatternDefinitionStore(_root).LoadAll());
            Assert.Equal("Bougie verte", saved.Name);
            Assert.NotEqual(first.PatternId!.Value, saved.Id);
            string published = saved.Json;

            // Scenario J: the same construction continues as a strategy, published as a strategy preset on request.
            view.Test_Change(view.Current!.AddStep(StrategyStep.New("Suite") with { Validation = CloseAbove(1) }));
            Click(view, "PublishStrategyButton");
            var preset = Assert.Single(presets.LoadAll());
            Assert.Equal((view.Current!.Id, StrategyConstructionKind.Strategy, 2), (preset.Id, preset.Kind, preset.Steps.Length));
            Assert.Null(preset.Workspace);
            string strategyJson = JsonSerializer.Serialize(preset, StrategyDefinitionStore.Options);

            // Later changes of the construction, even saved, never change the presets silently.
            view.SetCandleDirection(first.Id, 0, CandleDirectionConstraint.Bearish);
            Click(view, "SaveStrategyButton");
            Assert.Equal(published, Assert.Single(new PatternDefinitionStore(_root).LoadAll()).Json);
            Assert.Equal(strategyJson, JsonSerializer.Serialize(Assert.Single(presets.LoadAll()), StrategyDefinitionStore.Options));

            // Publishing again is the explicit update of the same preset.
            Assert.Empty(view.PublishStrategy());
            Assert.Contains("mis à jour", view.Status);
            Assert.NotEqual(strategyJson, JsonSerializer.Serialize(Assert.Single(presets.LoadAll()), StrategyDefinitionStore.Options));

            // A construction that cannot run is still saved, never published as a strategy.
            view.Test_Change(view.Current!.AddStep(StrategyStep.New("Vide")));
            Assert.NotEmpty(view.PublishStrategy());
            Click(view, "SaveStrategyButton");
            Assert.Equal(3, Assert.Single(presets.Constructions().LoadAll()).Steps.Length);
            Assert.Equal(2, Assert.Single(presets.LoadAll()).Steps.Length);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PresetsMathematiques_AlwaysOpens_MakingASavedPatternLocal_OrStartingAConstruction()
    {
        // A step on a saved pattern: the window opens on a local copy, the library is not touched.
        var pattern = Bullish("Signal");
        var library = new PatternDefinitionStore(_root);
        pattern.Save(library);
        string original = Assert.Single(library.LoadAll()).Json;
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        new StrategyDefinitionStore(_root).Save(StrategyDocument.New("Enregistrée") with { Steps = [first] });
        var (window, view) = Open();
        try
        {
            Click(view, "ScenarioPresetsButton");
            Assert.IsType<PatternPresetWindow>(Assert.Single(window.OwnedWindows));
            var local = view.Current!.Steps[0].PatternId!.Value;
            Assert.NotEqual(pattern.Sequence.Id, local);
            Assert.True(view.Current.IsLocalPattern(local));
            Assert.Equal(original, new PatternDefinitionStore(_root).LoadAll().Single(e => e.Id == pattern.Sequence.Id).Json);
            view.Undo();                                                  // The copy is an ordinary, undoable change.
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(pattern.Sequence.Id, view.Current!.Steps[0].PatternId);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PresetsMathematiques_WithNoStrategy_StartsAConstructionAndOpens()
    {
        var (window, view) = Open();
        try
        {
            Assert.Null(view.Current);
            Click(view, "ScenarioPresetsButton");
            Assert.IsType<PatternPresetWindow>(Assert.Single(window.OwnedWindows));
            Assert.Equal(StrategyConstructionKind.Draft, view.Current!.Kind);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ASavedPatternStep_IsMadeLocal_ReferencesFollow_AndTheLibraryIsUnchanged()
    {
        var pattern = Bullish("Signal");
        var library = new PatternDefinitionStore(_root);
        pattern.Save(library);
        string original = Assert.Single(library.LoadAll()).Json;
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var high = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), new PatternTerm(High));
        var strategy = StrategyDocument.New("Prolongée") with { Steps = [first, When("Cassure", Cmp(P(High), ">", high))] };
        new StrategyDefinitionStore(_root).Save(strategy);
        var (window, view) = Open();
        try
        {
            view.MakePatternLocal(first.Id);
            var local = view.Current!.Steps[0].PatternId!.Value;
            Assert.NotEqual(pattern.Sequence.Id, local);
            Assert.True(view.Current.IsLocalPattern(local));
            var reference = view.Current.Steps[1].Validation.Comparisons().Single().Right.Occurrence!;
            Assert.Equal((first.Id, local), (reference.StepId, reference.PatternId));
            Assert.Empty(view.Diagnostics);
            Assert.True(Assert.Single(view.Scenario!.Links).Holds);

            view.ResizeLocalPattern(first.Id, 1);
            view.PublishLocalPattern(first.Id, "Signal prolongé");
            var entries = new PatternDefinitionStore(_root).LoadAll();
            Assert.Equal(original, entries.Single(e => e.Id == pattern.Sequence.Id).Json);
            var copy = entries.Single(e => e.Name == "Signal prolongé");
            Assert.NotEqual(local, copy.Id);                             // The step keeps its own local pattern.
            Assert.Equal(1, PatternDocument.Load(copy).Sequence.PreviousCandleCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TheFloatingBar_ChangesTheDirectionAndTheHistoricalCandlesOfTheClickedCandle()
    {
        var (window, view) = Open();
        try
        {
            StartWithAStep(view);
            var step = view.Current!.Steps[0];
            view.ScenarioChart.FitAll();
            Dispatcher.UIThread.RunJobs();
            var at = view.ScenarioChart.TranslatePoint(view.ScenarioChart.CandleCenter(step.Id, 0), window)!.Value;
            Tap(window, at);
            Assert.True(view.SelectionBar.IsVisible);
            // The direction is a segmented selector, the historical candles a numeric input, in the bar only.
            var menu = CandleMenu(window, view, step.Id, 0);
            Assert.DoesNotContain(menu, i => i.Header is Control || i.Header?.ToString()?.StartsWith("Conditions du pattern") == true);
            view.ScenarioChart.ContextMenu?.Close();
            PickBar(view, "Bearish");
            Assert.Equal(CandleDirectionConstraint.Bearish, LocalPattern(view, step.Id).Sequence.Candles.Single().Direction);
            Assert.True(BarInput<Button>(view, b => Equals(b.Content, "Bearish")).Classes.Contains("active"));

            var history = BarInput<NumericUpDown>(view, n => n.Name == "PreviousCandlesInput");
            Assert.Equal((0m, 0m), (history.Value!.Value, history.Minimum));
            history.Value = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, LocalPattern(view, step.Id).Sequence.PreviousCandleCount);
            Assert.Equal(2, view.Scenario!.Step(step.Id)!.Candles.Length);
            view.Undo();                                                   // Each input change is an ordinary undoable edit.
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, LocalPattern(view, step.Id).Sequence.PreviousCandleCount);
        }
        finally { window.Close(); }
    }

    private static void Tap(Window window, Point at)
    {
        window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
        window.MouseDown(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static T BarInput<T>(StrategyBuilderView view, Func<T, bool> match) where T : Control =>
        view.CandleBar.GetLogicalDescendants().OfType<T>().Single(match);

    private static void PickBar(StrategyBuilderView view, string option)
    {
        var button = BarInput<Button>(view, b => Equals(b.Content, option));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void TheFloatingBar_CanBeDragged_AndThePatternConditionsAreInTheChartMenu()
    {
        var (window, view) = Open();
        try
        {
            StartWithAStep(view);
            var step = view.Current!.Steps[0];
            view.ScenarioChart.FitAll();
            Dispatcher.UIThread.RunJobs();
            Tap(window, view.ScenarioChart.TranslatePoint(view.ScenarioChart.CandleCenter(step.Id, 0), window)!.Value);
            var bar = view.CandleBar;
            Assert.True(bar.IsVisible && view.SelectionBar.IsVisible);
            // The candle bar sits at the top of the chart, the selection bar at the bottom.
            Assert.True(bar.Bounds.Bottom < view.SelectionBar.Bounds.Top);
            var grip = BarInput<Border>(view, b => b.Name == "CandleBarGrip");
            var from = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window)!.Value;
            var before = bar.TranslatePoint(default, window)!.Value;
            window.MouseMove(from, Avalonia.Input.RawInputModifiers.None);
            window.MouseDown(from, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
            window.MouseMove(from + new Point(20, 60), Avalonia.Input.RawInputModifiers.LeftMouseButton);
            window.MouseUp(from + new Point(20, 60), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var moved = bar.TranslatePoint(default, window)!.Value - before;
            Assert.Equal(60, moved.Y, 1.0);

            var empty = new Point(view.ScenarioChart.Plot.Right - 5, view.ScenarioChart.Plot.Top + 5);
            var at = view.ScenarioChart.TranslatePoint(empty, window)!.Value;
            window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
            window.MouseDown(at, Avalonia.Input.MouseButton.Right, Avalonia.Input.RawInputModifiers.None);
            window.MouseUp(at, Avalonia.Input.MouseButton.Right, Avalonia.Input.RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var items = (view.ScenarioChart.ContextMenu?.ItemsSource as IEnumerable<object>)!.OfType<MenuItem>();
            Assert.Contains(items, i => i.Header?.ToString() == "Conditions du pattern (0)");
            view.ScenarioChart.ContextMenu?.Close();
        }
        finally { window.Close(); }
    }

    private static MenuItem[] CandleMenu(Window window, StrategyBuilderView view, Guid stepId, int barsAgo)
    {
        view.ScenarioChart.ContextMenu?.Close();
        view.ScenarioChart.FitAll();
        Dispatcher.UIThread.RunJobs();
        var at = view.ScenarioChart.TranslatePoint(view.ScenarioChart.CandleCenter(stepId, barsAgo), window)!.Value;
        window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
        window.MouseDown(at, Avalonia.Input.MouseButton.Right, Avalonia.Input.RawInputModifiers.None);
        window.MouseUp(at, Avalonia.Input.MouseButton.Right, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        return (view.ScenarioChart.ContextMenu?.ItemsSource as IEnumerable<object>)!.OfType<MenuItem>().ToArray();
    }

    /// <summary>An input placed in a context menu (refonte §18), by its name.</summary>
    private static T MenuInput<T>(IEnumerable<MenuItem> items, string name) where T : Control =>
        items.Select(i => i.Header).OfType<Control>().SelectMany(c => c.GetLogicalDescendants().Prepend(c)).OfType<T>().Single(c => c.Name == name);

    /// <summary>Clicks one option of a segmented selector of a context menu.</summary>
    private static void PickSegment(IEnumerable<MenuItem> items, string name, string option)
    {
        var button = MenuInput<Border>(items, name).GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, option));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Choose(MenuItem[] items, string header)
    {
        var item = items.Single(i => Equals(i.Header, header) || i.Header?.ToString()?.StartsWith(header, StringComparison.Ordinal) == true);
        Assert.True(item.IsEnabled, header);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window dialog, string label)
    {
        var button = dialog.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, label));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void ThePatternBuildersCandleMenu_WorksOnTheStrategyBuilderChart_WithTheSameWindows()
    {
        var (window, view) = Open();
        try
        {
            StartWithAStep(view);
            var step = view.Current!.Steps[0];

            // N: the number of previous candles is a numeric input of the menu (refonte §18), not a window any more.
            var items = CandleMenu(window, view, step.Id, 0);
            Assert.Contains(items, i => Equals(i.Header, "Paramètres"));
            Assert.Contains(items, i => Equals(i.Header, "Ajouter une comparaison…"));
            Assert.DoesNotContain(items, i => i.Header?.ToString()?.StartsWith("Ouvrir dans Price Action Studio") == true);
            Assert.DoesNotContain(items, i => Equals(i.Header, "Ajouter un filtre…"));
            Assert.DoesNotContain(items, i => Equals(i.Header, "Nombre de bougies précédentes…"));
            view.ScenarioChart.ContextMenu?.Close();
            BarInput<NumericUpDown>(view, n => n.Name == "PreviousCandlesInput").Value = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
            Assert.Equal(2, LocalPattern(view, step.Id).Sequence.PreviousCandleCount);
            Assert.Equal(3, view.Scenario!.Step(step.Id)!.Candles.Length);

            // N-1: « Paramètres » (Pattern Builder window) sets direction and prices.
            items = CandleMenu(window, view, step.Id, 1);
            Assert.Equal(2m, BarInput<NumericUpDown>(view, n => n.Name == "PreviousCandlesInput").Value);
            Choose(items, "Paramètres");
            var settings = Assert.IsType<CandlePreviewSettingsWindow>(Assert.Single(window.OwnedWindows));
            settings.Test_SetValues(CandleDirectionConstraint.Bearish, 60, 65, 40, 45);
            Press(settings, "Appliquer");
            var n1 = LocalPattern(view, step.Id).Sequence.Candles.Single(c => c.BarsAgo == 1);
            Assert.Equal((CandleDirectionConstraint.Bearish, 60m, 65m, 40m, 45m), (n1.Direction, n1.Open, n1.High, n1.Low, n1.Close));

            // N: « Ajouter une comparaison… » opens the Pattern Builder's rule window; ≈ with a tolerance is kept.
            items = CandleMenu(window, view, step.Id, 0);
            Choose(items, "Ajouter une comparaison…");
            var rules = Assert.IsType<PatternRuleWindow>(Assert.Single(window.OwnedWindows));
            T[] Find<T>() => rules.GetLogicalDescendants().OfType<T>().ToArray();
            Find<ComboBox>().Single(c => Equals(c.SelectedItem, ">")).SelectedItem = "≈";
            Find<NumericUpDown>()[1].Value = 0.25m;
            Press(rules, "Valider la comparaison");
            Press(rules, "Appliquer");
            var pattern = LocalPattern(view, step.Id);
            var comparison = Assert.Single(pattern.Conditions.Comparisons());
            Assert.Equal(("≈", 0.25m), (comparison.Operator, comparison.Tolerance));
            Assert.NotEmpty(pattern.Sequence.Candles.Single(c => c.BarsAgo == 0).FilterReferences!);
            Assert.DoesNotContain(CandleMenu(window, view, step.Id, 0), i => i.Header?.ToString()?.StartsWith("Conditions du pattern") == true);
            view.ScenarioChart.ContextMenu?.Close();

            // A candle read by a condition is kept, as in the Pattern Builder.
            Assert.Empty(new PatternDefinitionStore(_root).LoadAll());
            Assert.Empty(view.Diagnostics);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AStrategyPresetIsAddedToTheIndicators_AndManualOrDraggedStepsComplete_AStrategy()
    {
        var (window, view) = Open();
        var addedStrategies = new List<Guid>();
        view.AddStrategyIndicator = id => { addedStrategies.Add(id); return null; };
        try
        {
            StartWithAStep(view);
            Assert.NotNull(view.AddToIndicators());                        // Nothing published as a strategy preset yet.
            Find<TextBox>(view, "StrategyNameInput").Text = "Doji maison";
            Dispatcher.UIThread.RunJobs();

            // A step built by hand (candles) and a step with conditions only, then a strategy shown as an indicator.
            Click(view, "ScenarioAddCandleStepButton");
            var manual = view.Current!.Steps[1];
            Assert.True(view.Current.IsLocalPattern(manual.PatternId!.Value));
            view.SetCandleDirection(manual.Id, 0, CandleDirectionConstraint.Bullish);
            view.DuplicateStep(manual.Id);
            var copy = view.Current!.Steps[2];
            Assert.NotEqual(manual.PatternId, copy.PatternId);             // The copy owns its own local pattern.
            view.SetCandleDirection(copy.Id, 0, CandleDirectionConstraint.Bearish);
            Assert.Equal(CandleDirectionConstraint.Bullish, LocalPattern(view, manual.Id).Sequence.Candles[^1].Direction);
            int locals = view.Current.Locals.Length;
            view.Test_Change(view.Current.RemoveStep(copy.Id).WithoutUnusedLocalPatterns());
            Assert.Equal(locals - 1, view.Current!.Locals.Length);

            Assert.NotNull(view.AddToIndicators());                        // Not published yet.
            Assert.Empty(addedStrategies);
            Click(view, "PublishStrategyButton");
            Click(view, "AddToIndicatorsButton");
            Assert.Equal([view.Current!.Id], addedStrategies);
            Assert.True(view.IsDirty);                                     // Publishing does not save the construction.
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ANewConstruction_IsFramedOnItsCandle_EvenAfterAnotherStrategyWasShown()
    {
        // A strategy with steps far away (prices around 18 000, several steps) is shown first.
        var pattern = Bullish("Loin");
        var far = StrategyDocument.New("Loin") with
        {
            Steps = [.. Enumerable.Range(0, 6).Select(i => When($"S{i}", CloseAbove(18000 + i)))]
        };
        new StrategyDefinitionStore(_root).Save(far);
        var (window, view) = Open();
        try
        {
            var chart = view.ScenarioChart;
            Assert.Equal(far.Id, view.Current!.Id);
            chart.Test_SetCamera(StrategyScenario.Origin + 50L * 3_600_000_000_000, 18_500m);
            StartWithAStep(view);
            Dispatcher.UIThread.RunJobs();
            var candle = view.Scenario!.Step(view.Current!.Steps[0].Id)!.Candle(0)!;
            double x = chart.X(candle.OpenNanoseconds + candle.DurationNanoseconds / 2);
            double top = chart.Y(candle.Candle.High), bottom = chart.Y(candle.Candle.Low);
            Assert.True(chart.Plot.Contains(new Point(x, (top + bottom) / 2)), $"bougie N hors du graphique : x={x}, y={top}..{bottom}, zone={chart.Plot}");
            Assert.True(bottom - top > 10, "bougie N trop petite pour être vue");

            // Saving reloads the same construction: the user's camera is kept.
            chart.ZoomX(2);
            double before = chart.X(candle.OpenNanoseconds);
            Click(view, "SaveStrategyButton");
            Assert.Equal(before, chart.X(candle.OpenNanoseconds), 3);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TheNumberOfAModifiedCandle_ChangesColour()
    {
        var (window, view) = Open();
        try
        {
            StartWithAStep(view);
            var step = view.Current!.Steps[0];
            view.ResizeLocalPattern(step.Id, 2);
            StrategyScenarioCandle Candle(int barsAgo) => view.Scenario!.Step(step.Id)!.Candle(barsAgo)!;
            Assert.All(new[] { 0, 1, 2 }, k => Assert.Equal(ChartPalette.Text, StrategyScenarioChart.CandleLabelColor(Candle(k))));

            view.SetCandleDirection(step.Id, 0, CandleDirectionConstraint.Bullish);    // Direction (Pattern Builder).
            Assert.Equal(ChartPalette.ModifiedCandleLabel, StrategyScenarioChart.CandleLabelColor(Candle(0)));
            Assert.Equal(ChartPalette.Text, StrategyScenarioChart.CandleLabelColor(Candle(2)));
            Assert.Equal(ChartPalette.Text, StrategyScenarioChart.CandleLabelColor(Candle(1)));
        }
        finally { window.Close(); }
    }
}
