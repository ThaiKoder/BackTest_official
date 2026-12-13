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
using System.Diagnostics;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class PriceActionBuilderPhaseTests
{
    [AvaloniaFact]
    public void ManagerCreatesAndDuplicatesNamedBooleanFilters()
    {
        var store = new PriceActionConfigurationStore();
        var manager = new PriceActionManagerWindow(store);
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            manager.FindControl<Button>("NewFilterButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PriceActionWorkspaceConfiguration filter = Assert.Single(store.Items);
            Assert.Equal("preset.boolean.named", filter.CatalogId);
            manager.FindControl<Button>("DuplicateFilterButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, store.Items.Count);
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void NamedBooleanFilterDuplicationKeepsConditionAndDeletionProtectsDependents()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration comparison = Add(store, catalog, "operator.comparison");
        PriceActionWorkspaceConfiguration filter = Add(store, catalog, "preset.boolean.named");
        PriceActionWorkspaceConfiguration logical = Add(store, catalog, "operator.logical.not");
        store.AddConnection(new PriceActionWorkspaceConnection(
            comparison.Id, "result", filter.Id, "condition"), catalog);
        store.AddConnection(new PriceActionWorkspaceConnection(
            filter.Id, "result", logical.Id, "value"), catalog);

        Assert.Throws<InvalidOperationException>(() => store.Remove(filter.Id));
        PriceActionWorkspaceConfiguration duplicate = store.Duplicate(filter.Id);

        PriceActionWorkspaceConnection copied = Assert.Single(store.Connections, connection =>
            connection.TargetConfigurationId == duplicate.Id);
        Assert.Equal(comparison.Id, copied.SourceConfigurationId);
        Assert.Equal("condition", copied.TargetInputKey);
    }

    [Theory]
    [InlineData(CommonMathematicalPreset.Range, 25)]
    [InlineData(CommonMathematicalPreset.Body, 10)]
    [InlineData(CommonMathematicalPreset.BodyHigh, 110)]
    [InlineData(CommonMathematicalPreset.BodyLow, 100)]
    [InlineData(CommonMathematicalPreset.UpperWick, 5)]
    [InlineData(CommonMathematicalPreset.LowerWick, 10)]
    [InlineData(CommonMathematicalPreset.Midpoint, 102.5)]
    [InlineData(CommonMathematicalPreset.BodyMidpoint, 105)]
    [InlineData(CommonMathematicalPreset.TotalWicks, 15)]
    [InlineData(CommonMathematicalPreset.BodyPercentage, 40)]
    [InlineData(CommonMathematicalPreset.UpperWickPercentage, 20)]
    [InlineData(CommonMathematicalPreset.LowerWickPercentage, 40)]
    [InlineData(CommonMathematicalPreset.UpperWickToBodyRatio, 0.5)]
    [InlineData(CommonMathematicalPreset.LowerWickToBodyRatio, 1)]
    [InlineData(CommonMathematicalPreset.ClosePosition, 80)]
    [InlineData(CommonMathematicalPreset.OpenPosition, 40)]
    [InlineData(CommonMathematicalPreset.Direction, 1)]
    public void CommonMathematicalPresetTemplatesBuildEditableExecutableGraphs(
        CommonMathematicalPreset template,
        double expected)
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration preset =
            PriceActionMathematicalPresetTemplates.Add(store, catalog, template);

        PriceActionWorkspaceValidator.ValidateOrThrow(
            store.Items, store.Connections, catalog, requireCompleteInputs: true);
        Assert.All(store.Items, item => Assert.False(item.Display.IsVisible));
        Assert.Equal(template.ToString(), preset.Name);

        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();
        var builder = new IndicatorGraphBuilder();
        foreach (PriceActionWorkspaceConfiguration item in store.Items)
        {
            builder.Add(item.Id, registry.Create(item.CatalogId), item.Parameters);
        }
        foreach (PriceActionWorkspaceConnection connection in store.Connections)
        {
            builder.Connect(
                connection.SourceConfigurationId,
                connection.SourceOutputKey,
                connection.TargetConfigurationId,
                connection.TargetInputKey);
        }
        IndicatorGraph graph = builder.Build(new IndicatorInitializationContext(
            "test", 0.25m, TimeSpan.FromMinutes(1), new Dictionary<string, object?>()));

        IndicatorGraphResult result = graph.Update(
            1, 0, new PriceActionCandle(1, 100, 115, 90, 110, 1));

        Assert.Equal(
            (decimal)expected,
            result.NodeResults[preset.Id].Outputs["result"]
                .Require<decimal>(IndicatorValueType.Number));
    }

    [Theory]
    [InlineData(CommonMathematicalPreset.AverageBody, 7.5)]
    [InlineData(CommonMathematicalPreset.AverageRange, 18.5)]
    [InlineData(CommonMathematicalPreset.RelativeBodySize, 0.6666666666666666)]
    [InlineData(CommonMathematicalPreset.RelativeRangeSize, 0.6486486486486487)]
    [InlineData(CommonMathematicalPreset.TrueRange, 20)]
    [InlineData(CommonMathematicalPreset.ATR, 22.5)]
    public void HistoricalMathematicalPresetTemplatesUseOnlyPastAndCurrentCandles(
        CommonMathematicalPreset template,
        double expected)
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration preset =
            PriceActionMathematicalPresetTemplates.Add(store, catalog, template);
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();
        var builder = new IndicatorGraphBuilder();
        foreach (PriceActionWorkspaceConfiguration item in store.Items)
        {
            builder.Add(item.Id, registry.Create(item.CatalogId), item.Parameters);
        }
        foreach (PriceActionWorkspaceConnection connection in store.Connections)
        {
            builder.Connect(
                connection.SourceConfigurationId,
                connection.SourceOutputKey,
                connection.TargetConfigurationId,
                connection.TargetInputKey);
        }
        IndicatorGraph graph = builder.Build(new IndicatorInitializationContext(
            "test", 0.25m, TimeSpan.FromMinutes(1), new Dictionary<string, object?>()));
        graph.Update(1, 0, new PriceActionCandle(1, 100, 115, 90, 110, 1));

        IndicatorGraphResult result = graph.Update(
            2, 1, new PriceActionCandle(2, 120, 130, 118, 125, 1));

        decimal actual = result.NodeResults[preset.Id].Outputs["result"]
            .Require<decimal>(IndicatorValueType.Number);
        Assert.Equal((decimal)expected, actual, 12);
        if (template != CommonMathematicalPreset.TrueRange)
        {
            Assert.Contains(store.Items, item =>
                item.CatalogId == "window.number.rolling" &&
                item.Parameters.TryGetValue("lookback", out object? lookback) &&
                Equals(lookback, 14));
        }
    }

    [AvaloniaFact]
    public void ManagerCanAddAnEditableCommonMathematicalPreset()
    {
        var store = new PriceActionConfigurationStore();
        var manager = new PriceActionManagerWindow(store);
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            manager.FindControl<ComboBox>("CommonMathPresetTemplateCombo")!.SelectedItem =
                CommonMathematicalPreset.UpperWickPercentage;
            manager.FindControl<Button>("AddCommonMathPresetButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PriceActionWorkspaceConfiguration preset = Assert.Single(
                store.Items, item => item.CatalogId == "preset.numeric.named");
            Assert.Equal("UpperWickPercentage", preset.Name);
            Assert.True(store.Items.Count > 2);
            Assert.Contains(store.Connections, item =>
                item.TargetConfigurationId == preset.Id && item.TargetInputKey == "expression");
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void NamedMathematicalPresetDuplicationKeepsExpressionAndDeletionProtectsDependents()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration constant = Add(store, catalog, "source.number.constant");
        PriceActionWorkspaceConfiguration preset = Add(store, catalog, "preset.numeric.named");
        PriceActionWorkspaceConfiguration comparison = Add(store, catalog, "operator.comparison");
        store.AddConnection(new PriceActionWorkspaceConnection(
            constant.Id, "value", preset.Id, "expression"), catalog);
        store.AddConnection(new PriceActionWorkspaceConnection(
            preset.Id, "result", comparison.Id, "left"), catalog);

        InvalidOperationException used = Assert.Throws<InvalidOperationException>(() =>
            store.Remove(preset.Id));
        PriceActionWorkspaceConfiguration duplicate = store.Duplicate(preset.Id);

        Assert.Contains("still used", used.Message);
        Assert.NotEqual(preset.Id, duplicate.Id);
        PriceActionWorkspaceConnection copied = Assert.Single(store.Connections, connection =>
            connection.TargetConfigurationId == duplicate.Id);
        Assert.Equal(constant.Id, copied.SourceConfigurationId);
        Assert.Equal("expression", copied.TargetInputKey);
        Assert.True(store.Remove(duplicate.Id));
    }

    [AvaloniaFact]
    public void ManagerCreatesEditsDuplicatesAndDeletesNamedMathematicalPresets()
    {
        var store = new PriceActionConfigurationStore();
        var manager = new PriceActionManagerWindow(store);
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            Button create = manager.FindControl<Button>("NewMathPresetButton")!;
            ListBox presets = manager.FindControl<ListBox>("MathPresetList")!;

            create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PriceActionWorkspaceConfiguration created = Assert.Single(store.Items);
            Assert.Equal("preset.numeric.named", created.CatalogId);
            Assert.False(created.Display.IsVisible);
            Assert.Equal(created.Id,
                Assert.IsType<PriceActionWorkspaceConfiguration>(presets.SelectedItem).Id);

            manager.FindControl<TextBox>("NodeNameBox")!.Text = "Editable Body";
            manager.FindControl<Button>("UpdateConfigurationButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Editable Body", Assert.Single(store.Items).Name);

            presets.SelectedItem = Assert.Single(store.Items);
            manager.FindControl<Button>("DuplicateMathPresetButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, store.Items.Count);
            Assert.Equal(2, presets.ItemCount);

            manager.FindControl<Button>("DeleteMathPresetButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Single(store.Items);
        }
        finally
        {
            manager.Close();
        }
    }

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
            Assert.NotNull(manager.FindControl<Button>("SaveWorkspaceAsNewButton"));
            Assert.NotNull(manager.FindControl<TextBox>("NodeNameBox"));
            Assert.NotNull(manager.FindControl<TextBox>("DisplayTextBox"));
            Assert.NotNull(manager.FindControl<ComboBox>("DisplayOutputCombo"));
            Assert.NotNull(manager.FindControl<NumericUpDown>("DisplayLengthBarsInput"));
            Assert.NotNull(manager.FindControl<NumericUpDown>("DisplayHistoryLimitInput"));
        }
        finally
        {
            manager.Close();
        }
    }

    [Fact]
    public void Runtime_PublishesOneStableCustomSessionZone_WithOptionalBarLength()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        PriceActionCatalogEntry entry = catalog.Single(item => item.Id == "session.metrics");
        Assert.Equal(SessionOutputKeys.Zone, entry.DefaultDisplay.OutputKey);
        Assert.Equal(IndicatorDisplayKind.Zone, entry.DefaultDisplay.Kind);
        Assert.Equal(GapOutputKeys.Zone, catalog.Single(item =>
            item.Id == "gap.detect_and_track").DefaultDisplay.OutputKey);
        var parameters = entry.Parameters.ToDictionary(item => item.Key, item => item.DefaultValue);
        parameters["name"] = "UTC custom";
        parameters["start"] = new TimeOnly(9, 0);
        parameters["end"] = new TimeOnly(10, 0);
        parameters["activeDays"] = Enum.GetValues<DayOfWeek>();
        parameters["timeZoneId"] = "UTC";
        parameters["kind"] = MarketSessionKind.Custom;
        parameters["previousSessions"] = 1;
        parameters["calendarId"] = "weekday";
        IndicatorDisplayConfiguration display = entry.DefaultDisplay with { LengthBars = 2 };
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration configuration = store.Add(entry, parameters, display);
        var adapter = new PriceActionGraphIndicatorAdapter(configuration.Name, display);
        var runtime = new PriceActionWorkspaceRuntime();
        runtime.Configure(
            store.Items,
            store.Connections,
            catalog,
            new Dictionary<Guid, PriceActionGraphIndicatorAdapter> { [configuration.Id] = adapter },
            TimeSpan.FromMinutes(1));
        long start = Timestamp(2026, 12, 7, 9, 0);

        FeedAt(runtime, start, 100, 102, 99, 101);
        FeedAt(runtime, start + MarketDataFormat.NanosecondsPerMinute, 101, 105, 98, 104);
        FeedAt(runtime, Timestamp(2026, 12, 7, 10, 0), 104, 106, 103, 105);

        PriceActionRenderItem zone = Assert.Single(adapter.Test_VisibleItems);
        Assert.NotNull(zone.Identity);
        Assert.Equal(2, zone.Points.Count);
        Assert.Equal(start, zone.Points[0].TimestampNanoseconds);
        Assert.Equal(start + (2 * MarketDataFormat.NanosecondsPerMinute),
            zone.Points[1].TimestampNanoseconds);
        Assert.Equal(105, zone.Points[0].Price);
        Assert.Equal(98, zone.Points[1].Price);
    }

    [Fact]
    public void Runtime_LongHistory_IsIncrementalAndBoundedByDisplayConfiguration()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        Assert.Same(catalog, PriceActionWorkspaceCatalog.CreateDefault());
        PriceActionCatalogEntry entry = catalog.Single(item => item.Id == "candle.metrics");
        IndicatorDisplayConfiguration display = entry.DefaultDisplay with
        {
            OutputKey = CandleMetricKeys.Body,
            Kind = IndicatorDisplayKind.NumericSeries,
            HistoryLimit = 64
        };
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration configuration = store.Add(entry, new Dictionary<string, object?>(), display);
        var adapter = new PriceActionGraphIndicatorAdapter(configuration.Name, display);
        var runtime = new PriceActionWorkspaceRuntime();
        runtime.Configure(
            store.Items,
            store.Connections,
            catalog,
            new Dictionary<Guid, PriceActionGraphIndicatorAdapter> { [configuration.Id] = adapter },
            TimeSpan.FromMinutes(1));
        var stopwatch = Stopwatch.StartNew();

        for (int index = 0; index < 20_000; index++)
        {
            decimal open = 100 + (index % 10);
            Feed(runtime, index, open, open + 2, open - 1, open + 1);
        }
        stopwatch.Stop();

        Assert.Equal(20_000, runtime.Preview.ProcessedCandles);
        Assert.Equal(64, adapter.Test_VisibleItemCount);
        Assert.Equal(1, runtime.Preview.CalculationCount);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10),
            $"20,000 incremental updates took {stopwatch.Elapsed}.");
    }

    [Fact]
    public void Runtime_GapDefaultOutputPublishesAndUpdatesOneZoneIdentity()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        PriceActionCatalogEntry entry = catalog.Single(item => item.Id == "gap.detect_and_track");
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration configuration = store.Add(
            entry,
            new Dictionary<string, object?> { ["minimumSize"] = 1m },
            entry.DefaultDisplay);
        var adapter = new PriceActionGraphIndicatorAdapter(configuration.Name, entry.DefaultDisplay);
        var runtime = new PriceActionWorkspaceRuntime();
        runtime.Configure(
            store.Items,
            store.Connections,
            catalog,
            new Dictionary<Guid, PriceActionGraphIndicatorAdapter> { [configuration.Id] = adapter },
            TimeSpan.FromMinutes(1));

        Feed(runtime, 0, 100, 101, 99, 100);
        Feed(runtime, 1, 105, 106, 104, 105);
        PriceActionRenderItem created = Assert.Single(adapter.Test_VisibleItems);
        Feed(runtime, 2, 106, 108, 104, 107);
        PriceActionRenderItem updated = Assert.Single(adapter.Test_VisibleItems);

        Assert.Equal(created.Identity, updated.Identity);
        Assert.Equal(104, updated.Points[0].Price);
        Assert.Equal(101, updated.Points[1].Price);
        Assert.Equal(2 * MarketDataFormat.NanosecondsPerMinute,
            updated.Points[1].TimestampNanoseconds);
    }

    [Fact]
    public void Runtime_ReplayIsDeterministicAndCorrectionRemovesObsoleteHigherHigh()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        PriceActionCatalogEntry entry = catalog.Single(item =>
            item.Id == "structure.hh.standard.v1");
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration configuration = store.Add(
            entry,
            new Dictionary<string, object?>(),
            entry.DefaultDisplay);
        var adapter = new PriceActionGraphIndicatorAdapter(configuration.Name, entry.DefaultDisplay);
        var runtime = new PriceActionWorkspaceRuntime();
        runtime.Configure(
            store.Items,
            store.Connections,
            catalog,
            new Dictionary<Guid, PriceActionGraphIndicatorAdapter> { [configuration.Id] = adapter },
            TimeSpan.FromMinutes(1));
        decimal[] highs = [10, 12, 15, 12, 11, 10, 13, 17, 13, 12];
        decimal[] correctedHighs = [10, 12, 15, 12, 11, 10, 13, 14, 13, 12];
        decimal[] lows = [8, 9, 10, 9, 8, 7, 9, 11, 9, 8];

        FeedSeries(runtime, highs, lows);
        PriceActionRenderItem first = Assert.Single(adapter.Test_VisibleItems);
        runtime.Reset();
        FeedSeries(runtime, highs, lows);
        PriceActionRenderItem replayed = Assert.Single(adapter.Test_VisibleItems);

        Assert.Equal(first.Text, replayed.Text);
        Assert.Equal(first.Points.ToArray(), replayed.Points.ToArray());

        runtime.Reset();
        FeedSeries(runtime, correctedHighs, lows);

        Assert.Empty(adapter.Test_VisibleItems);
    }

    [AvaloniaFact]
    public void Studio_AllowsSelectingTheRenderedOutput()
    {
        var store = new PriceActionConfigurationStore();
        var manager = new PriceActionManagerWindow(store);
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            manager.Test_SelectCatalogEntry("gap.detect_and_track");
            Dispatcher.UIThread.RunJobs();
            ComboBox output = manager.FindControl<ComboBox>("DisplayOutputCombo")!;

            Assert.StartsWith("gap.zone", output.SelectedItem!.ToString(), StringComparison.Ordinal);
            Assert.Contains(output.ItemsSource!.Cast<object>(), item =>
                item.ToString()!.StartsWith("gap.fill_ratio", StringComparison.Ordinal));
            manager.FindControl<Button>("AddConfigurationButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(GapOutputKeys.Zone, Assert.Single(store.Items).Display.OutputKey);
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
            StackPanel parameters = manager.FindControl<StackPanel>("ParameterEditorPanel")!;

            manager.Test_SelectCatalogEntry("session.metrics");
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(
                parameters.Children.OfType<Grid>()
                    .SelectMany(row => row.Children.OfType<TextBlock>()),
                label => label.Text == "Session name");
            Assert.Equal(
                "Optional chart label",
                Avalonia.Automation.AutomationProperties.GetName(
                    manager.FindControl<TextBox>("DisplayTextBox")!));
            SetNumericParameter(parameters, "previousSessions", 3);
            manager.FindControl<Button>("AddConfigurationButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PriceActionWorkspaceConfiguration session = Assert.Single(store.Items);
            Assert.Equal(3, Assert.IsType<int>(session.Parameters["previousSessions"]));

            manager.Test_SelectCatalogEntry("pivot.reversal");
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

    private static long Timestamp(int year, int month, int day, int hour, int minute) =>
        checked((new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero).Ticks -
                 DateTimeOffset.UnixEpoch.Ticks) * 100);

    private static void FeedAt(
        PriceActionWorkspaceRuntime runtime,
        long timestamp,
        decimal open,
        decimal high,
        decimal low,
        decimal close)
    {
        long scale = MarketDataFormat.FixedPointScale;
        runtime.OnCandle(
            timestamp,
            decimal.ToInt64(open * scale),
            decimal.ToInt64(high * scale),
            decimal.ToInt64(low * scale),
            decimal.ToInt64(close * scale),
            1,
            0,
            scale);
    }

    private static void FeedSeries(
        PriceActionWorkspaceRuntime runtime,
        IReadOnlyList<decimal> highs,
        IReadOnlyList<decimal> lows)
    {
        for (int index = 0; index < highs.Count; index++)
        {
            Feed(runtime, index, lows[index] + 1, highs[index], lows[index], lows[index] + 1);
        }
    }
}
