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
/// Common construction in the Strategy Builder (§14–18, scenarios A, H and J): a draft started like a pattern, its
/// local pattern edited on the scenario chart and in Price Action Studio's editor, then defined as a pattern or a
/// strategy without starting again and without overwriting what is already saved.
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
            Click(view, "NewConstructionButton");
            var construction = view.Current!;
            Assert.Equal(StrategyConstructionKind.Draft, construction.Kind);
            var step = Assert.Single(construction.Steps);
            var pattern = LocalPattern(view, step.Id);
            var n = Assert.Single(pattern.Sequence.Candles);
            Assert.Equal(CandleDirectionConstraint.Both, n.Direction);
            Assert.Empty(view.Diagnostics);
            Assert.Null(construction.Position);                       // No trigger, no position required (§28).
            Assert.Single(view.Scenario!.Step(step.Id)!.Candles);
            Assert.Contains("non classée", Find<TextBlock>(view, "ConstructionKind").Text);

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
            Click(view, "NewConstructionButton");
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
            Click(view, "NewConstructionButton");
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
            Click(view, "NewConstructionButton");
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
            Click(view, "NewConstructionButton");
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
    public void AConstruction_IsDefinedAsAPattern_ThenProlongedIntoAStrategy_WithoutOverwritingThePattern()
    {
        var (window, view) = Open();
        try
        {
            Click(view, "NewConstructionButton");
            var first = view.Current!.Steps[0];
            view.SetCandleDirection(first.Id, 0, CandleDirectionConstraint.Bullish);
            Find<TextBox>(view, "StrategyNameInput").Text = "Bougie verte";
            Dispatcher.UIThread.RunJobs();

            // Scenario A: defined as a pattern, published in the library, usable as an indicator.
            Click(view, "DefineAsPatternButton");
            Assert.Equal(StrategyConstructionKind.Pattern, view.Current!.Kind);
            var store = new PatternDefinitionStore(_root);
            var saved = Assert.Single(store.LoadAll());
            Assert.Equal(("Bougie verte", first.PatternId!.Value), (saved.Name, saved.Id));
            Assert.Contains(store.Catalog(out _), entry => entry.Id == saved.Id);
            string published = saved.Json;

            // A second step makes it incompatible with a pattern: what prevents it is listed, nothing is removed.
            view.Test_Change(view.Current.AddStep(StrategyStep.New("Suite")));
            var problems = view.DefineAsPattern();
            Assert.Contains(problems, p => p.Contains("une seule étape"));
            Assert.Equal(2, view.Current!.Steps.Length);

            // Scenario J: the same construction continues as a strategy; the published pattern stays as it was.
            var second = view.Current.Steps[1];
            view.Test_Change(view.Current.ReplaceStep(second with { Validation = CloseAbove(1) }));
            Assert.Empty(view.DefineAsStrategy());
            Assert.Equal(StrategyConstructionKind.Strategy, view.Current!.Kind);
            Guid local = view.Current.Steps[0].PatternId!.Value;
            Assert.NotEqual(saved.Id, local);
            Assert.True(view.Current.IsLocalPattern(local));
            Assert.Single(view.Current.Locals);
            view.SetCandleDirection(first.Id, 0, CandleDirectionConstraint.Bearish);
            Click(view, "SaveStrategyButton");
            Assert.Equal(published, Assert.Single(new PatternDefinitionStore(_root).LoadAll()).Json);
            var reloaded = Assert.Single(new StrategyDefinitionStore(_root).LoadAll());
            Assert.Equal(StrategyConstructionKind.Strategy, reloaded.Construction);
            Assert.False(Find<Button>(view, "DefineAsStrategyButton").IsVisible);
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
    public void TheCandleMenuOfALocalPattern_ChangesItsDirectionAndItsHistoricalCandles()
    {
        var (window, view) = Open();
        try
        {
            Click(view, "NewConstructionButton");
            var step = view.Current!.Steps[0];
            view.ScenarioChart.FitAll();
            Dispatcher.UIThread.RunJobs();
            var at = view.ScenarioChart.TranslatePoint(view.ScenarioChart.CandleCenter(step.Id, 0), window)!.Value;
            window.MouseMove(at, Avalonia.Input.RawInputModifiers.None);
            window.MouseDown(at, Avalonia.Input.MouseButton.Right, Avalonia.Input.RawInputModifiers.None);
            window.MouseUp(at, Avalonia.Input.MouseButton.Right, Avalonia.Input.RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var items = (view.ScenarioChart.ContextMenu?.ItemsSource as IEnumerable<object>)!.OfType<MenuItem>().ToArray();
            var direction = items.Single(i => i.Header?.ToString()?.StartsWith("Direction") == true);
            var bearish = direction.ItemsSource!.OfType<MenuItem>().Single(i => i.Header?.ToString()?.Contains("Bearish") == true);
            bearish.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, bearish));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(CandleDirectionConstraint.Bearish, LocalPattern(view, step.Id).Sequence.Candles.Single().Direction);

            var add = items.Single(i => i.Header?.ToString() == "Ajouter une bougie historique au pattern");
            add.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, add));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, LocalPattern(view, step.Id).Sequence.PreviousCandleCount);
            Assert.Equal(2, view.Scenario!.Step(step.Id)!.Candles.Length);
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
            Click(view, "NewConstructionButton");
            var step = view.Current!.Steps[0];

            // N: « Nombre de bougies précédentes… » (Pattern Builder window).
            var items = CandleMenu(window, view, step.Id, 0);
            Assert.Contains(items, i => Equals(i.Header, "Paramètres"));
            Assert.Contains(items, i => Equals(i.Header, "Ajouter une comparaison…"));
            Assert.DoesNotContain(items, i => Equals(i.Header, "Ajouter un filtre…"));
            Choose(items, "Nombre de bougies précédentes…");
            var count = Assert.IsType<PreviousCandleCountWindow>(Assert.Single(window.OwnedWindows));
            count.Test_SetValue(2);
            Press(count, "Appliquer");
            Assert.Equal(2, LocalPattern(view, step.Id).Sequence.PreviousCandleCount);
            Assert.Equal(3, view.Scenario!.Step(step.Id)!.Candles.Length);

            // N-1: « Nombre de bougies précédentes… » only on N, as in the Pattern Builder; « Paramètres » sets direction and prices.
            items = CandleMenu(window, view, step.Id, 1);
            Assert.DoesNotContain(items, i => Equals(i.Header, "Nombre de bougies précédentes…"));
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
            Assert.Contains("Conditions du pattern (1)", CandleMenu(window, view, step.Id, 0).Select(i => i.Header?.ToString()));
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
    public void APatternOrAStrategyIsAddedToTheIndicators_AndManualOrDraggedStepsComplete_AStrategy()
    {
        var (window, view) = Open();
        var addedPatterns = new List<Guid>();
        var addedStrategies = new List<Guid>();
        view.AddPatternIndicator = id => { addedPatterns.Add(id); return null; };
        view.AddStrategyIndicator = id => { addedStrategies.Add(id); return null; };
        try
        {
            Click(view, "NewConstructionButton");
            Assert.False(Find<Button>(view, "AddToIndicatorsButton").IsVisible);
            Assert.NotNull(view.AddToIndicators());                        // A draft is neither a pattern nor a strategy.
            Find<TextBox>(view, "StrategyNameInput").Text = "Doji maison";
            Dispatcher.UIThread.RunJobs();
            Click(view, "DefineAsPatternButton");
            Click(view, "AddToIndicatorsButton");
            Assert.Equal([view.Current!.Steps[0].PatternId!.Value], addedPatterns);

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

            Assert.Empty(view.DefineAsStrategy());
            Assert.NotNull(view.AddToIndicators());                        // Not saved yet.
            Click(view, "SaveStrategyButton");
            Click(view, "AddToIndicatorsButton");
            Assert.Equal([view.Current!.Id], addedStrategies);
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
            Click(view, "NewConstructionButton");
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
            Click(view, "NewConstructionButton");
            var step = view.Current!.Steps[0];
            view.ResizeLocalPattern(step.Id, 2);
            StrategyScenarioCandle Candle(int barsAgo) => view.Scenario!.Step(step.Id)!.Candle(barsAgo)!;
            Assert.All(new[] { 0, 1, 2 }, k => Assert.Equal(ChartPalette.Text, StrategyScenarioChart.CandleLabelColor(Candle(k))));

            view.SetCandleDirection(step.Id, 0, CandleDirectionConstraint.Bullish);    // Direction (Pattern Builder).
            Assert.Equal(ChartPalette.ModifiedCandleLabel, StrategyScenarioChart.CandleLabelColor(Candle(0)));
            Assert.Equal(ChartPalette.Text, StrategyScenarioChart.CandleLabelColor(Candle(2)));

            // A retouch on the chart marks the candle too; « Réinitialiser l'aperçu » removes the mark.
            view.Test_RetouchCandle(step.Id, new StrategyCandleEdit(1, DeltaY: 5));
            Assert.Equal(ChartPalette.ModifiedCandleLabel, StrategyScenarioChart.CandleLabelColor(Candle(1)));
            Assert.Equal(ChartPalette.Text, StrategyScenarioChart.CandleLabelColor(Candle(2)));
            Click(view, "ScenarioResetButton");
            Assert.Equal(ChartPalette.Text, StrategyScenarioChart.CandleLabelColor(Candle(1)));
            Assert.Equal(ChartPalette.ModifiedCandleLabel, StrategyScenarioChart.CandleLabelColor(Candle(0))); // Definition kept.
        }
        finally { window.Close(); }
    }
}
