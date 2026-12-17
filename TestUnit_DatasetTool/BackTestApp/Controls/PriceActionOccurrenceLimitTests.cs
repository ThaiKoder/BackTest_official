using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;
using MarketData.Core.PriceAction;
using System.Text.Json;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class PriceActionOccurrenceLimitTests
{
    private const long Minute = 60 * MarketDataFormat.NanosecondsPerSecond;
    private static readonly int[] BullishRanks = [0, 1, 3, 4, 6, 7, 9, 10];
    private const int BarCount = 12;

    private static PriceActionCandle Candle(int rank, bool bullish) =>
        new(rank * Minute, 100, 110, 90, bullish ? 105 : 95, 10);

    private static PriceActionCandle[] Series() =>
        Enumerable.Range(0, BarCount).Select(i => Candle(i, BullishRanks.Contains(i))).ToArray();

    // A bullish candle is a detection. Each detection yields the requested drawings.
    private static PatternDocument Pattern(string name, int rectangles, int lines, bool bullishOnly = true)
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var id = doc.Sequence.Candles.Single().Id;
        var rule = PatternRule.Group([new(Guid.NewGuid(), new(id, new(Close), ">", new(Open)), [])]);
        var drawings = new List<PatternRectangle>();
        for (int i = 0; i < rectangles; i++)
            drawings.Add(new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, 0, 1,
                new(id, CandleCharacteristic.High), new(id, CandleCharacteristic.Low))
            { Options = new() { Width = WidthMode.OpenRight } });
        for (int i = 0; i < lines; i++)
            drawings.Add(new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Top, 0, 0,
                new(id, CandleCharacteristic.High), new(Guid.Empty, CandleCharacteristic.Low))
            {
                Options = new()
                {
                    Kind = PatternDrawingKind.HorizontalLine, Width = WidthMode.OpenRight,
                    Style = new(ShowFill: false, Border: "#FFAA00", Thickness: 3)
                }
            });
        if (!bullishOnly) return doc with { Name = name, Rectangles = [.. drawings] };
        return doc with
        {
            Name = name, Conditions = rule,
            Sequence = PatternDocument.Link(doc.Sequence, rule), Rectangles = [.. drawings]
        };
    }

    private static PatternRectangleSession Fill(params PatternDocument[] documents)
    {
        var session = new PatternRectangleSession(Minute);
        foreach (var document in documents) session.Configure(document);
        foreach (var bar in Series()) session.Append(bar);
        return session;
    }

    // Every drawing of the occurrences shown by a limit, grouped by occurrence rank.
    private static SortedDictionary<int, int> Shown(PatternRectangleRuntime runtime, int? limit)
    {
        var shown = new SortedDictionary<int, int>();
        int first = runtime.Occurrences.FirstDisplayed(limit);
        foreach (var layer in runtime.Layers.Values)
            layer.Visible(0, 1000 * Minute, item => shown[item.N] = shown.GetValueOrDefault(item.N) + 1, first);
        return shown;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(5, 5)]
    [InlineData(100, 8)]
    public void Limit_CountsOccurrencesAndKeepsEveryDrawingOfTheLastOnes(int limit, int expected)
    {
        var runtime = Fill(Pattern("Trois dessins", 2, 1)).Patterns.Values.Single();
        var shown = Shown(runtime, limit);
        Assert.Equal(BullishRanks.TakeLast(expected), shown.Keys);
        Assert.All(shown.Values, drawings => Assert.Equal(3, drawings));
        Assert.Equal(expected * 3, shown.Values.Sum());
    }

    [Fact]
    public void Limit_AppliesToSingleRectangleAndToRectanglesWithLines()
    {
        var one = Fill(Pattern("Un", 1, 0)).Patterns.Values.Single();
        Assert.Equal(3, Shown(one, 3).Values.Sum());
        var mixed = Fill(Pattern("Mixte", 2, 3)).Patterns.Values.Single();
        var shown = Shown(mixed, 3);
        Assert.Equal(15, shown.Values.Sum());
        Assert.Equal(BullishRanks.TakeLast(3), shown.Keys);
    }

    [Fact]
    public void PatternWithoutDrawing_IsDetectedAndLimitedLikeAnyIndicator()
    {
        // Scenario A: a candle pattern without rectangle or line (a Doji, here a bullish candle) is an indicator.
        var runtime = Fill(Pattern("Sans dessin", 0, 0)).Patterns.Values.Single();
        Assert.Empty(runtime.Layers);
        Assert.Equal(BullishRanks, runtime.Occurrences.Ranks);
        Assert.Equal(BullishRanks[^3], runtime.Occurrences.FirstDisplayed(3));
        Assert.Equal(BullishRanks[^1] * Minute, runtime.Bar(BullishRanks[^1]).TimestampNanoseconds);

        using var data = new TemporaryBinaryDataset();
        var store = new PatternDefinitionStore(data.DirectoryPath);
        var document = Pattern("Sans dessin", 0, 0);
        document.Save(store);
        Assert.Contains(store.Catalog(out int invalid), item => item.Id == document.Sequence.Id);
        Assert.Equal(0, invalid);
        Assert.Empty(store.LoadIndicator(document.Sequence.Id).Rectangles);
    }

    [Fact]
    public void Unlimited_ShowsEveryOccurrence()
    {
        var runtime = Fill(Pattern("Tout", 2, 1)).Patterns.Values.Single();
        Assert.Equal(BullishRanks, Shown(runtime, null).Keys);
        Assert.Equal(0, runtime.Occurrences.FirstDisplayed(null));
    }

    [Fact]
    public void Limit_DoesNotChangeDetectionsOrStoredLayers()
    {
        var runtime = Fill(Pattern("Détections", 2, 1)).Patterns.Values.Single();
        long detections = runtime.Metrics.Detections;
        foreach (int? limit in new int?[] { null, 1, 3, 100 })
        {
            Shown(runtime, limit);
            Assert.Equal(detections, runtime.Metrics.Detections);
            Assert.Equal(BullishRanks, runtime.Occurrences.Ranks);
            Assert.All(runtime.Layers.Values, layer => Assert.Equal(BullishRanks.Length, layer.Items.Count));
        }
    }

    [Fact]
    public void Patterns_KeepIndependentLimits()
    {
        var a = Pattern("A", 1, 0);
        var b = Pattern("B", 2, 0);
        var session = Fill(a, b);
        var first = session.Patterns[a.Sequence.Id];
        var second = session.Patterns[b.Sequence.Id];
        Assert.Equal(3, Shown(first, 3).Count);
        Assert.Equal(5, Shown(second, 5).Count);
        Assert.Equal(BullishRanks.Length, Shown(second, null).Count);
        Assert.Equal(10, Shown(second, 5).Values.Sum());
    }

    [Fact]
    public void ChangingTheLimitRestoresOlderOccurrencesWithoutRecalculation()
    {
        var runtime = Fill(Pattern("Dynamique", 1, 1)).Patterns.Values.Single();
        long geometries = runtime.Metrics.Geometries;
        Assert.Equal(BullishRanks.TakeLast(1), Shown(runtime, 1).Keys);
        Assert.Equal(BullishRanks, Shown(runtime, null).Keys);
        Assert.Equal(BullishRanks.TakeLast(3), Shown(runtime, 3).Keys);
        Assert.Equal(BullishRanks.TakeLast(6), Shown(runtime, 6).Keys);
        Assert.Equal(BullishRanks.TakeLast(1), Shown(runtime, 1).Keys);
        Assert.Equal(geometries, runtime.Metrics.Geometries);
    }

    [Fact]
    public void Replay_UsesTheLastOccurrencesAvailableAtTheCurrentPosition()
    {
        var series = Series();
        var doc = Pattern("Replay", 1, 0);
        var session = Fill(doc);
        var runtime = session.Patterns.Values.Single();
        Assert.Equal([6, 7, 9, 10], Shown(runtime, 4).Keys);
        session.Sync(0, 7, i => series[i], false);
        Assert.Equal([1, 3, 4, 6], Shown(runtime, 4).Keys);
        Assert.DoesNotContain(runtime.Occurrences.Ranks, rank => rank >= 7);
        session.Sync(0, 3, i => series[i], false);
        Assert.Equal([0, 1], Shown(runtime, 4).Keys);
        for (int i = 3; i < BarCount; i++) session.Append(series[i]);
        Assert.Equal([6, 7, 9, 10], Shown(runtime, 4).Keys);
        Assert.Equal(BullishRanks, runtime.Occurrences.Ranks);
    }

    [Fact]
    public void Recalculation_KeepsTheSameOccurrencesWithoutDuplicates()
    {
        var doc = Pattern("Stable", 2, 1);
        var session = Fill(doc);
        var runtime = session.Patterns.Values.Single();
        var before = runtime.Occurrences.Ranks.ToArray();
        for (int i = 0; i < 3; i++) session.Configure(doc);
        Assert.Equal(before, runtime.Occurrences.Ranks);
        Assert.Equal(before, Shown(runtime, null).Keys);
    }

    [Fact]
    public void OccurrenceLog_RejectsInvalidLimitsAndDisorder()
    {
        var log = new PatternOccurrenceLog();
        log.Add(2);
        log.Add(5);
        Assert.Throws<InvalidOperationException>(() => log.Add(5));
        Assert.Throws<InvalidDataException>(() => log.FirstDisplayed(0));
        Assert.Throws<InvalidDataException>(() => PatternOccurrenceLog.Validate(-1));
        Assert.Equal(0, log.FirstDisplayed(2));
        Assert.Equal(5, log.FirstDisplayed(1));
        log.Add(9);
        Assert.Equal(5, log.FirstDisplayed(2));
        Assert.Equal(0, log.FirstDisplayed(3));
        log.Rewind(5);
        Assert.Equal([2], log.Ranks);
        log.Clear();
        Assert.Equal(0, log.Count);
    }

    [Fact]
    public void Instances_PersistTheLimitAndOldFilesStayUnlimited()
    {
        using var data = new TemporaryBinaryDataset();
        var store = new PatternDefinitionStore(data.DirectoryPath);
        var limited = new PatternInstance(Guid.NewGuid(), Guid.NewGuid(), true, 7);
        var unlimited = new PatternInstance(Guid.NewGuid(), Guid.NewGuid(), false);
        store.SaveChart(0, [limited, unlimited]);
        Assert.Equal([limited, unlimited], store.ReadChart(0));
        Assert.Null(store.ReadChart(0)[1].MaxOccurrences);

        var directory = Path.Combine(data.DirectoryPath, "Patterns");
        string old = JsonSerializer.Serialize(new[]
        {
            new { definitionId = Guid.NewGuid(), instanceId = Guid.NewGuid(), visible = true }
        });
        File.WriteAllText(Path.Combine(directory, "chart-1.json"), old);
        Assert.Null(Assert.Single(store.ReadChart(1)).MaxOccurrences);

        store.SaveChart(2, [limited with { MaxOccurrences = 0 }]);
        Assert.Throws<InvalidDataException>(() => store.ReadChart(2));
    }

    [AvaloniaFact]
    public void Chart_DrawsOnlyTheLimitedOccurrencesAndKeepsThePreferenceAfterRestart()
    {
        using var data = new TemporaryBinaryDataset();
        var records = data.WriteNavigationDataset(1, 30);
        var store = new PatternDefinitionStore(data.DirectoryPath);
        var doc = Pattern("Rendu", 2, 1, bullishOnly: false);
        doc.Save(store);
        var id = doc.Sequence.Id;
        using var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        var window = new Window { Content = chart, Width = 1000, Height = 640 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            // Prices of the navigation dataset are tiny fixed-point values (about 1e-5).
            chart.Test_SetViewState(records[10].Ts / 1e9, 1, records[10].Open / 1e9, 1e-9);
            using (var warmup = new DrawingGroup().Open()) chart.Render(warmup);
            using (var indicators = new PatternChartIndicators(chart, store))
            {
                var runtime = indicators.Add(id);
                long Drawn()
                {
                    long before = runtime.Metrics.Drawn;
                    using var context = new DrawingGroup().Open();
                    chart.Render(context);
                    return runtime.Metrics.Drawn - before;
                }
                long all = Drawn();
                Assert.True(all > 0);
                int total = runtime.Occurrences.Count;
                Assert.True(total > 3);
                indicators.SetMaxOccurrences(id, 3);
                long limited = Drawn();
                Assert.True(limited < all);
                Assert.Equal(total, runtime.Occurrences.Count);
                Assert.Equal(3, store.ReadChart(0).Single().MaxOccurrences);
                indicators.SetMaxOccurrences(id, null);
                Assert.Equal(all, Drawn());
                indicators.SetMaxOccurrences(id, 3);
                Assert.Throws<InvalidDataException>(() => indicators.SetMaxOccurrences(id, 0));
            }
            using var reopened = new PatternChartIndicators(chart, store);
            Assert.Equal(3, reopened.Instances[id].MaxOccurrences);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Picker_ExposesUnlimitedAndCustomLimitPerActivePattern()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(1, 30);
        var store = new PatternDefinitionStore(data.DirectoryPath);
        var doc = Pattern("Réglage", 1, 0, bullishOnly: false);
        doc.Save(store);
        var id = doc.Sequence.Id;
        using var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        using var indicators = new PatternChartIndicators(chart, store);
        var picker = new PatternIndicatorPicker(store, indicators, _ => { });
        var window = new Window { Content = picker, Width = 400, Height = 300 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(picker.GetLogicalDescendants().OfType<NumericUpDown>());
            indicators.Add(id);
            Dispatcher.UIThread.RunJobs();
            var mode = picker.GetLogicalDescendants().OfType<ComboBox>().Single();
            var count = picker.GetLogicalDescendants().OfType<NumericUpDown>().Single();
            Assert.Equal(0, mode.SelectedIndex);
            Assert.False(count.IsVisible);
            Assert.Null(indicators.Instances[id].MaxOccurrences);
            mode.SelectedIndex = 1;
            Assert.True(count.IsVisible);
            Assert.Equal(3, indicators.Instances[id].MaxOccurrences);
            count.Value = 12;
            Assert.Equal(12, indicators.Instances[id].MaxOccurrences);
            Assert.Same(count, picker.GetLogicalDescendants().OfType<NumericUpDown>().Single());
            mode.SelectedIndex = 0;
            Assert.False(count.IsVisible);
            Assert.Null(indicators.Instances[id].MaxOccurrences);
        }
        finally { window.Close(); }
    }
}
