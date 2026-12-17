using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;
using MarketData.Core.PriceAction;

namespace DatasetToolTest.BackTestApp.Views;

[Collection(CandleChartTestCollection.Name)]
public sealed class PriceActionCustomIndicatorTests
{
    private static PatternDocument Zone(string name)
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var id = doc.Sequence.Candles.Single().Id;
        return doc with
        {
            Name = name,
            Rectangles = [new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, 0, 1,
                new(id, CandleCharacteristic.High), new(id, CandleCharacteristic.Low))
                { Options = new() { Width = WidthMode.OpenRight } }]
        };
    }

    [AvaloniaFact]
    public void ToolbarSearchAndEditSavedRectangleWithoutPublishingDraft()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(1, 12);
        var root = Path.Combine(data.DirectoryPath, "studio");
        var store = PatternDefinitionStore.Shared(root);
        var draft = Zone("Support");
        var other = Zone("Résistance");
        var plain = Zone("Sans dessin") with { Rectangles = [] };
        plain.Save(store);
        store.Save(Guid.NewGuid(), "Cassé", "", "{");
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;
        static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            window = new MainWindow(data.DirectoryPath, null, root);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var chart = window.AttachedChart!;
            var button = window.FindControl<Button>("IndicatorMenuButton")!;
            Assert.Null(window.FindControl<Button>("PatternIndicatorsButton"));
            var active = window.FindControl<ActiveIndicatorListControl>("ChartActiveIndicators")!;
            var point = button.TranslatePoint(new Point(8, 8), window)!.Value;
            window.MouseMove(point, RawInputModifiers.None);
            window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var menu = Assert.IsType<Flyout>(button.Flyout);
            Assert.True(menu.IsOpen);
            PatternIndicatorPicker Section() => Assert.Single(Assert.IsType<Border>(menu.Content)
                .GetLogicalDescendants().OfType<PatternIndicatorPicker>());
            var picker = Section();
            Assert.Contains(Assert.IsType<Border>(menu.Content).GetLogicalDescendants().OfType<ToggleButton>(),
                toggle => Equals(toggle.Content, "FVG"));
            Grid[] Rows() => picker.GetLogicalDescendants().OfType<Grid>().Where(row => row.Tag is Guid).ToArray();
            void Press(Guid id, string label) => Click(Rows().Single(row => Equals(row.Tag, id))
                .Children.OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == label));
            void Toggle(Guid key, bool selected)
            {
                ToggleButton Choice() => Rows().Single(row => Equals(row.Tag, key))
                    .Children.OfType<ToggleButton>().Single();
                var toggle = Choice();
                Assert.Equal(!selected, toggle.IsChecked);
                toggle.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                var location = toggle.TranslatePoint(new Point(14, 14), window)!.Value;
                window.MouseMove(location, RawInputModifiers.None);
                window.MouseDown(location, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(location, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(selected, Choice().IsChecked);
            }
            // A valid pattern without drawing is listed too (occurrence marker); the broken entry is not.
            Assert.Equal(plain.Sequence.Id, Assert.Single(Rows()).Tag);
            draft.Save(store);
            other.Save(store);
            Assert.Equal(3, Rows().Length);
            var search = picker.GetLogicalDescendants().OfType<TextBox>().Single();
            search.Text = "SUP";
            Dispatcher.UIThread.RunJobs();
            var id = draft.Sequence.Id;
            Assert.Equal(id, Assert.Single(Rows()).Tag);
            Toggle(id, true);
            search.Text = "";
            Dispatcher.UIThread.RunJobs();
            Toggle(other.Sequence.Id, true);
            Assert.Equal(["Résistance [M1 · graphique]", "Support [M1 · graphique]"], active.Test_ItemNames);
            Assert.Equal(2, chart.PatternIndicators!.Instances.Count);
            var runtime = chart.RectangleSession!.Patterns[id];
            Assert.Equal(12, runtime.Metrics.Detections);
            Assert.Equal(12, runtime.Layers.Values.Single().Items.Count);
            Press(id, "Masquer");
            Assert.Contains("Support [M1 · graphique] (masqué)", active.Test_ItemNames);
            Assert.False(chart.PatternIndicators.Instances[id].Visible);
            Press(id, "Afficher");
            Assert.True(chart.PatternIndicators.Instances[id].Visible);
            Toggle(other.Sequence.Id, false);
            Assert.Equal("Support [M1 · graphique]", Assert.Single(active.Test_ItemNames));
            Assert.Single(chart.PatternIndicators.Instances);
            Assert.Equal(3, store.Catalog(out int invalid).Count);
            Assert.Equal(1, invalid);
            Press(id, "Modifier");
            var editor = window.OwnedWindows.Single(w => w.Content is PriceActionPatternBuilderCanvas);
            var builder = Assert.IsType<PriceActionPatternBuilderCanvas>(editor.Content);
            Assert.Equal(id, builder.Sequence.Id);
            builder.FindControl<TextBox>("PatternName")!.Text = "Pivot";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Support", runtime.Name);
            Click(builder.FindControl<Button>("SavePatternButton")!);
            Assert.Equal("Pivot", runtime.Name);
            Assert.Equal("Pivot [M1 · graphique]", Assert.Single(active.Test_ItemNames));
            Assert.Equal(12, runtime.Metrics.Detections);
            editor.Close();
            window.Close();
            Assert.False(File.Exists(Path.Combine(root, "price-action-workspaces.json")));
            Assert.False(store.IsActive(id));
            window = new MainWindow(data.DirectoryPath, null, root);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.False(File.Exists(Path.Combine(root, "price-action-workspaces.json")));
            Assert.Equal("Pivot", window.AttachedChart!.RectangleSession!.Patterns[id].Name);
            Assert.Empty(window.Test_ActiveIndicatorKeys);
            button = window.FindControl<Button>("IndicatorMenuButton")!;
            menu = Assert.IsType<Flyout>(button.Flyout);
            menu.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            picker = Section();
            Click(picker.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Créer…")));
            editor = window.OwnedWindows.Single(w => w.Content is PriceActionPatternBuilderCanvas);
            builder = Assert.IsType<PriceActionPatternBuilderCanvas>(editor.Content);
            builder.FindControl<TextBox>("PatternName")!.Text = "Ouverture";
            Click(builder.FindControl<Button>("RectanglesButton")!);
            builder.FindControl<ComboBox>("WidthModeBox")!.SelectedIndex = (int)WidthMode.OpenRight;
            Click(builder.FindControl<Button>("ApplyRectangle")!);
            Assert.DoesNotContain(store.Catalog(out _), item => item.Id == builder.Sequence.Id);
            Click(builder.FindControl<Button>("SavePatternButton")!);
            editor.Close();
            menu.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            picker = Section();
            Assert.Equal(4, Rows().Length);
            Toggle(builder.Sequence.Id, true);
            Assert.Equal(2, window.AttachedChart.PatternIndicators!.Instances.Count);
            menu.Hide();
            active = window.FindControl<ActiveIndicatorListControl>("ChartActiveIndicators")!;
            var instanceKey = $"pattern:{window.AttachedChart.PatternIndicators.Instances[id].InstanceId}";
            Click(active.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Tag, instanceKey)));
            Assert.Equal("Ouverture [M1 · graphique]", Assert.Single(active.Test_ItemNames));
            Assert.False(window.AttachedChart.PatternIndicators.Instances.ContainsKey(id));
            Assert.Equal("Pivot", store.LoadIndicator(id).Name);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void MissingReferencesAndDeletedDefinitionsArePrunedAcrossRestarts()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(1, 4);
        var store = new PatternDefinitionStore(data.DirectoryPath);
        var doc = Zone("Zone");
        doc.Save(store);
        var id = doc.Sequence.Id;
        var item = new PatternInstance(id, Guid.NewGuid(), true);
        store.SaveChart(0, [item, new(Guid.NewGuid(), Guid.NewGuid(), false)]);
        using var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        using (var active = new PatternChartIndicators(chart, store))
        {
            Assert.Equal(item, Assert.Single(active.Instances.Values));
            Assert.Equal(item, Assert.Single(store.ReadChart(0)));
        }
        Assert.False(store.IsActive(id));
        Assert.True(store.Delete(id));
        Assert.Empty(store.ReadChart(0));
        Assert.Empty(store.Catalog(out _));
        using var reopened = new PatternChartIndicators(chart, store);
        Assert.Empty(reopened.Instances);
        Assert.Null(chart.RectangleSession);
    }

    [AvaloniaFact]
    public void TwoChartsKeepIsolatedReplayStateAndRestoreOnlyReferences()
    {
        using var data = new TemporaryBinaryDataset();
        var bars = data.WriteNavigationDataset(1, 20);
        const long minute = 60 * MarketDataFormat.NanosecondsPerSecond;
        var store = new PatternDefinitionStore(data.DirectoryPath);
        var doc = Zone("Zone");
        doc.Save(store);
        var id = doc.Sequence.Id;
        var other = Zone("Autre");
        other.Save(store);
        CandleChartControl Chart()
        {
            var chart = new CandleChartControl();
            chart.Test_SetDataDirectory(data.DirectoryPath);
            chart.Test_InitializeFilesAndCandlesMode();
            chart.ConfigureReplay(data.DirectoryPath, "1m", 60);
            return chart;
        }
        using var a = Chart();
        using var b = Chart();
        var window = new Window { Content = a, Width = 1000, Height = 640 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            using var first = new PatternChartIndicators(a, store);
            using var second = new PatternChartIndicators(b, store);
            a.Test_SetReplayCutoff(bars[0].Ts + minute - 2);
            var runtime = first.Add(id);
            Assert.Empty(runtime.Layers.Values.Single().Items);
            a.Test_SetReplayCutoff(bars[0].Ts + minute - 1);
            Assert.Single(runtime.Layers.Values.Single().Items);
            var independent = second.Add(id);
            Assert.NotSame(runtime, independent);
            Assert.Equal(20, independent.Metrics.Detections);
            Assert.NotEqual(first.Instances[id].InstanceId, second.Instances[id].InstanceId);
            var key = second.Instances[id].InstanceId;
            a.Test_SetReplayCutoff(bars[10].Ts + minute - 1);
            void Render()
            {
                a.Test_SetViewState(bars[5].Ts / 1e9, 1, 10005d / MarketDataFormat.FixedPointScale,
                    0.1d / MarketDataFormat.FixedPointScale);
                using var ctx = new DrawingGroup().Open();
                a.Render(ctx);
            }
            first.SetVisible(id, false);
            var drawn = runtime.Metrics.Drawn;
            Render();
            Assert.Equal(drawn, runtime.Metrics.Drawn);
            a.Test_SetReplayCutoff(bars[11].Ts + minute - 1);
            Assert.Equal(12, runtime.Metrics.Detections);
            first.SetVisible(id, true);
            Render();
            Assert.True(runtime.Metrics.Drawn > drawn);
            second.SetVisible(id, false);
            var unaffected = first.Add(other.Sequence.Id);
            var existing = runtime.Layers.Values.Single().Items[0];
            var shape = doc.Rectangles[0];
            var styled = shape with { Options = shape.Options with { Style = new("#FFEE55") } };
            (doc with { Rectangles = [styled] }).Save(store);
            Assert.Same(existing, runtime.Layers.Values.Single().Items[0]);
            Assert.Equal("#FFEE55", independent.Layers.Values.Single().Definition.Options.Style.Fill);
            (doc with { Rectangles = [shape with { Left = -1 }] }).Save(store);
            Assert.Equal(12, runtime.Metrics.Detections);
            Assert.Equal(-1, runtime.Layers.Values.Single().Definition.Left);
            var candle = doc.Sequence.Candles.Single();
            var rule = PatternRule.Group([new(Guid.NewGuid(), new(candle.Id,
                new(PatternTermKind.High), "<", new(PatternTermKind.Low)), [])]);
            (doc with { Sequence = PatternDocument.Link(doc.Sequence, rule), Conditions = rule }).Save(store);
            Assert.Equal(24, runtime.Metrics.Detections);
            Assert.Empty(runtime.Layers.Values.Single().Items);
            Assert.Equal(12, unaffected.Metrics.Detections);
            second.Dispose();
            Assert.Null(b.RectangleSession);
            using var restored = new PatternChartIndicators(b, new PatternDefinitionStore(data.DirectoryPath));
            // A new library object represents a fresh application, with the first chart slot.
            Assert.Equal(2, restored.Instances.Count);
            restored.Dispose();
            using var reopened = new PatternChartIndicators(b, store);
            Assert.Equal(key, reopened.Instances[id].InstanceId);
            Assert.False(reopened.Instances[id].Visible);
            Assert.DoesNotContain("Zone", File.ReadAllText(Path.Combine(data.DirectoryPath, "Patterns", "chart-1.json")));
            store.Delete(id);
            Assert.Null(b.RectangleSession);
            Assert.False(first.Instances.ContainsKey(id));
            Assert.Same(unaffected, Assert.Single(a.RectangleSession!.Patterns).Value);
            Assert.Empty(store.ReadChart(1));
            Assert.Single(store.ReadChart(0));
        }
        finally { window.Close(); }
    }
}
