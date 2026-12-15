using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;
using MarketData.Core.PriceAction;

namespace DatasetToolTest.BackTestApp.Controls;

/// <summary>Chart instances computed in their own timeframe (multi-timeframe phases 5 and 6).</summary>
[Collection(CandleChartTestCollection.Name)]
public sealed class MultiTimeframeIndicatorTests
{
    private const long Minute = 60_000_000_000L;

    internal static PatternDocument Zone(string name)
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

    private sealed class Fixture : IDisposable
    {
        internal readonly TemporaryBinaryDataset Data = new();
        internal readonly IReadOnlyList<TemporaryBinaryDataset.Candle> Bars;
        internal readonly PatternDefinitionStore Store;
        internal readonly CandleChartControl Chart = new();
        internal readonly Window Window;
        internal readonly Guid Id;

        internal Fixture(int count = 120)
        {
            Bars = Data.WriteNavigationDataset(1, count);
            Store = PatternDefinitionStore.Shared(Path.Combine(Data.DirectoryPath, "studio"));
            var zone = Zone("Zone");
            zone.Save(Store);
            Id = zone.Sequence.Id;
            Chart.Test_SetDataDirectory(Data.DirectoryPath);
            Chart.Test_InitializeFilesAndCandlesMode();
            Chart.ConfigureReplay(Data.DirectoryPath, "1m", 60);
            Window = new Window { Content = Chart, Width = 1000, Height = 640 };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        internal PatternRectangleSession Fixed(int seconds) => Chart.FixedSession(seconds).Session!;

        internal long DrawnBy(PatternRectangleRuntime runtime)
        {
            long before = runtime.Metrics.Drawn;
            Chart.Test_SetViewState(Bars[30].Ts / 1e9, 1, Bars[30].Open / 1e9, 1e-9);
            using var context = new DrawingGroup().Open();
            Chart.Render(context);
            return runtime.Metrics.Drawn - before;
        }

        public void Dispose()
        {
            Window.Close();
            Chart.Dispose();
            Data.Dispose();
        }
    }

    [AvaloniaFact]
    public void StrategyInput_IsTheBaseSeriesUnderTheReplayCursor()
    {
        using var f = new Fixture();
        var all = f.Chart.CaptureClosedBaseHistory()!;
        Assert.Equal(f.Bars.Select(b => b.Ts), all.Select(b => b.TimestampNanoseconds));
        Assert.All(all, bar => Assert.True(bar.IsClosed));

        f.Chart.Test_SetReplayCutoff(f.Bars[49].Ts + Minute - 1);
        Assert.Equal(50, f.Chart.CaptureClosedBaseHistory()!.Count);
        // A bar still forming under the cursor is never part of the input.
        f.Chart.Test_SetReplayCutoff(f.Bars[20].Ts + Minute / 2);
        var back = f.Chart.CaptureClosedBaseHistory()!;
        Assert.Equal(20, back.Count);
        Assert.Equal(f.Bars[19].Close / (decimal)MarketDataFormat.FixedPointScale, back[^1].Close);
    }

    [AvaloniaFact]
    public void AFixedInstanceIsComputedOnItsOwnSeriesWithBusinessCoordinates()
    {
        using var f = new Fixture();
        using var indicators = new PatternChartIndicators(f.Chart, f.Store);
        indicators.Add(f.Id);
        var m15 = indicators.AddInstance(f.Id, 900);

        var session = f.Fixed(900);
        Assert.Null(f.Chart.FixedSession(900).Error);
        Assert.Equal(8, session.Count);
        var runtime = session.Patterns[f.Id];
        Assert.Equal(8, runtime.Occurrences.Count);
        // N − x and every price of the M15 pattern come from M15 bars, never from M1 bars.
        var second = runtime.Layers.Values.Single().Items[1].State;
        Assert.Equal(f.Bars[15].Ts, second.Times.Start.Time);
        Assert.Equal(f.Bars.Skip(15).Take(15).Max(b => b.High) / (decimal)MarketDataFormat.FixedPointScale, second.Prices.Upper);
        Assert.Equal(f.Bars.Skip(15).Take(15).Min(b => b.Low) / (decimal)MarketDataFormat.FixedPointScale, second.Prices.Lower);
        // The chart-following instance keeps its M1 detections.
        Assert.Equal(120, f.Chart.RectangleSession!.Patterns[f.Id].Occurrences.Count);
        Assert.True(f.DrawnBy(runtime) > 0);
        Assert.Equal(900, indicators.Find(m15.InstanceId)!.TimeframeSeconds);
    }

    [AvaloniaFact]
    public void AnOccurrenceAppearsInTheReplayOnlyOnceItsHigherBarHasClosed()
    {
        using var f = new Fixture();
        using var indicators = new PatternChartIndicators(f.Chart, f.Store);
        indicators.AddInstance(f.Id, 900);

        f.Chart.Test_SetReplayCutoff(f.Bars[0].Ts + 15 * Minute - 2);
        Assert.Equal(0, f.Fixed(900).Count);
        Assert.Empty(f.Fixed(900).Patterns[f.Id].Occurrences.Ranks);
        f.Chart.Test_SetReplayCutoff(f.Bars[0].Ts + 15 * Minute - 1);
        Assert.Equal(1, f.Fixed(900).Count);
        f.Chart.Test_SetReplayCutoff(f.Bars[0].Ts + 44 * Minute);
        Assert.Equal(2, f.Fixed(900).Count);
        // Step back: later bars and detections are forgotten, then rebuilt once.
        f.Chart.Test_SetReplayCutoff(f.Bars[0].Ts + 20 * Minute);
        Assert.Equal(1, f.Fixed(900).Patterns[f.Id].Occurrences.Count);
        f.Chart.Test_SetReplayCutoff(f.Bars[0].Ts + 120 * Minute - 1);
        Assert.Equal(8, f.Fixed(900).Patterns[f.Id].Occurrences.Count);
    }

    [AvaloniaFact]
    public void InstancesOfOneDefinitionKeepIndependentTimeframesLimitsAndLifetimes()
    {
        using var f = new Fixture();
        using var indicators = new PatternChartIndicators(f.Chart, f.Store);
        indicators.Add(f.Id);
        var chartInstance = indicators.Instances[f.Id];
        var m15 = indicators.AddInstance(f.Id, 900);
        var h1 = indicators.AddInstance(f.Id, 3_600);
        Assert.Equal(3, indicators.All.Count);
        Assert.Single(f.Store.LoadAll(), e => e.Id == f.Id);

        indicators.Configure(m15.InstanceId, new IndicatorSettings(true, 2, 900));
        Assert.Null(indicators.Find(chartInstance.InstanceId)!.MaxOccurrences);
        Assert.Null(indicators.Find(h1.InstanceId)!.MaxOccurrences);
        var runtime = f.Fixed(900).Patterns[f.Id];
        Assert.Equal(6, runtime.Occurrences.FirstDisplayed(2));
        Assert.Equal(8, runtime.Occurrences.Count); // the limit never removes detections

        // Change of one instance's timeframe: same identifier, the others are untouched.
        var before = f.Fixed(900);
        indicators.Configure(chartInstance.InstanceId, new IndicatorSettings(true, null, 300));
        Assert.Equal(chartInstance.InstanceId, indicators.Find(chartInstance.InstanceId)!.InstanceId);
        Assert.Null(f.Chart.RectangleSession);              // no chart-following instance remains
        Assert.Equal(24, f.Fixed(300).Patterns[f.Id].Occurrences.Count);
        Assert.Same(before, f.Fixed(900));
        Assert.Equal(2, indicators.Find(m15.InstanceId)!.MaxOccurrences);

        indicators.RemoveInstance(m15.InstanceId);
        Assert.Null(f.Chart.FixedSession(900).Session);
        Assert.NotNull(f.Chart.FixedSession(3_600).Session);
        Assert.Equal(2, indicators.All.Count);
        Assert.Equal(2, f.Chart.Test_TimeframeSeries.Count); // M5 and H1 only: nothing left behind
    }

    [AvaloniaFact]
    public void ConsumersOfOneTimeframeShareTheSeries()
    {
        using var f = new Fixture();
        var other = Zone("Autre");
        other.Save(f.Store);
        using var indicators = new PatternChartIndicators(f.Chart, f.Store);
        indicators.AddInstance(f.Id, 900);
        indicators.AddInstance(other.Sequence.Id, 900);
        indicators.AddInstance(f.Id, 900);

        Assert.Equal(1, f.Chart.Test_TimeframeSeries.Count);
        var session = f.Fixed(900);
        Assert.Equal(2, session.Patterns.Count); // one detection per definition and timeframe
    }

    [AvaloniaFact]
    public void ChangingTheDisplayedTimeframeKeepsFixedResultsAndRecomputesFollowingOnes()
    {
        using var f = new Fixture();
        BinaryTimeframeConverter.Convert(f.Data.DirectoryPath, Path.Combine(f.Data.DirectoryPath, "timeframes"), [5]);
        using var indicators = new PatternChartIndicators(f.Chart, f.Store);
        indicators.Add(f.Id);
        indicators.AddInstance(f.Id, 900);
        var fixedSession = f.Fixed(900);
        var states = fixedSession.Patterns[f.Id].Layers.Values.Single().Items.Select(i => i.State).ToArray();

        Assert.True(f.Chart.SwitchTimeframe(Path.Combine(f.Data.DirectoryPath, "timeframes", "5m"), "5m"));
        f.Chart.ConfigureReplay(f.Data.DirectoryPath, "1m", 60);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(300, f.Chart.ChartTimeframeSeconds);
        Assert.Same(fixedSession, f.Fixed(900));
        Assert.Equal(states, f.Fixed(900).Patterns[f.Id].Layers.Values.Single().Items.Select(i => i.State));
        Assert.Equal(24, f.Chart.RectangleSession!.Patterns[f.Id].Occurrences.Count);
    }

    [AvaloniaFact]
    public void ASavedTimeframeThatTheDatasetCannotBuildIsKeptAndReported()
    {
        using var f = new Fixture();
        using (var indicators = new PatternChartIndicators(f.Chart, f.Store))
        {
            Assert.Throws<InvalidOperationException>(() => indicators.AddInstance(f.Id, 15));
            indicators.AddInstance(f.Id, 900);
        }
        // A configuration written for a second-based dataset is opened on minute data.
        var saved = f.Store.ReadChart(0).Single();
        f.Store.SaveChart(0, [saved with { TimeframeSeconds = 15 }]);
        using var reopened = new PatternChartIndicators(f.Chart, f.Store);
        Assert.Equal(15, Assert.Single(reopened.All).TimeframeSeconds);
        Assert.Contains("S15 indisponible", f.Chart.FixedSession(15).Error);
        Assert.Null(f.Chart.FixedSession(15).Session);
        Assert.Equal(15, f.Store.ReadChart(0).Single().TimeframeSeconds);
    }

    [AvaloniaFact]
    public void AStandardIndicatorCanBeFedByAFixedTimeframe()
    {
        using var f = new Fixture();
        var indicator = new CountingIndicator();
        f.Chart.SetGraphIndicators([indicator]);
        Assert.Equal(120, indicator.Candles.Count);
        f.Chart.SetGraphIndicatorTimeframe(indicator, 900);
        Assert.Equal(8, indicator.Candles.Count);
        Assert.Equal(f.Bars[15].Ts, indicator.Candles[1]);
        f.Chart.SetGraphIndicatorTimeframe(indicator, null);
        Assert.Equal(120, indicator.Candles.Count);
    }

    private sealed class CountingIndicator : global::BacktestApp.Indicators.IGraphIndicator
    {
        internal readonly List<long> Candles = [];
        public string Name => "Compteur";
        public void Reset() => Candles.Clear();
        public void OnCandle(long ts, long open, long high, long low, long close, uint volume, byte sym, double priceScale) =>
            Candles.Add(ts);
        public void Render(DrawingContext ctx, Avalonia.Rect plot, Func<long, double> tsToX, Func<double, double> priceToY) { }
    }
}
