using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.BackTestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Views;

/// <summary>Right click on an active indicator → Paramètres → common settings window (multi-timeframe phase 4).</summary>
[Collection(CandleChartTestCollection.Name)]
public sealed class IndicatorSettingsWindowTests
{
    private static void Run() => Dispatcher.UIThread.RunJobs();

    private static IndicatorSettingsWindow OpenSettings(MainWindow window, ActiveIndicatorListControl list, string key)
    {
        var menu = list.Test_ContextMenu(key)!;
        var entry = menu.Items.OfType<MenuItem>().Single(item => item.Name == "IndicatorSettingsMenuItem");
        entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Run();
        return window.OwnedWindows.OfType<IndicatorSettingsWindow>().Single();
    }

    [AvaloniaFact]
    public void TheContextMenuOpensTheSettingsWindowWhichAppliesOrCancelsPerInstance()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(1, 120);
        var root = Path.Combine(data.DirectoryPath, "studio");
        var store = PatternDefinitionStore.Shared(root);
        var zone = MultiTimeframeIndicatorTests.Zone("Zone");
        zone.Save(store);
        var id = zone.Sequence.Id;
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;
        try
        {
            window = new MainWindow(data.DirectoryPath, null, root);
            window.Show();
            Run();
            var chart = window.AttachedChart!;
            var patterns = chart.PatternIndicators!;
            patterns.Add(id);
            Run();
            var list = window.FindControl<ActiveIndicatorListControl>("ChartActiveIndicators")!;
            var instance = patterns.Instances[id];
            string key = $"pattern:{instance.InstanceId}";
            Assert.Equal(["Zone [M1 · graphique]"], list.Test_ItemNames);

            // The menu keeps its other commands; timeframes are not listed in the menu itself.
            var menu = list.Test_ContextMenu(key)!;
            Assert.Equal(["Paramètres…", "Dupliquer l'instance", "Supprimer"],
                menu.Items.OfType<MenuItem>().Select(item => (string)item.Header!));

            // The window shows the current choice and refuses what the data cannot build.
            var settings = OpenSettings(window, list, key);
            var options = settings.Test_Options;
            Assert.Equal(("Graphique actuel (M1)", true), options[0]);
            Assert.Contains(("M15", true), options);
            Assert.Contains(("S15", false), options);
            Assert.Contains(("W1", false), options);
            Assert.Contains("Suit le graphique", settings.Test_Effective);
            settings.Test_SelectTimeframe(15);
            Assert.Null(settings.Test_CreateResult());
            Assert.Contains("indisponible", settings.Test_Error);

            // Cancel: nothing changes and nothing is computed in M15.
            settings.Test_SelectTimeframe(900);
            Assert.Null(chart.FixedSession(900).Session);
            settings.Close();
            Run();
            Assert.Null(patterns.Find(instance.InstanceId)!.TimeframeSeconds);
            Assert.Null(chart.FixedSession(900).Session);

            // Apply: same instance, new timeframe, limit kept per instance.
            settings = OpenSettings(window, list, key);
            settings.Test_SelectTimeframe(900);
            settings.Test_SetLimit(3);
            settings.Test_Apply();
            Run();
            var updated = patterns.Find(instance.InstanceId)!;
            Assert.Equal(900, updated.TimeframeSeconds);
            Assert.Equal(3, updated.MaxOccurrences);
            Assert.Equal(8, chart.FixedSession(900).Session!.Patterns[id].Occurrences.Count);
            Assert.Equal(["Zone [M15]"], list.Test_ItemNames);
            Assert.Equal(900, store.ReadChart(0).Single().TimeframeSeconds);

            // Duplicate: an independent instance of the same definition.
            var duplicate = list.Test_ContextMenu(key)!.Items.OfType<MenuItem>().Single(i => i.Name == "DuplicateIndicatorMenuItem");
            duplicate.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Run();
            Assert.Equal(2, patterns.All.Count);
            var copy = patterns.All.Single(i => i.InstanceId != instance.InstanceId);
            settings = OpenSettings(window, list, $"pattern:{copy.InstanceId}");
            settings.Test_SelectTimeframe(null);
            settings.Test_SetLimit(null);
            settings.Test_Apply();
            Run();
            Assert.Equal(["Zone [M1 · graphique]", "Zone [M15]"], list.Test_ItemNames);
            Assert.Equal(3, patterns.Find(instance.InstanceId)!.MaxOccurrences);

            // Reopening restores every instance with its own timeframe.
            window.Close();
            window = new MainWindow(data.DirectoryPath, null, root);
            window.Show();
            Run();
            var restored = window.AttachedChart!.PatternIndicators!.All;
            Assert.Equal([null, 900], restored.Select(i => i.TimeframeSeconds).Order());
            Assert.Equal(["Zone [M1 · graphique]", "Zone [M15]"],
                window.FindControl<ActiveIndicatorListControl>("ChartActiveIndicators")!.Test_ItemNames);

            // Removing one instance keeps the other.
            window.Test_RemoveIndicator($"pattern:{instance.InstanceId}");
            Run();
            Assert.Null(Assert.Single(window.AttachedChart.PatternIndicators.All).TimeframeSeconds);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void AStandardIndicatorUsesTheSameWindowWithoutPatternOnlySections()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(1, 60);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;
        try
        {
            window = new MainWindow(data.DirectoryPath, null, Path.Combine(data.DirectoryPath, "studio"));
            window.Show();
            Run();
            window.Test_ActivateIndicator("fvg");
            Run();
            var list = window.FindControl<ActiveIndicatorListControl>("ChartActiveIndicators")!;
            Assert.Equal(["FVG [M1 · graphique]"], list.Test_ItemNames);
            var settings = OpenSettings(window, list, "fvg");
            Assert.Empty(settings.GetLogicalDescendants().OfType<NumericUpDown>());
            settings.Test_SelectTimeframe(300);
            settings.Test_Apply();
            Run();
            Assert.Equal(["FVG [M5]"], list.Test_ItemNames);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }
}
