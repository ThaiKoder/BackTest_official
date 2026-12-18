using Avalonia.Controls;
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
            // The object just added is selected, ready for the next command.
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
}
