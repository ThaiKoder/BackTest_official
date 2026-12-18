using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Views;

namespace DatasetToolTest.BackTestApp.Views;

/// <summary>Timeframe selectors of the Strategy Builder: steps, trigger patterns and sources (phases 7 to 9).</summary>
public sealed class StrategyTimeframeEditorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "strategy-timeframes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static IEnumerable<T> All<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Where(c => c.Name == name);

    private static void Click(Control root, string name)
    {
        var button = All<Button>(root, name).Single();
        Assert.True(button.IsEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Dispatcher.UIThread.RunJobs();
    }

    private (Window Window, StrategyBuilderView View) Open(int baseSeconds = 60, int chartSeconds = 300)
    {
        var view = new StrategyBuilderView(new StrategyDefinitionStore(_root), new PatternDefinitionStore(_root))
        {
            TimeframeSource = () => new StrategyTimeframes(baseSeconds, chartSeconds)
        };
        var window = new Window { Content = view, Width = 1400, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    [AvaloniaFact]
    public void StepAndSourceTimeframes_AreChosenInTheEditors_AndShownOnTheCard()
    {
        var (window, view) = Open();
        try
        {
            Click(view, "NewConstructionButton");
            Click(view, "AddStepButton");
            var step = All<ComboBox>(view, "StepTimeframeInput").Single();
            var labels = TimeframeSelector.Labels(step);
            Assert.Equal("Graphique actuel (M5)", labels[0]);
            Assert.Contains("S30 — indisponible", labels);
            Assert.Contains("W1 — indisponible", labels);
            Assert.Contains("M15", labels);
            Assert.False(TimeframeSelector.Select(step, 30));
            Assert.True(TimeframeSelector.Select(step, 900));

            Click(view, "AddValidationComparisonButton");
            var sources = All<ComboBox>(view, "TermTimeframeInput").ToArray();
            Assert.Equal(2, sources.Length);
            Assert.Equal("Timeframe de l'étape", TimeframeSelector.Labels(sources[0])[0]);
            Assert.True(TimeframeSelector.Select(sources[0], 3600));
            Click(view, "ApplyComparisonButton");
            Click(view, "ApplyStepButton");

            var saved = Assert.Single(view.Current!.Steps);
            Assert.Equal(900, saved.Timeframe);
            var comparison = saved.Validation.Comparisons().Single();
            Assert.Equal(3600, comparison.Left.Timeframe);
            Assert.Null(comparison.Right.Timeframe);
            Assert.Empty(view.Diagnostics);
            var card = All<Border>(view, "StepCard1").Single();
            Assert.Contains(card.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Timeframe de l'étape : M15");
            Assert.Contains(card.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.Contains("[H1]") == true);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void UnavailableSavedTimeframe_StaysSelectedAndIsDiagnosed()
    {
        var (window, view) = Open(baseSeconds: 60, chartSeconds: 60);
        try
        {
            Click(view, "NewConstructionButton");
            Click(view, "AddStepButton");
            Click(view, "AddValidationComparisonButton");
            Click(view, "ApplyComparisonButton");
            TimeframeSelector.Select(All<ComboBox>(view, "StepTimeframeInput").Single(), 300);
            Click(view, "ApplyStepButton");
            Assert.Empty(view.Diagnostics);

            // The same strategy opened on a dataset whose base is M10: M5 cannot be built.
            view.TimeframeSource = () => new StrategyTimeframes(600, 600);
            var problem = Assert.Single(view.Diagnostics);
            Assert.Contains("Timeframe de l'étape M5 indisponible", problem.Message);
            Click(view, "EditStep1");
            var step = All<ComboBox>(view, "StepTimeframeInput").Single();
            Assert.Equal(300, TimeframeSelector.Value(step));
            Assert.Equal("M5 — indisponible", (step.SelectedItem as ComboBoxItem)?.Content);
            Assert.Equal("Graphique actuel (M10)", TimeframeSelector.Labels(step)[0]);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PatternTimeframe_IsOfferedOnlyForAPatternStep()
    {
        var patterns = new PatternDefinitionStore(_root);
        var pattern = TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests.Bullish();
        pattern.Save(patterns);
        var view = new StrategyBuilderView(new StrategyDefinitionStore(_root), patterns)
        {
            TimeframeSource = () => new StrategyTimeframes(60, 60)
        };
        var window = new Window { Content = view, Width = 1400, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            Click(view, "NewConstructionButton");
            Click(view, "AddStepButton");
            Assert.Empty(All<ComboBox>(view, "PatternTimeframeInput"));
            All<ComboBox>(view, "StepPatternInput").Single().SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            var frame = All<ComboBox>(view, "PatternTimeframeInput").Single();
            Assert.Equal("Timeframe de l'étape", TimeframeSelector.Labels(frame)[0]);
            Assert.True(TimeframeSelector.Select(frame, 900));
            Click(view, "ApplyStepButton");
            var step = Assert.Single(view.Current!.Steps);
            Assert.Equal((pattern.Sequence.Id, (int?)900, (int?)null), (step.PatternId!.Value, step.PatternTimeframe, step.Timeframe));
            Assert.Empty(view.Diagnostics);
        }
        finally { window.Close(); }
    }
}
