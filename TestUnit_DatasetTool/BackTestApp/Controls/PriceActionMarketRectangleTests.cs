using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;
using MarketData.Core.PriceAction;
using System.Diagnostics;
using Xunit.Abstractions;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class PriceActionMarketRectangleTests(ITestOutputHelper output)
{
    private const long Minute = 60 * MarketDataFormat.NanosecondsPerSecond;
    [AvaloniaFact]
    public void BuilderMenuActivatesAndRemovesTheSelectedPattern()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(1, 8);
        using var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        var builder = new PriceActionPatternBuilderCanvas
        {
            MarketChart = () => chart,
            PatternStorage = new PatternDefinitionStore(data.DirectoryPath)
        };
        var window = new Window { Content = builder, Width = 1100, Height = 750 };
        Button Find(string name) => builder.FindControl<Button>(name)!;
        void Click(string name)
        {
            Find(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        void Choose(int index)
        {
            Click("MarketRectanglesButton");
            var menu = Find("MarketRectanglesButton").ContextMenu!;
            Assert.True(menu.IsOpen);
            var choice = Assert.IsType<MenuItem>(menu.Items[index]);
            Assert.True(choice.IsEnabled);
            choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Click("RectanglesButton");
            builder.FindControl<ComboBox>("WidthModeBox")!.SelectedIndex = (int)WidthMode.OpenRight;
            Click("ApplyRectangle");
            Click("MarketRectanglesButton");
            var menu = Find("MarketRectanglesButton").ContextMenu!;
            Assert.False(Assert.IsType<MenuItem>(menu.Items[0]).IsEnabled);
            menu.Close();
            Assert.Null(chart.RectangleSession);
            var name = builder.FindControl<TextBox>("PatternName")!;
            name.Text = "Rectangle";
            Click("SavePatternButton");
            Assert.True(string.IsNullOrEmpty(builder.FindControl<TextBlock>("MarketStatus")!.Text));
            Assert.Null(chart.RectangleSession);
            name.Text = "Brouillon";
            Choose(0);
            Assert.Equal(8, chart.RectangleSession!.Count);
            Assert.Equal("Rectangle", Assert.Single(chart.RectangleSession.Patterns).Value.Name);
            Click("SavePatternButton");
            Choose(0);
            Assert.Equal("Brouillon", Assert.Single(chart.RectangleSession.Patterns).Value.Name);
            Assert.Equal(8, Assert.Single(chart.RectangleSession.Patterns).Value.Metrics.Detections);
            Choose(1);
            Assert.Null(chart.RectangleSession);
            Assert.Single(builder.PatternStorage.LoadAll());
            Choose(0);
            Click("PatternsButton");
            var dialog = Assert.Single(window.OwnedWindows);
            void Press(string label)
            {
                dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, label))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            Press("Supprimer");
            Assert.Contains(dialog.GetLogicalDescendants().OfType<TextBlock>(),
                block => block.Text?.Contains("retirés du graphique") == true);
            Press("Annuler");
            Assert.NotNull(chart.RectangleSession);
            Press("Supprimer");
            Press("Confirmer");
            Assert.Null(chart.RectangleSession);
            Assert.Empty(builder.PatternStorage.LoadAll());
            Press("Fermer");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ClosedBarCostsAndRenderCounters()
    {
        using var data = new TemporaryBinaryDataset();
        var records = data.WriteNavigationDataset(1, 30);
        using var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        var window = new Window { Content = chart, Width = 1000, Height = 640 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            double center = records[10].Ts / 1e9;
            chart.Test_SetViewState(center, 1, 100, 0.1);
            static double Time(int count, Action action)
            {
                var timer = Stopwatch.StartNew();
                for (int i = 0; i < count; i++) action();
                return timer.Elapsed.TotalMicroseconds / count;
            }
            void Render()
            {
                using var context = new DrawingGroup().Open();
                chart.Render(context);
            }
            Render();
            output.WriteLine($"Baseline render (us) {Time(20, Render):F2}");
            foreach (int count in new[] { 100, 1000, 10000 })
            {
                var doc = Document(new() { Width = WidthMode.MinutesRight, Span = 2,
                    Height = HeightMode.OpenBoth });
                var other = Document();
                var rule = Compare(other.Sequence.Candles.Single().Id, new(Close), ">", new(InitialBottom));
                other = other with { Rectangles = [other.Rectangles[0] with
                {
                    Options = new() { Width = WidthMode.OpenRight,
                        Invalidations = [new(rule, true, false, false, null)] }
                }] };
                var runtime = chart.ApplyRectangles(doc);
                var follow = chart.ApplyRectangles(other);
                var session = chart.RectangleSession!;
                session.Sync(0, 0, _ => throw new Exception(), false);
                var metrics = runtime.Metrics;
                long created = metrics.Created, checks = follow.Metrics.Conditions;
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long retained = GC.GetTotalMemory(true);
                int index = 0;
                void AppendClosed()
                {
                    session.Append(Bar(index) with { TimestampNanoseconds = records[0].Ts + index * Minute });
                    index++;
                }
                double close = Time(count, AppendClosed);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
                long heap = GC.GetTotalMemory(true) - retained;
                Assert.Equal(count, metrics.Created - created);
                Assert.Equal(count - 1, follow.Metrics.Conditions - checks);
                long evaluated = metrics.Detections;
                var partial = Bar(count) with { IsClosed = false };
                double tick = Time(10000, () => session.Append(partial));
                Assert.Equal(evaluated, metrics.Detections);
                long geometries = metrics.Geometries;
                double render = Time(20, Render);
                Assert.Equal(geometries, metrics.Geometries);
                Assert.True(metrics.Drawn > 0);
                Assert.True(metrics.Drawn < 20 * count);
                AppendClosed();
                Assert.Equal(geometries + 1, metrics.Geometries);
                output.WriteLine($"n={count} close_us={close:F3} tick_us={tick:F4} render_us={render:F1} alloc={bytes} heap_delta={heap} draws={metrics.Drawn} checks={follow.Metrics.Conditions - checks}");
                chart.RemoveRectangles(doc.Sequence.Id);
                chart.RemoveRectangles(other.Sequence.Id);
            }
        }
        finally { window.Close(); }
    }
    private static PriceActionCandle Bar(int rank, decimal price = 100) =>
        new(rank * Minute, price, price + 8, price - 2, price + 5, 10);

    private static PatternDocument Document(RectangleOptions? options = null)
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var id = doc.Sequence.Candles.Single().Id;
        return doc with
        {
            Name = "Zone",
            Rectangles = [new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, 0, 1,
                new(id, CandleCharacteristic.High), new(id, CandleCharacteristic.Low))
                { Options = options ?? new() { Width = WidthMode.OpenRight } }]
        };
    }

    private static PatternRule Compare(Guid owner, PatternTerm left, string op, PatternTerm right) =>
        PatternRule.Group([new(Guid.NewGuid(), new(owner, left, op, right), [])]);

    [AvaloniaFact]
    public void EveryDetectionHasItsRectangle_WhenTheLevelsAreInvertedOrEqualOnTheMarket()
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var sequence = CandleSequencePreview.Create(1);
        doc = doc with
        {
            Name = "Écart", Sequence = sequence,
            Rectangles = [new PatternRectangle(Guid.NewGuid(), RectangleAnchors.TopLeftBottomRight, -1, 0,
                new(sequence.Candles[0].Id, CandleCharacteristic.High), new(sequence.Candles[1].Id, CandleCharacteristic.Low))]
        };
        var session = new PatternRectangleSession(Minute);
        var runtime = session.Configure(doc);
        // High - Low of the next bar: 108 > 98, then 108 < 118 (gap up), then 128 = 128.
        var series = new[] { Bar(0), Bar(1), Bar(2, 120), Bar(3, 130) };
        session.Sync(0, series.Length, i => series[i], true);
        var layer = runtime.Layers.Values.Single();
        Assert.Null(runtime.Metrics.Error);
        Assert.Equal(3, runtime.Occurrences.Ranks.Count);
        Assert.Equal([(108m, 98m), (118m, 108m), (128m, 128m)], layer.Items.Select(i => (i.State.Prices.Top!.Value, i.State.Prices.Bottom!.Value)));
    }

    [Fact]
    public void FormationGapsDuplicateTimesAndRewindOnlyTouchTheSuffix()
    {
        var session = new PatternRectangleSession(Minute);
        var runtime = session.Configure(Document(new() { Width = WidthMode.BarsRight, Span = 2 }));
        var layer = runtime.Layers.Values.Single();
        session.Append(Bar(0) with { IsClosed = false });
        Assert.Empty(layer.Items);
        var series = new[] { Bar(0), Bar(0, 110), Bar(100, 120), Bar(200, 125) };
        session.Sync(0, 2, i => series[i], true);
        var first = layer.Items[0];
        Assert.Equal(2, layer.Items.Count);
        Assert.True(first.State.Times.Right.Pending);
        Assert.Equal(Minute - 1, first.Confirmation);
        Assert.Equal(new RectanglePrices(108, 98, 108, 98), first.State.Prices);
        session.Sync(0, 2, i => series[i], true);
        Assert.Equal(2, runtime.Metrics.Geometries);
        session.Sync(0, 4, i => series[i], false);
        Assert.Equal(100 * Minute, first.State.Times.End.Time);
        Assert.Equal(200 * Minute, layer.Items[1].State.Times.End.Time);
        Assert.Equal(4, runtime.Metrics.Detections);
        Assert.Equal(4, runtime.Metrics.Geometries);
        series[2] = Bar(120, 130);
        session.Sync(0, 4, i => series[i], true);
        Assert.Equal(6, runtime.Metrics.Detections);
        Assert.Same(first, layer.Items[0]);
        Assert.Equal(120 * Minute, first.State.Times.End.Time);
        session.Sync(0, 1, i => series[i], false);
        Assert.Same(first, Assert.Single(layer.Items));
        Assert.True(first.State.Times.End.Pending);
        session.Sync(0, 4, i => series[i], false);
        Assert.Equal(120 * Minute, first.State.Times.End.Time);
    }

    [Fact]
    public void FollowUsesFixedNAndMovingMAndRestoresEarlierStates()
    {
        var session = new PatternRectangleSession(Minute);
        var doc = Document();
        var id = doc.Sequence.Candles.Single().Id;
        var stop = Compare(id, new(Close), "<", new(Low, FromN: true));
        var remove = Compare(id, new(Low), "<", new(InitialBottom));
        var options = new RectangleOptions
        {
            Width = WidthMode.MinutesRight, Span = 1,
            Right = new(ExtensionMode.Until, Condition: stop),
            Up = new(ExtensionMode.Open),
            Invalidations = [new(remove, false, false, true, new("#AA4400"))]
        };
        var runtime = session.Configure(doc with { Rectangles = [doc.Rectangles[0] with { Options = options }] });
        var layer = runtime.Layers.Values.Single();
        session.Append(Bar(0, 110));
        session.Append(Bar(1, 120));
        Assert.Null(layer.Items[0].State.Prices.Upper);
        session.Append(Bar(2, 110));
        Assert.False(layer.Items[0].State.StoppedRight);
        Assert.True(layer.Items[1].State.StoppedRight);
        Assert.Equal(2 * Minute, layer.Items[1].State.Times.End.Time);
        Assert.Equal(128, layer.Items[1].State.Prices.Upper);
        Assert.Equal("#AA4400", layer.Items[1].State.Override!.Fill);
        Assert.Null(layer.Items[2].State.Override);
        session.Sync(0, 2, _ => throw new Exception(), false);
        Assert.False(layer.Items[1].State.StoppedRight);
        Assert.Null(layer.Items[1].State.Override);
        session.Append(Bar(2, 140));
        Assert.False(layer.Items[1].State.StoppedRight);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RetroactiveGapAnchorsAreHiddenUntilNAndMatchHistoricalResults(bool bullish)
    {
        var doc = Document();
        var sequence = doc.Sequence.Resize(2);
        var owner = sequence.Candles[^1].Id;
        var old = sequence.Candles[0].Id;
        var detection = bullish
            ? Compare(owner, new(Low), ">", new(High, Offset: 2))
            : Compare(owner, new(High), "<", new(Low, Offset: 2));
        var invalidation = Compare(owner, new(Close), "<", new(High, FromN: true, Offset: 2));
        var drawing = doc.Rectangles.Single() with
        {
            Left = -2, Right = 0,
            Top = new(bullish ? owner : old, CandleCharacteristic.Low),
            Bottom = new(bullish ? old : owner, CandleCharacteristic.High),
            Options = new()
            {
                Right = new(ExtensionMode.Open),
                Invalidations = [new(invalidation, false, true, false, null)]
            }
        };
        doc = doc with { Sequence = PatternDocument.Link(sequence, detection), Conditions = detection, Rectangles = [drawing] };
        var bars = new[] { Bar(0), Bar(1), Bar(2, bullish ? 120 : 80), Bar(3, 90) };
        var session = new PatternRectangleSession(Minute);
        var runtime = session.Configure(doc);
        var layer = runtime.Layers.Values.Single();
        session.Sync(0, 2, i => bars[i], false);
        session.Append(bars[2] with { IsClosed = false });
        Assert.Empty(layer.Items);
        session.Append(bars[2]);
        var occurrence = Assert.Single(layer.Items);
        Assert.Equal(0, occurrence.State.Times.Left.Time);
        Assert.Equal(3 * Minute - 1, occurrence.Confirmation);
        Assert.True(occurrence.State.Times.End.Open);
        layer.Visible(-100 * Minute, -99 * Minute, _ => Assert.Fail("Rectangle hors plage dessiné."));
        session.Append(bars[3]);
        Assert.Equal(3 * Minute, occurrence.State.Times.End.Time);
        var historical = new PatternRectangleSession(Minute);
        foreach (var bar in bars) historical.Append(bar);
        var copy = historical.Configure(doc).Layers.Values.Single().Items[0];
        Assert.Equal(occurrence.State.Prices, copy.State.Prices);
        Assert.Equal(occurrence.State.Times, copy.State.Times);
        session.Sync(0, 2, i => bars[i], false);
        Assert.Empty(layer.Items);
    }

    [Fact]
    public void AbsoluteDateAndRealBarCountResolveAcrossSessionBreaks()
    {
        var doc = Document();
        var item = doc.Rectangles[0] with
        {
            LeftTime = new(DateTimeOffset.UnixEpoch.AddMinutes(2), null),
            Options = new() { Width = WidthMode.BarsRight, Span = 2,
                Right = new(ExtensionMode.Minutes, 30) }
        };
        var session = new PatternRectangleSession(Minute);
        var runtime = session.Configure(doc with { Rectangles = [item] });
        session.Append(Bar(0));
        var drawing = Assert.Single(runtime.Layers.Values.Single().Items);
        Assert.True(drawing.State.Times.End.Pending);
        session.Append(Bar(10));
        Assert.True(drawing.State.Times.End.Pending);
        session.Append(Bar(100));
        Assert.Equal(100 * Minute, drawing.State.Times.Right.Time);
        Assert.Equal(130 * Minute, drawing.State.Times.End.Time);
        Assert.Equal(3, runtime.Metrics.Geometries);
    }

    [Fact]
    public void ChangedStyleAndOneChangedDrawingReuseDetections()
    {
        var session = new PatternRectangleSession(Minute);
        var doc = Document();
        var first = doc.Rectangles[0];
        var second = first with { Id = Guid.NewGuid() };
        doc = doc with { Rectangles = [first, second] };
        var runtime = session.Configure(doc);
        session.Append(Bar(1));
        var existing = runtime.Layers[first.Id].Items[0];
        var styled = first with { Options = first.Options with { Style = new("#FFEE55") } };
        session.Configure(doc with { Rectangles = [styled, second] });
        Assert.Equal(2, runtime.Metrics.Geometries);
        Assert.Equal("#FFEE55", runtime.Layers[first.Id].Definition.Options.Style.Fill);
        session.Configure(doc with { Rectangles = [styled, second with { Options = new() { Height = HeightMode.OpenBoth } }] });
        Assert.Equal(1, runtime.Metrics.Detections);
        Assert.Equal(3, runtime.Metrics.Geometries);
        Assert.Same(existing, runtime.Layers[first.Id].Items[0]);
    }

    [Fact]
    public void ActualPricesDriveGeometryRulesAndDetectionWithoutPreviewValues()
    {
        var session = new PatternRectangleSession(Minute);
        var doc = Document();
        var id = doc.Sequence.Candles.Single().Id;
        var condition = Compare(id, new(Close), ">", new(Open));
        var range = doc.Presets.Single(p => p.Name == "Range").Id;
        var options = new RectangleOptions
        {
            Height = HeightMode.FormulaUp,
            Size = new(new(Constant, Value: 15), [new(Compare(id, new(High), ">", new(Constant, Value: 1000)),
                new(Multiply, new(Preset, Reference: range), new(Percent, Value: 50)))]),
            Right = new(ExtensionMode.Bars, 2), Up = new(ExtensionMode.Ticks, 10)
        };
        var runtime = session.Configure(doc with
        {
            Conditions = condition, Sequence = PatternDocument.Link(doc.Sequence, condition),
            Rectangles = [doc.Rectangles[0] with { Options = options }]
        });
        session.Append(Bar(0, 9999) with { IsClosed = false });
        session.Append(Bar(0) with { Close = 99 });
        session.Append(Bar(1, 5000));
        var item = Assert.Single(runtime.Layers.Values.Single().Items);
        Assert.Equal(new RectanglePrices(5003, 4998, 5005.5m, 4998), item.State.Prices);
        session.Append(Bar(2, 200));
        session.Append(Bar(4, 201));
        Assert.True(item.State.Times.End.Pending);
        session.Append(Bar(8, 202));
        Assert.Equal(8 * Minute, item.State.Times.End.Time);
    }

    [AvaloniaFact]
    public void ChartOnlyProcessesClosedRecordsOnceAndClipsDrawings()
    {
        using var data = new TemporaryBinaryDataset();
        var bars = data.WriteNavigationDataset(1, 30);
        using var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        chart.ConfigureReplay(data.DirectoryPath, "1m", 60);
        var window = new Window { Content = chart, Width = 1000, Height = 640 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Test_SetReplayCutoff(bars[0].Ts + Minute - 2);
            var doc = Document(new() { Width = WidthMode.BarsRight, Span = 3 });
            var runtime = chart.ApplyRectangles(doc);
            Assert.Equal(0, runtime.Metrics.Detections);
            chart.Test_SetReplayCutoff(bars[0].Ts + Minute - 1);
            Assert.Equal(1, runtime.Metrics.Detections);
            chart.Test_SetReplayCutoff(bars[1].Ts + 100);
            Assert.Equal(1, runtime.Metrics.Detections);
            chart.Test_SetReplayCutoff(bars[10].Ts + Minute - 1);
            Assert.Equal(11, runtime.Metrics.Geometries);
            double center = bars[5].Ts / 1e9;
            void Render(double time, double price = 10005)
            {
                chart.Test_SetViewState(time, 1, price / MarketDataFormat.FixedPointScale,
                    0.1d / MarketDataFormat.FixedPointScale);
                using var ctx = new DrawingGroup().Open();
                chart.Render(ctx);
            }
            Render(center);
            Assert.True(runtime.Metrics.Drawn > 0);
            long draws = runtime.Metrics.Drawn;
            Render(center, 20000);
            Assert.Equal(draws, runtime.Metrics.Drawn);
            Render(center);
            Assert.Equal(11, runtime.Metrics.Detections);
            chart.Test_SetReplayCutoff(bars[2].Ts);
            Assert.Equal(2, runtime.Layers.Values.Single().Items.Count);
            chart.RemoveRectangles(doc.Sequence.Id);
            Assert.Null(chart.RectangleSession);
        }
        finally { window.Close(); }
    }
}
