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
using BacktestApp.Windowing;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;

namespace DatasetToolTest.BackTestApp.Views;

/// <summary>
/// The minimalist shell of the Strategy Builder: its own window, one top bar, the Graphique / Manuel modes
/// on the same strategy, temporary editors, the anomaly indicator, the selector search and the menus.
/// </summary>
public sealed class StrategyBuilderWindowTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "strategy-window-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static IEnumerable<ILogical> All(StrategyBuilderView view) =>
        view.GetLogicalDescendants().Concat(view.TopBar.GetLogicalDescendants()).Distinct();

    private static T Find<T>(StrategyBuilderView view, string name) where T : Control =>
        All(view).OfType<T>().Single(c => c.Name == name);

    private static void Click(StrategyBuilderView view, string name)
    {
        var button = Find<Button>(view, name);
        Assert.True(button.IsEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Dispatcher.UIThread.RunJobs();
    }

    private StrategyBuilderView NewView(StrategyDocument? strategy = null)
    {
        if (strategy != null) new StrategyDefinitionStore(_root).Save(strategy);
        return new StrategyBuilderView(new StrategyDefinitionStore(_root), new PatternDefinitionStore(_root));
    }

    private (Window Window, StrategyBuilderView View) Open(StrategyDocument? strategy = null)
    {
        var view = NewView(strategy);
        var window = new Window { Content = view, Width = 1600, Height = 1000 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    [AvaloniaFact]
    public void TheWindowIsUnique_TakesTheTopBarInItsTitleBar_AndAReopeningKeepsTheWorkInProgress()
    {
        var host = new Window { Width = 800, Height = 600 };
        host.Show();
        var view = NewView();
        try
        {
            PopupHandle OpenBuilder() => WindowManager.OpenOrActivate(host, nameof(StrategyBuilderWindow), () => new StrategyBuilderWindow(view));
            var first = OpenBuilder();
            Dispatcher.UIThread.RunJobs();
            var window = Assert.IsType<StrategyBuilderWindow>(first.Window);
            Assert.Same(view, window.Content);
            Assert.Same(view.TopBar, window.TitleBarContent);
            Assert.True(window.ShowMinimizeButton);
            Assert.True(window.CanResize);
            Assert.False(Find<Border>(view, "StrategyTopBar").IsVisible); // One bar only: the title bar.

            // A second opening activates the same window.
            Assert.Same(first, OpenBuilder());
            Assert.Single(WindowManager.GetChildren(host).OfType<StrategyBuilderWindow>());

            // Unsaved work, the mode and the editor survive a closing.
            Click(view, "NewConstructionButton");
            Click(view, "AddStepButton");
            Assert.True(view.IsEditorOpen);
            view.SetMode(false);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Null(window.Content);
            Assert.True(Find<Border>(view, "StrategyTopBar").IsVisible);
            Assert.Same(view.TopBar, Find<Border>(view, "StrategyTopBar").Child);

            var again = OpenBuilder();
            Dispatcher.UIThread.RunJobs();
            Assert.NotSame(window, again.Window);
            Assert.Same(view, again.Window.Content);
            Assert.True(view.IsDirty);
            Assert.True(view.IsEditorOpen);
            Assert.False(view.IsGraphMode);
            Click(view, "CancelStepButton");
            Assert.False(view.IsEditorOpen);
            again.Close();
            Dispatcher.UIThread.RunJobs();
        }
        finally { host.Close(); }
    }

    [AvaloniaFact]
    public void EachOpeningStartsOnANewConstruction_UnmodifiedUntilTheUserEditsIt()
    {
        var host = new Window { Width = 800, Height = 600 };
        host.Show();
        var view = NewView();
        try
        {
            PopupHandle OpenBuilder() => WindowManager.OpenOrActivate(host, nameof(StrategyBuilderWindow), () => new StrategyBuilderWindow(view));
            var first = OpenBuilder();
            Dispatcher.UIThread.RunJobs();
            var opened = view.Current!;
            Assert.Equal("Nouvelle construction", opened.Name);
            Assert.False(view.IsDirty);

            first.Close();
            Dispatcher.UIThread.RunJobs();
            var again = OpenBuilder();
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(opened.Id, view.Current!.Id);
            Assert.False(view.IsDirty);
            view.Undo(); // Nothing to go back to: the previous opening is not part of this history.
            Assert.Equal("Nouvelle construction", view.Current!.Name);
            Assert.False(view.IsDirty);
            again.Close();
            Dispatcher.UIThread.RunJobs();
        }
        finally { host.Close(); }
    }

    [AvaloniaFact]
    public void GraphiqueAndManuel_ShowTheSameStrategy_SelectionAndHistory()
    {
        var strategy = StrategyDocument.New("Modes") with { Steps = [When("A", CloseAbove(1)), When("B", CloseAbove(1))] };
        var (window, view) = Open(strategy);
        try
        {
            var chart = view.ScenarioChart;
            var cards = Find<ScrollViewer>(view, "ManualView");
            // Graphique by default: the chart has the surface, no list, no editor, no journal.
            Assert.True(view.IsGraphMode);
            Assert.True(chart.IsEffectivelyVisible);
            Assert.False(cards.IsVisible);
            Assert.False(view.IsEditorOpen);
            Assert.False(view.IsJournalOpen);
            Assert.True(chart.Bounds.Width > window.Width * 0.9, $"chart width {chart.Bounds.Width}");

            Click(view, "ManualModeButton");
            Assert.False(view.IsGraphMode);
            Assert.True(cards.IsVisible);
            Assert.False(chart.IsEffectivelyVisible);

            // A step added in Manuel is drawn by the chart; the undo history is shared.
            var b = strategy.Steps[1].Id;
            Click(view, "DuplicateStep2");
            Assert.Equal(3, view.Current!.Steps.Length);
            Assert.Equal(3, view.Scenario!.Steps.Length);
            Click(view, "GraphModeButton");
            Assert.True(view.IsGraphMode);
            Assert.Equal(view.Current.Steps[2].Id, view.SelectedStepId);
            Click(view, "ScenarioUndoButton");
            Assert.Equal(2, view.Current!.Steps.Length);
            Assert.Equal(2, view.Scenario!.Steps.Length);

            // Progressive disclosure: details on demand, the essentials always.
            Click(view, "ManualModeButton");
            var card = Find<Border>(view, "StepCard2");
            var details = card.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text?.StartsWith("Délai :") == true);
            Assert.False(details.IsEffectivelyVisible);
            Click(view, "ExpandStep2");
            Assert.True(details.IsEffectivelyVisible);
            Assert.Contains(card.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("Validation :") == true && t.IsEffectivelyVisible);
            Assert.Equal(b, view.Current.Steps[1].Id);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void EditorsOpenInATemporaryPanel_BesideTheChart_AndGiveTheSurfaceBack()
    {
        var (window, view) = Open(StrategyDocument.New("Éditeurs") with { Steps = [When("A", CloseAbove(1))] });
        try
        {
            var chart = view.ScenarioChart;
            double full = chart.Bounds.Width;
            Click(view, "EditStep1");
            Assert.True(view.IsEditorOpen);
            Assert.True(view.IsGraphMode);
            Assert.True(chart.IsEffectivelyVisible); // Characteristics stay pickable on the chart while editing.
            Assert.True(chart.Bounds.Width < full);
            Assert.Equal("Modifier l'étape · A", Find<TextBlock>(view, "EditorTitle").Text);

            Click(view, "CancelStepButton");
            Assert.False(view.IsEditorOpen);

            // The comparison editor replaces the step editor in the same panel; « × » goes back to the step.
            Click(view, "AddStepButton");
            Assert.Equal("Nouvelle étape", Find<TextBlock>(view, "EditorTitle").Text);
            Click(view, "AddValidationComparisonButton");
            Assert.Equal("Comparaison de validation", Find<TextBlock>(view, "EditorTitle").Text);
            Click(view, "CloseEditorButton");
            Assert.Equal("Nouvelle étape", Find<TextBlock>(view, "EditorTitle").Text);

            // While a step is edited, no other edit replaces it silently.
            Click(view, "EditPositionButton");
            Assert.Contains("Terminez ou annulez", view.Status);
            Assert.Equal("Nouvelle étape", Find<TextBlock>(view, "EditorTitle").Text);

            // Escape cancels the editor; the chart takes the whole width again.
            view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = view });
            Dispatcher.UIThread.RunJobs();
            Assert.False(view.IsEditorOpen);
            Assert.Equal(full, chart.Bounds.Width, 1);

            Click(view, "ScenarioTriggerButton");
            Assert.Equal("Position", Find<TextBlock>(view, "EditorTitle").Text);
            Click(view, "CancelPositionButton");
            Assert.False(view.IsEditorOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TheAnomalyIndicator_CountsAndLocatesProblems_WithoutCorrectingThem()
    {
        var (window, view) = Open();
        try
        {
            Click(view, "NewConstructionButton");
            // An empty strategy cannot run: its anomaly is counted, and running stays blocked.
            Assert.Equal(view.Diagnostics.Count, view.AnomalyCount);
            Assert.True(view.AnomalyCount > 0);
            Assert.False(Find<Button>(view, "StartRunButton").IsEnabled);
            Assert.Contains(Find<StackPanel>(view, "AnomalyList").GetLogicalDescendants().OfType<TextBlock>(),
                t => t.Text == "⚠ " + view.Diagnostics[0].Message);

            Click(view, "AddStepButton");
            Click(view, "AddValidationComparisonButton");
            Click(view, "ApplyComparisonButton");
            Click(view, "ApplyStepButton");
            Assert.Equal(0, view.AnomalyCount);
            Assert.True(Find<Button>(view, "StartRunButton").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TheSelector_SearchesTheLibrary_AndKeepsUnsavedWork()
    {
        var store = new StrategyDefinitionStore(_root);
        foreach (var name in new[] { "Rejet FVG", "Cassure", "Rejet de range" }) store.Save(StrategyDocument.New(name));
        var (window, view) = Open();
        try
        {
            var list = Find<ListBox>(view, "StrategyList");
            Assert.Equal(3, list.ItemCount);
            Find<TextBox>(view, "StrategySearchInput").Text = "rejet";
            Dispatcher.UIThread.RunJobs();
            // The current entry stays listed so that the selection never jumps.
            var shown = list.Items.Cast<object>().Select(o => o.ToString()).ToArray();
            Assert.Contains("Rejet FVG", shown);
            Assert.Contains("Rejet de range", shown);
            Assert.DoesNotContain(shown, s => s != view.Current!.Name && s == "Cassure");

            // Unsaved changes block a change of strategy, with the reason shown in the selector.
            string saved = view.Current!.Name;
            Find<TextBox>(view, "StrategyNameInput").Text = "Renommée";
            Dispatcher.UIThread.RunJobs();
            Assert.True(view.IsDirty);
            Assert.True(Find<TextBlock>(view, "DirtyIndicator").IsVisible);
            var other = list.Items.Cast<object>().First(o => o.ToString() != saved);
            Guid before = view.Current!.Id;
            list.SelectedItem = other;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before, view.Current!.Id);
            Assert.Contains("Enregistrez ou annulez", view.Status);
            Assert.Equal("Renommée", Find<TextBlock>(view, "StrategySelectorName").Text);
            // The selector asks instead of refusing silently; « Annuler » keeps the work, discarding changes strategy.
            Assert.True(Find<StackPanel>(view, "UnsavedGuard").IsVisible);
            Click(view, "GuardCancelButton");
            Assert.False(Find<StackPanel>(view, "UnsavedGuard").IsVisible);
            Assert.Equal("Renommée", view.Current!.Name);
            list.SelectedItem = other;
            Dispatcher.UIThread.RunJobs();
            Click(view, "GuardDiscardButton");
            Assert.NotEqual(before, view.Current!.Id);
            Assert.False(view.IsDirty);
            Assert.Contains(store.LoadAll(), s => s.Id == before && s.Name == saved);   // The discarded rename is not written.
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NewConstruction_WorksAfterAnUnsavedOne_BySavingOrDiscardingIt()
    {
        var (window, view) = Open();
        try
        {
            // « Nouvelle construction » is the only way to start (refonte §6): no « Nouvelle stratégie » any more.
            Assert.DoesNotContain(view.GetLogicalDescendants().OfType<Button>(), b => b.Name == "NewStrategyButton");
            Click(view, "NewConstructionButton");
            Guid construction = view.Current!.Id;
            Assert.True(view.IsDirty);
            Click(view, "NewConstructionButton");
            Assert.Equal(construction, view.Current!.Id);                            // Nothing is lost silently…
            Assert.True(Find<StackPanel>(view, "UnsavedGuard").IsVisible);          // …and the choice is offered.
            Click(view, "GuardDiscardButton");
            Assert.NotEqual(construction, view.Current!.Id);
            Assert.Equal("Nouvelle construction", view.Current!.Name);
            Assert.False(Find<StackPanel>(view, "UnsavedGuard").IsVisible);

            // « Enregistrer puis continuer » saves the construction, then starts the next one.
            Guid saved = view.Current!.Id;
            Click(view, "NewConstructionButton");
            Assert.Equal(saved, view.Current!.Id);
            Click(view, "GuardSaveButton");
            Assert.Contains(new StrategyDefinitionStore(_root).Constructions().LoadAll(), s => s.Id == saved);
            Assert.Empty(new StrategyDefinitionStore(_root).LoadAll());              // No strategy preset is written.
            Assert.Equal(StrategyConstructionKind.Draft, view.Current!.Kind);
            Assert.NotEqual(saved, view.Current!.Id);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ToolbarCommandsOnTheSelectedStep_AreDisabledWithAReason_UntilTheyApply()
    {
        var (window, view) = Open();
        try
        {
            Click(view, "NewConstructionButton");
            Assert.NotEmpty(view.DeleteSelection());
            view.SelectElement(Assert.Single(view.Current!.Space.ObjectList), false);
            var history = Find<Button>(view, "ToolAddHistoryCandleButton");
            Assert.True(history.IsEnabled);                               // The selected free object is a target too.
            Assert.Empty(view.DeleteSelection());
            Assert.False(history.IsEnabled);
            Assert.NotNull(ToolTip.GetTip(history));
            Assert.False(Find<Button>(view, "ToolRemovePositionButton").IsEnabled);

            Click(view, "ScenarioAddCandleStepButton");
            Assert.True(history.IsEnabled);
            Assert.True(Find<Button>(view, "ToolEditLocalPatternButton").IsEnabled);
            Assert.False(Find<Button>(view, "ToolMakeLocalPatternButton").IsEnabled);
            Click(view, "ToolAddHistoryCandleButton");
            var local = view.Current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[view.Current.Steps[0].PatternId!.Value];
            Assert.Equal(1, local.Sequence.PreviousCandleCount);

            // The comparison mode is a toggle of the toolbar.
            var compare = Find<Avalonia.Controls.Primitives.ToggleButton>(view, "ScenarioCompareButton");
            compare.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.StartsWith("Comparaison :", view.Message);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TheJournal_IsAPanelOnDemand()
    {
        var (window, view) = Open(StrategyDocument.New("Journal") with { Steps = [When("A", CloseAbove(1))] });
        try
        {
            Assert.False(view.IsJournalOpen);
            Click(view, "JournalToggleButton");
            Assert.True(view.IsJournalOpen);
            Assert.Contains(Find<Decorator>(view, "JournalHost").GetLogicalDescendants().OfType<TextBlock>(),
                t => t.Text?.StartsWith("Aucun résultat") == true);
            Click(view, "CloseJournalButton");
            Assert.False(view.IsJournalOpen);
        }
        finally { window.Close(); }
    }
}
