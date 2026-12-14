using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Indicators;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using LucideAvalonia;
using MarketData.Core.PriceAction;
using System.Globalization;
using System.Text.Json;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class PriceActionWorkspaceTests
{
    [Fact]
    public void Visible_Catalog_Does_Not_Expose_Functionally_Equivalent_Presets()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog =
            PriceActionWorkspaceCatalog.CreateDefault();
        CompositePresetRegistry presets = DefaultCompositePresets.Create();
        string[] duplicates = catalog
            .Where(item => item.IsVisibleInCatalog &&
                           item.Kind == PriceActionCatalogItemKind.CompositePreset)
            .Select(item => presets.Get(item.Id))
            .GroupBy(FunctionalSignature, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => string.Join(", ", group.Select(item => item.Id)))
            .ToArray();

        Assert.True(
            duplicates.Length == 0,
            $"Equivalent visible presets: {string.Join("; ", duplicates)}");
    }

    [AvaloniaFact]
    public void Studio_OpensWithFractionalConnectedNodes_InFrenchCulture()
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;
        PriceActionManagerWindow? manager = null;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            IReadOnlyList<PriceActionCatalogEntry> catalog =
                PriceActionWorkspaceCatalog.CreateDefault();
            PriceActionCatalogEntry candle = catalog.Single(item =>
                item.Id == "source.candle.current");
            PriceActionCatalogEntry comparison = catalog.Single(item =>
                item.Id == "operator.comparison");
            var store = new PriceActionConfigurationStore();
            PriceActionWorkspaceConfiguration source = store.Add(
                candle,
                candle.Parameters.ToDictionary(item => item.Key, item => item.DefaultValue),
                candle.DefaultDisplay,
                name: "Current");
            PriceActionWorkspaceConfiguration target = store.Add(
                comparison,
                comparison.Parameters.ToDictionary(item => item.Key, item => item.DefaultValue),
                comparison.DefaultDisplay,
                name: "Comparison");
            store.UpdateVisual(source.Id, source.Visual! with { X = 123.45, Y = 67.89 });
            store.UpdateVisual(target.Id, target.Visual! with { X = 543.21, Y = 234.56 });
            store.AddConnection(new PriceActionWorkspaceConnection(
                source.Id, CandleBuilderOutputKeys.Low, target.Id, "left"), catalog);

            manager = new PriceActionManagerWindow(store);
            manager.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.True(manager.IsVisible);
            PriceActionNodeCanvas canvas = manager.FindControl<PriceActionNodeCanvas>(
                "VisualNodeCanvas")!;
            Assert.Equal(2, canvas.Test_NodeCount);
            Assert.Equal(4, canvas.Test_CandleAnchorCount);
            Assert.Equal(1, canvas.Test_ComparisonSurfaceCount);
            Assert.Equal(CandleBuilderOutputKeys.High,
                canvas.Test_ResolveCandleAnchor(
                    CandleBuilderOutputKeys.High,
                    CandleBuilderOutputKeys.HighPoint,
                    IndicatorValueType.Number));
            Assert.Equal(CandleBuilderOutputKeys.HighPoint,
                canvas.Test_ResolveCandleAnchor(
                    CandleBuilderOutputKeys.High,
                    CandleBuilderOutputKeys.HighPoint,
                    IndicatorValueType.Point));

            canvas.Test_SetComparisonOperation(target.Id, ComparisonBuilderOperation.LessThan);

            Assert.Equal(
                ComparisonBuilderOperation.LessThan,
                store.Items.Single(item => item.Id == target.Id).Parameters["operation"]);
        }
        finally
        {
            manager?.Close();
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [AvaloniaFact]
    public void Visual_Graph_ShowsHumanPorts_AndSupportsMoveUndo()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog =
            PriceActionWorkspaceCatalog.CreateDefault();
        PriceActionCatalogEntry candle = catalog.Single(item =>
            item.Id == "source.candle.current");
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration node = store.Add(
            candle,
            candle.Parameters.ToDictionary(item => item.Key, item => item.DefaultValue),
            candle.DefaultDisplay,
            name: "Current");
        var manager = new PriceActionManagerWindow(store);

        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            PriceActionNodeCanvas canvas = manager.FindControl<PriceActionNodeCanvas>(
                "VisualNodeCanvas")!;

            Assert.Equal(1, canvas.Test_NodeCount);
            Assert.Equal("Value A", canvas.Test_HumanPort("left"));
            Assert.Equal("Draw if", canvas.Test_HumanPort("condition"));
            PriceActionNodeVisual original = node.Visual!;

            canvas.Test_MoveNode(node.Id, 480, 360);
            Assert.Equal(480, Assert.Single(store.Items).Visual!.X);
            Assert.Equal(360, Assert.Single(store.Items).Visual!.Y);
            canvas.Test_Undo();

            Assert.Equal(original, Assert.Single(store.Items).Visual);
        }
        finally
        {
            manager.Close();
        }
    }

    [AvaloniaFact]
    public void Header_Button_Is_Placed_Immediately_After_Indicator_Button()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Button indicators = window.FindControl<Button>("IndicatorMenuButton")!;
            Button priceAction = window.FindControl<Button>("PriceActionButton")!;
            StackPanel parent = Assert.IsType<StackPanel>(indicators.Parent);

            Assert.Equal(parent.Children.IndexOf(indicators) + 1,
                parent.Children.IndexOf(priceAction));
            Assert.Equal("Workflow", priceAction.GetVisualDescendants()
                .OfType<Lucide>().Single().Icon.ToString());
            Assert.Equal("Open Price Action Studio",
                Avalonia.Automation.AutomationProperties.GetName(priceAction));
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Price_Action_Button_Opens_A_Single_Resizable_Manager_With_All_Catalogs()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Button button = window.FindControl<Button>("PriceActionButton")!;

            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            PriceActionManagerWindow manager = Assert.IsType<PriceActionManagerWindow>(
                Assert.Single(window.OwnedWindows));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Single(window.OwnedWindows);
            Assert.True(manager.CanResize);
            Assert.Contains(manager.Test_Catalog, item => item.Id == "gap.detect_and_track");
            Assert.Contains(manager.Test_Catalog, item => item.Id == "sequence.match");
            Assert.Contains(manager.Test_Catalog, item => item.Id == "composite.preset");
            Assert.DoesNotContain(
                manager.Test_VisibleCatalogEntries,
                item => item.Id == "composite.preset");
            Assert.DoesNotContain(
                manager.Test_VisibleCatalogEntries,
                item => item.Id == "reaction.sr_flip.standard.v1");
            Assert.DoesNotContain(manager.Test_Catalog, item => item.Kind == PriceActionCatalogItemKind.CompositePreset &&
                (item.Id.StartsWith("candle.", StringComparison.Ordinal) ||
                 item.Id.StartsWith("pattern.", StringComparison.Ordinal)));
            Assert.Equal(PriceActionIndicatorCatalog.CreateDefault().Identifiers.Count() + 40, manager.Test_Catalog.Count);
            Assert.Contains(
                PriceActionCatalogFamily.CandleSelection,
                manager.Test_VisibleCatalogFamilies);
            Assert.Contains(
                PriceActionCatalogFamily.Drawing,
                manager.Test_VisibleCatalogFamilies);
            Assert.Equal(Enum.GetValues<PriceActionCatalogFamily>().Order(),
                manager.Test_VisibleCatalogFamilies.Order());
            PriceActionCatalogEntry rectangle = manager.Test_Catalog.Single(item =>
                item.Id == "drawing.rectangle_from_points");
            Assert.Equal(PriceActionCatalogFamily.Drawing, rectangle.Family);
            Assert.Equal(IndicatorDisplayKind.Zone, rectangle.DefaultDisplay.Kind);
            Assert.Equal("rectangle", rectangle.DefaultDisplay.OutputKey);
            Assert.Equal(Enum.GetValues<IndicatorDisplayKind>().Length,
                manager.FindControl<ComboBox>("DisplayKindCombo")!.ItemCount);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Manager_Can_Add_Edit_And_Remove_A_Preset_Configuration()
    {
        var store = new PriceActionConfigurationStore();
        var manager = new PriceActionManagerWindow(store);

        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            manager.Test_SelectCatalogEntry("regime.compression.standard.v1");
            Dispatcher.UIThread.RunJobs();
            manager.FindControl<TextBox>("NodeNameBox")!.Text = "Opening Compression";
            manager.FindControl<Button>("AddConfigurationButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PriceActionWorkspaceConfiguration configuration = Assert.Single(store.Items);
            Assert.Equal("regime.compression.standard.v1", configuration.CatalogId);
            Assert.Equal("Opening Compression", configuration.Name);
            Assert.True(configuration.CalculationEnabled);
            manager.FindControl<TextBox>("NodeNameBox")!.Text = "Renamed Compression";
            manager.FindControl<CheckBox>("DisplayVisibleCheck")!.IsChecked = false;
            manager.FindControl<Button>("UpdateConfigurationButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            configuration = Assert.Single(store.Items);
            Assert.Equal("Renamed Compression", configuration.Name);
            Assert.False(configuration.Display.IsVisible);
            Assert.True(configuration.CalculationEnabled);
            Assert.Equal(
                "Renamed Compression",
                manager.FindControl<ComboBox>("SourceNodeCombo")!
                    .ItemsSource!.Cast<object>().Single().ToString());
            manager.FindControl<Button>("RemoveConfigurationButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(store.Items);

            manager.Test_SelectCatalogEntry("sequence.match");
            Dispatcher.UIThread.RunJobs();
            manager.FindControl<Button>("AddConfigurationButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            PriceActionWorkspaceConfiguration structured = Assert.Single(store.Items);
            Assert.IsAssignableFrom<IReadOnlyList<SequenceDefinition>>(
                structured.Parameters["definitions"]);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void Hiding_Display_Does_Not_Disable_Calculation()
    {
        PriceActionCatalogEntry entry = PriceActionWorkspaceCatalog.CreateDefault()
            .Single(item => item.Id == "regime.compression.standard.v1");
        var store = new PriceActionConfigurationStore();
        IReadOnlyDictionary<string, object?> parameters = entry.Parameters.ToDictionary(
            item => item.Key,
            item => item.DefaultValue,
            StringComparer.Ordinal);
        PriceActionWorkspaceConfiguration configuration = store.Add(
            entry,
            parameters,
            entry.DefaultDisplay,
            calculationEnabled: true);

        store.SetDisplayVisibility(configuration.Id, false);

        PriceActionWorkspaceConfiguration hidden = Assert.Single(store.Items);
        Assert.False(hidden.Display.IsVisible);
        Assert.True(hidden.CalculationEnabled);
    }

    [AvaloniaFact]
    public void Active_Configuration_Is_Synchronized_With_Existing_Chart_Adapters()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 12);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            PriceActionCatalogEntry entry = PriceActionWorkspaceCatalog.CreateDefault()
                .Single(item => item.Id == "regime.compression.standard.v1");
            IReadOnlyDictionary<string, object?> parameters = entry.Parameters.ToDictionary(
                item => item.Key,
                item => item.DefaultValue,
                StringComparer.Ordinal);

            PriceActionWorkspaceConfiguration configuration =
                window.Test_PriceActionConfigurations.Add(
                    entry, parameters, entry.DefaultDisplay);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains("Compression", window.AttachedChart!.Test_ActiveIndicatorNames);
            window.Test_PriceActionConfigurations.Update(configuration with
            {
                Name = "Opening Compression"
            });
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("Compression", window.AttachedChart.Test_ActiveIndicatorNames);
            Assert.Contains("Opening Compression", window.AttachedChart.Test_ActiveIndicatorNames);
            window.Test_PriceActionConfigurations.SetDisplayVisibility(
                configuration.Id, false);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Opening Compression", window.AttachedChart.Test_ActiveIndicatorNames);
            window.Test_PriceActionConfigurations.Remove(configuration.Id);
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("Opening Compression", window.AttachedChart.Test_ActiveIndicatorNames);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [Fact]
    public void Render_Adapter_Filters_States_And_History_Without_Calculating()
    {
        var display = new IndicatorDisplayConfiguration(
            IndicatorDisplayKind.Marker,
            "pivot.value",
            "#134EC3",
            ShowHistory: false,
            ShowProvisional: false,
            ShowConfirmed: true,
            ShowInvalidated: false);
        var adapter = new PriceActionGraphIndicatorAdapter("Pivots", display);
        adapter.Publish(
        [
            new PriceActionRenderItem(
                IndicatorDisplayKind.Marker,
                [new PriceActionRenderPoint(1, 100)],
                ConfirmationState.Provisional),
            new PriceActionRenderItem(
                IndicatorDisplayKind.Marker,
                [new PriceActionRenderPoint(2, 101)],
                ConfirmationState.Confirmed),
            new PriceActionRenderItem(
                IndicatorDisplayKind.Marker,
                [new PriceActionRenderPoint(3, 102)],
                ConfirmationState.Confirmed)
        ]);

        adapter.OnCandle(4, 100, 110, 90, 105, 1, 0, 1);

        Assert.Equal(1, adapter.Test_VisibleItemCount);
        adapter.ConfigureDisplay(display with { IsVisible = false });
        Assert.Equal(1, adapter.Test_VisibleItemCount);
    }

    [Fact]
    public void Display_Contract_Exposes_All_Requested_Kinds_And_Validates_Style()
    {
        Assert.Equal(13, Enum.GetValues<IndicatorDisplayKind>().Length);
        var configuration = new IndicatorDisplayConfiguration(
            IndicatorDisplayKind.Composite,
            CompositeOutputKeys.Match,
            "#FFFFFF",
            0.5,
            2,
            true,
            IndicatorLineStyle.Dashed,
            9,
            "Composite",
            IndicatorLabelPosition.Above,
            ExtendRight: true,
            ShowHistory: false,
            ShowProvisional: true,
            ShowConfirmed: true,
            ShowInvalidated: true);

        Assert.Same(configuration, configuration.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            (configuration with { Opacity = 2 }).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            (configuration with { LengthBars = 0 }).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            (configuration with { HistoryLimit = 0 }).Validate());
    }

    private static string FunctionalSignature(CompositePreset preset) =>
        JsonSerializer.Serialize(new
        {
            preset.Bias,
            Version = preset.Version.ToString(),
            preset.Criteria,
            preset.Parameters,
            preset.Sequence
        });
}
