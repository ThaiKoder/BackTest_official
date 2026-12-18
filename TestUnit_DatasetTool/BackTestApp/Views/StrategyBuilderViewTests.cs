using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Views;
using MarketData.Core.PriceAction;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class StrategyBuilderViewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "strategy-view-" + Guid.NewGuid().ToString("N"));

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

    private (Window Window, StrategyBuilderView View) Open(PatternDefinitionStore? patterns = null)
    {
        var view = new StrategyBuilderView(new StrategyDefinitionStore(_root), patterns ?? new PatternDefinitionStore(_root));
        var window = new Window { Content = view, Width = 1400, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    /// <summary>Real drag of a step card above another one in the list.</summary>
    private static void DragCard(Window window, StrategyBuilderView view, string card, string above)
    {
        // The cards are those of the « Manuel » mode.
        view.SetMode(false);
        Dispatcher.UIThread.RunJobs();
        Point Middle(string name)
        {
            var border = Find<Border>(view, name);
            border.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            return border.TranslatePoint(new Point(border.Bounds.Width / 3, border.Bounds.Height / 2), window)!.Value;
        }
        var from = Middle(card);
        var to = Middle(above) - new Point(0, 20);
        from = Middle(card);
        window.MouseMove(from, Avalonia.Input.RawInputModifiers.None);
        window.MouseDown(from, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        window.MouseMove(new Point(from.X, (from.Y + to.Y) / 2), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, Avalonia.Input.RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void AddStepWithDefaultComparison(StrategyBuilderView view, string name)
    {
        Click(view, "AddStepButton");
        Find<TextBox>(view, "StepNameInput").Text = name;
        Click(view, "AddValidationComparisonButton");
        Click(view, "ApplyComparisonButton");
        Click(view, "ApplyStepButton");
    }

    [AvaloniaFact]
    public void CreatesEditsReordersSavesReloadsDuplicatesAndDeletesStrategies()
    {
        var (window, view) = Open();
        try
        {
            Assert.Null(view.Current);
            Click(view, "NewConstructionButton");
            Find<TextBox>(view, "StrategyNameInput").Text = "Ouverture";
            Assert.Contains(view.Diagnostics, d => d.Message.Contains("au moins une étape"));

            AddStepWithDefaultComparison(view, "Bougie haussière");
            AddStepWithDefaultComparison(view, "Confirmation");
            var strategy = view.Current!;
            Assert.Equal(["Bougie haussière", "Confirmation"], strategy.Steps.Select(s => s.Name));
            Assert.Equal("(Close(entrée) > Open(entrée))", strategy.Steps[0].Validation.Describe(_ => "?"));
            Assert.Empty(view.Diagnostics);
            Assert.True(view.IsDirty);
            Assert.NotNull(Find<Border>(view, "StepCard2"));

            DragCard(window, view, "StepCard2", "StepCard1");
            Assert.Equal(["Confirmation", "Bougie haussière"], view.Current!.Steps.Select(s => s.Name));
            Click(view, "SaveStrategyButton");
            Assert.False(view.IsDirty);
            Assert.Equal("Construction enregistrée.", view.Status);
        }
        finally { window.Close(); }

        // Loaded by a new view from the file.
        (window, view) = Open();
        try
        {
            var loaded = view.Current!;
            Assert.Equal("Ouverture", loaded.Name);
            Assert.Equal(["Confirmation", "Bougie haussière"], loaded.Steps.Select(s => s.Name));

            Click(view, "EditStep1");
            Find<TextBox>(view, "StepNameInput").Text = "Confirmation renommée";
            Click(view, "ApplyStepButton");
            Assert.Equal(loaded.Steps[0].Id, view.Current!.Steps[0].Id);
            Click(view, "RevertStrategyButton");
            Assert.Equal("Confirmation", view.Current!.Steps[0].Name);

            Click(view, "DuplicateStrategyButton");
            Assert.Equal("Ouverture (copie)", view.Current!.Name);
            Assert.NotEqual(loaded.Id, view.Current.Id);
            Click(view, "SaveStrategyButton");
            Assert.Equal(2, new StrategyDefinitionStore(_root).Constructions().LoadAll().Count);

            Click(view, "DeleteStep1");
            Assert.Single(view.Current!.Steps);
            Click(view, "RevertStrategyButton");
            Click(view, "DeleteStrategyButton");
            Assert.Equal(2, new StrategyDefinitionStore(_root).Constructions().LoadAll().Count);
            Click(view, "DeleteStrategyButton");
            Assert.Equal("Ouverture", Assert.Single(new StrategyDefinitionStore(_root).Constructions().LoadAll()).Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PatternSteps_UseTheSavedLibrary_AndBrokenReferencesAreReported()
    {
        var patterns = new PatternDefinitionStore(_root);
        var document = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var n = document.Sequence.Candles.Single().Id;
        var rule = PatternRule.Group([new(Guid.NewGuid(), new(n, new(Close), ">", new(PatternTermKind.Open)), [])]);
        document = document with
        {
            Name = "Haussière", Conditions = rule, Sequence = PatternDocument.Link(document.Sequence, rule),
            Rectangles = [new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, 0, 1,
                new(n, CandleCharacteristic.High), new(n, CandleCharacteristic.Low))]
        };
        document.Save(patterns);

        var (window, view) = Open(patterns);
        try
        {
            Click(view, "NewConstructionButton");
            Click(view, "AddStepButton");
            Find<ComboBox>(view, "StepPatternInput").SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Click(view, "ApplyStepButton");
            var step = Assert.Single(view.Current!.Steps);
            Assert.Equal(document.Sequence.Id, step.PatternId);
            Assert.Equal(StrategySignalKind.Event, step.Signal);
            Assert.Empty(view.Diagnostics);

            AddStepWithDefaultComparison(view, "Après");
            Assert.True(patterns.Delete(document.Sequence.Id));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(view.Diagnostics, d => d.StepId == step.Id && d.Message.Contains("introuvable"));
            Assert.Equal(document.Sequence.Id, view.Current!.Steps[0].PatternId);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PositionPlan_IsConfiguredValidatedAndRemoved()
    {
        var (window, view) = Open();
        try
        {
            Click(view, "NewConstructionButton");
            AddStepWithDefaultComparison(view, "Signal");
            Click(view, "EditPositionButton");
            Find<ComboBox>(view, "PositionDirectionInput").SelectedIndex = 1;
            Click(view, "ApplyPositionButton");
            var plan = view.Current!.Position!;
            Assert.Equal(StrategyDirection.Short, plan.Direction);
            Assert.Equal(StrategyEntryKind.MarketNextOpen, plan.Entry);
            Assert.Equal(2m, plan.RiskReward);
            Assert.Empty(view.Diagnostics);
            Assert.NotNull(Find<Border>(view, "PositionCard"));

            Click(view, "EditPositionButton");
            Find<NumericUpDown>(view, "PositionQuantityInput").Value = null;
            Click(view, "ApplyPositionButton");
            Assert.Contains("quantité", Find<TextBlock>(view, "PositionError").Text);
            Click(view, "CancelPositionButton");
            Assert.Equal(plan, view.Current!.Position);
            Click(view, "RemovePositionButton");
            Assert.Null(view.Current!.Position);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void RunJournal_ShowsStatisticsFiltersAndNavigatesToTheChart()
    {
        var (window, view) = Open();
        try
        {
            var bars = TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests.Closes(99, 99.5m, 101, 99, 101.5m, 99);
            long minute = TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests.Minute;
            int visible = 1;
            view.ReplaySource = () => new StrategyReplayInput(bars.Take(visible).ToArray(), minute);
            long? navigated = null;
            view.NavigateToTime = time => { navigated = time; return true; };
            int redraws = 0;
            view.SessionChanged += () => redraws++;

            Click(view, "NewConstructionButton");
            AddStepWithDefaultComparison(view, "Haussière");
            Click(view, "StartRunButton");
            visible = bars.Length;
            view.SyncReplay();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, view.Session!.Runner.Attempts.Count);
            Assert.StartsWith("2 tentative(s)", Find<TextBlock>(view, "StatisticsSummary").Text);

            var list = Find<ListBox>(view, "AttemptList");
            Assert.Equal(2, list.ItemCount);
            list.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, view.HighlightedAttempt);
            Click(view, "ShowAttemptOnChartButton");
            Assert.Equal(view.Session.Runner.Attempts[0].StartedAtNanoseconds, navigated);

            view.SetMarkerFilter(StrategyMarkerFilter.All & ~StrategyMarkerFilter.Completed);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, Find<ListBox>(view, "AttemptList").ItemCount);
            Assert.True(redraws >= 3);

            Click(view, "StopRunButton");
            Assert.NotNull(view.Results);
            Assert.NotNull(Find<Border>(view, "JournalCard"));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void FastBacktest_RunsOffTheUiThread_SavesItsResultsAndMatchesTheVisualRun()
    {
        var bars = TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests.Closes(99, 99.5m, 101, 99, 101.5m, 99);
        long minute = TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests.Minute;
        var (window, view) = Open();
        try
        {
            view.FastSource = () => new StrategyReplayInput(bars, minute);
            int visible = 1;
            view.ReplaySource = () => new StrategyReplayInput(bars.Take(visible).ToArray(), minute);
            Click(view, "NewConstructionButton");
            AddStepWithDefaultComparison(view, "Haussière");
            Click(view, "SaveStrategyButton");

            Click(view, "StartRunButton");
            visible = bars.Length;
            view.SyncReplay();
            Click(view, "StopRunButton");
            string visual = System.Text.Json.JsonSerializer.Serialize(view.SavedResult!.Attempts);
            Assert.Null(view.DisplayedRunner);

            var run = view.RunFast();
            Assert.True(view.IsFastRunning || run.IsCompleted);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!run.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(30)) Dispatcher.UIThread.RunJobs();
            Dispatcher.UIThread.RunJobs();
            Assert.True(run.IsCompletedSuccessfully);

            Assert.Contains("Backtest rapide terminé", view.Status);
            Assert.Contains("2 tentative(s) enregistrée(s)", view.Status);
            Assert.Equal(bars.Length, view.SavedResult!.Bars);
            Assert.Equal(visual, System.Text.Json.JsonSerializer.Serialize(view.SavedResult.Attempts));
            Assert.Equal(bars.Length, view.DisplayedRunner!.BarCount);
            Assert.Contains("Dernier backtest rapide", Find<TextBlock>(view, "FastStatus").Text);
            Assert.NotNull(Find<Border>(view, "JournalCard"));

            // A visual run replaces the fast-backtest markers.
            visible = 1;
            Click(view, "StartRunButton");
            Assert.Same(view.Session!.Runner, view.DisplayedRunner);
            Click(view, "StopRunButton");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void RunResultsAndDisplaySettings_ArePersistedAndOutdatedResultsAreReported()
    {
        var bars = TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests.Closes(99, 99.5m, 101, 99, 101.5m, 99);
        long minute = TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests.Minute;
        var (window, view) = Open();
        Guid id;
        try
        {
            int visible = 1;
            view.ReplaySource = () => new StrategyReplayInput(bars.Take(visible).ToArray(), minute);
            Click(view, "NewConstructionButton");
            AddStepWithDefaultComparison(view, "Haussière");
            Click(view, "SaveStrategyButton");
            id = view.Current!.Id;
            Click(view, "StartRunButton");
            visible = bars.Length;
            view.SyncReplay();
            Click(view, "StopRunButton");
            Assert.Contains("2 tentative(s) enregistrée(s)", view.Status);
            view.SetMarkerFilter(StrategyMarkerFilter.Invalid);
            Assert.False(view.IsDirty);
        }
        finally { window.Close(); }

        (window, view) = Open();
        try
        {
            Assert.Equal(id, view.Current!.Id);
            Assert.Equal(StrategyMarkerFilter.Invalid, view.MarkerFilter);
            Assert.Equal(2, view.SavedResult!.Attempts.Length);
            Assert.NotNull(Find<Border>(view, "JournalCard"));
            Assert.DoesNotContain(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains("modifiée depuis") == true);

            Find<TextBox>(view, "StrategyNameInput").Text = "Renommée";
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains("modifiée depuis") == true);

            Click(view, "DeleteStrategyButton");
            Click(view, "DeleteStrategyButton");
            Assert.Null(new StrategyResultStore(Path.Combine(_root, "Strategies")).Load(id));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void InvalidComparisons_AreRefusedWithAnExplicitMessage()
    {
        var (window, view) = Open();
        try
        {
            Click(view, "NewConstructionButton");
            Click(view, "AddStepButton");
            Click(view, "AddValidationComparisonButton");
            // Left: a price; right: switch to a time of day without zone → refused.
            var kinds = view.GetLogicalDescendants().OfType<ComboBox>()
                .Where(c => c.ItemsSource is System.Collections.IEnumerable items &&
                    items.Cast<object>().Any(i => i.ToString() == "Heure fixe")).ToArray();
            kinds[^1].SelectedItem = kinds[^1].ItemsSource!.Cast<object>().First(i => i.ToString() == "Heure fixe");
            Dispatcher.UIThread.RunJobs();
            Click(view, "ApplyComparisonButton");
            Assert.False(string.IsNullOrEmpty(Find<TextBlock>(view, "ComparisonError").Text));
            Click(view, "CancelComparisonButton");
            Click(view, "CancelStepButton");
            Assert.Empty(view.Current!.Steps);
        }
        finally { window.Close(); }
    }
}
