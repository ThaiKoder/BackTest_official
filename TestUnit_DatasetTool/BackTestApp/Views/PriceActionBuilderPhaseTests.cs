using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Indicators;
using BacktestApp.Views;
using MarketData.Core;
using MarketData.Core.PriceAction;
using System.Text.Json;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class PriceActionBuilderPhaseTests
{
    [Fact]
    public void Workspace_RejectsTypeMismatchAndCircularDependency()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration candle = Add(store, catalog, "candle.metrics");
        PriceActionWorkspaceConfiguration logicalA = Add(store, catalog, "operator.logical");
        PriceActionWorkspaceConfiguration logicalB = Add(store, catalog, "operator.logical");

        Assert.Throws<InvalidOperationException>(() => store.AddConnection(
            new PriceActionWorkspaceConnection(
                candle.Id,
                CandleMetricKeys.Body,
                logicalA.Id,
                "left"),
            catalog));

        store.AddConnection(new PriceActionWorkspaceConnection(
            logicalA.Id, "result", logicalB.Id, "left"), catalog);
        Assert.Throws<InvalidOperationException>(() => store.AddConnection(
            new PriceActionWorkspaceConnection(
                logicalB.Id, "result", logicalA.Id, "left"),
            catalog));
        Assert.Single(store.Connections);
    }

    [Fact]
    public void VersionedJson_RoundTripsOnlyRegisteredTypedComponents()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        var source = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration candle = Add(source, catalog, "candle.metrics");
        PriceActionWorkspaceConfiguration comparison = Add(source, catalog, "operator.comparison");
        source.AddConnection(new PriceActionWorkspaceConnection(
            candle.Id, CandleMetricKeys.Body, comparison.Id, "left"), catalog);
        source.AddConnection(new PriceActionWorkspaceConnection(
            candle.Id, CandleMetricKeys.Range, comparison.Id, "right"), catalog);

        string json = PriceActionWorkspaceDocumentSerializer.Export(
            source, catalog, "Body versus range", "Nested condition example");
        var destination = new PriceActionConfigurationStore();
        PriceActionWorkspaceDocument document = PriceActionWorkspaceDocumentSerializer.Import(
            json, destination, catalog);

        Assert.Equal(PriceActionWorkspaceDocumentSerializer.CurrentSchemaVersion, document.SchemaVersion);
        Assert.Equal("Body versus range", document.Name);
        Assert.Equal(source.DocumentId, document.Id);
        Assert.Equal(2, destination.Items.Count);
        Assert.Equal(2, destination.Connections.Count);
        Assert.Empty(PriceActionWorkspaceValidator.Validate(
            destination.Items, destination.Connections, catalog));
        string reexported = PriceActionWorkspaceDocumentSerializer.Export(
            destination, catalog, document.Name, document.Description);
        Assert.Contains(document.Id.ToString(), reexported, StringComparison.OrdinalIgnoreCase);

        string unsafeJson = json.Replace("candle.metrics", "unsafe.user.code", StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => PriceActionWorkspaceDocumentSerializer.Import(
            unsafeJson, new PriceActionConfigurationStore(), catalog));
    }

    [Fact]
    public void Runtime_PublishesHigherHighAtConfirmedPivotPrice()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        var store = new PriceActionConfigurationStore();
        PriceActionCatalogEntry entry = catalog.First(item =>
            item.Id == "structure.hh.standard.v1");
        Assert.Equal(IndicatorDisplayKind.Label, entry.DefaultDisplay.Kind);
        Assert.Equal("HH", entry.DefaultDisplay.Text);
        Assert.Equal(IndicatorLabelPosition.Above, entry.DefaultDisplay.Position);
        IndicatorDisplayConfiguration display = entry.DefaultDisplay with
        {
            Kind = IndicatorDisplayKind.Label,
            Text = "HH",
            Position = IndicatorLabelPosition.Above
        };
        PriceActionWorkspaceConfiguration configuration = store.Add(entry, new Dictionary<string, object?>(), display);
        var adapter = new PriceActionGraphIndicatorAdapter(configuration.Name, display);
        var adapters = new Dictionary<Guid, PriceActionGraphIndicatorAdapter>
        {
            [configuration.Id] = adapter
        };
        var runtime = new PriceActionWorkspaceRuntime();
        runtime.Configure(
            store.Items,
            store.Connections,
            catalog,
            adapters,
            TimeSpan.FromMinutes(1),
            0.25m);
        decimal[] highs = [10, 12, 15, 12, 11, 10, 13, 17, 13, 12];
        decimal[] lows = [8, 9, 10, 9, 8, 7, 9, 11, 9, 8];

        for (int index = 0; index < highs.Length; index++)
        {
            Feed(runtime, index, lows[index] + 1, highs[index], lows[index], lows[index] + 1);
        }

        Assert.Equal(1, adapter.Test_VisibleItemCount);
        Assert.Equal(1, runtime.Preview.CurrentMatches);
        Assert.Null(runtime.Preview.Error);
    }

    [AvaloniaFact]
    public void Studio_ExposesGraphJsonDuplicationAndPreviewControls()
    {
        var manager = new PriceActionManagerWindow(new PriceActionConfigurationStore());
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(manager.FindControl<ComboBox>("SourceNodeCombo"));
            Assert.NotNull(manager.FindControl<ComboBox>("TargetInputCombo"));
            Assert.NotNull(manager.FindControl<Button>("DuplicateConfigurationButton"));
            Assert.NotNull(manager.FindControl<Button>("ValidateWorkspaceButton"));
            Assert.NotNull(manager.FindControl<TextBox>("WorkspaceJsonBox"));
            Assert.NotNull(manager.FindControl<Button>("ImportJsonButton"));
            Assert.NotNull(manager.FindControl<Button>("ExportJsonButton"));
            Assert.NotNull(manager.FindControl<Button>("SaveWorkspaceButton"));
        }
        finally
        {
            manager.Close();
        }
    }

    [AvaloniaFact]
    public void NumericParameterEditors_PreserveTheDeclaredClrTypes()
    {
        var store = new PriceActionConfigurationStore();
        var manager = new PriceActionManagerWindow(store);
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            ListBox catalog = manager.FindControl<ListBox>("CatalogList")!;
            StackPanel parameters = manager.FindControl<StackPanel>("ParameterEditorPanel")!;

            catalog.SelectedItem = catalog.ItemsSource!.Cast<PriceActionCatalogEntry>()
                .Single(item => item.Id == "session.metrics");
            Dispatcher.UIThread.RunJobs();
            SetNumericParameter(parameters, "previousSessions", 3);
            manager.FindControl<Button>("AddConfigurationButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PriceActionWorkspaceConfiguration session = Assert.Single(store.Items);
            Assert.Equal(3, Assert.IsType<int>(session.Parameters["previousSessions"]));

            catalog.SelectedItem = catalog.ItemsSource!.Cast<PriceActionCatalogEntry>()
                .Single(item => item.Id == "pivot.reversal");
            Dispatcher.UIThread.RunJobs();
            SetNumericParameter(parameters, "reversalAmount", 5.5m);
            manager.FindControl<Button>("AddConfigurationButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PriceActionWorkspaceConfiguration pivot = store.Items.Single(item =>
                item.CatalogId == "pivot.reversal");
            Assert.Equal(5.5m, Assert.IsType<decimal>(pivot.Parameters["reversalAmount"]));
        }
        finally
        {
            manager.Close();
        }
    }

    private static PriceActionWorkspaceConfiguration Add(
        PriceActionConfigurationStore store,
        IReadOnlyList<PriceActionCatalogEntry> catalog,
        string id)
    {
        PriceActionCatalogEntry entry = catalog.First(item => item.Id == id);
        return store.Add(
            entry,
            entry.Parameters.ToDictionary(item => item.Key, item => item.DefaultValue),
            entry.DefaultDisplay);
    }

    private static void Feed(
        PriceActionWorkspaceRuntime runtime,
        int index,
        decimal open,
        decimal high,
        decimal low,
        decimal close)
    {
        long scale = MarketDataFormat.FixedPointScale;
        runtime.OnCandle(
            index * MarketDataFormat.NanosecondsPerMinute,
            decimal.ToInt64(open * scale),
            decimal.ToInt64(high * scale),
            decimal.ToInt64(low * scale),
            decimal.ToInt64(close * scale),
            1,
            0,
            scale);
    }

    private static void SetNumericParameter(
        StackPanel panel,
        string key,
        decimal value)
    {
        Grid row = panel.Children.OfType<Grid>().Single(candidate =>
            candidate.Children.OfType<TextBlock>().Any(label => label.Text == key));
        row.Children.OfType<NumericUpDown>().Single().Value = value;
    }
}
