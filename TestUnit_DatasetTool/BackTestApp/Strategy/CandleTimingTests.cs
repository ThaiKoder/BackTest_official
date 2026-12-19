using BacktestApp.Controls;
using BacktestApp.Strategy;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core.PriceAction;
using System.Text.Json;
using static BacktestApp.Controls.PatternTermKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

/// <summary>Temporal constraints of candles: search, day changes, sessions, detection, references and persistence.</summary>
public sealed class CandleTimingTests
{
    private const string NY = StrategyTime.NewYork;
    private const long Minute = 60_000_000_000L, Hour = 60 * Minute;

    private static long At(int year, int month, int day, int hour, int minute = 0, string zone = NY) =>
        StrategyTime.FromLocal(new DateTime(year, month, day, hour, minute, 0), zone);

    /// <summary>Deterministic CME-like series: no bar during the daily maintenance hour nor the week-end (New York).</summary>
    private static PriceActionCandle[] Market(long from, long to, long duration, Func<long, bool>? missing = null)
    {
        var bars = new List<PriceActionCandle>();
        for (long t = from; t < to; t += duration)
        {
            var local = StrategyTime.ToLocal(t, NY).Local;
            bool closed = local.Hour == 17 || local.DayOfWeek == DayOfWeek.Saturday ||
                local.DayOfWeek == DayOfWeek.Friday && local.Hour >= 17 || local.DayOfWeek == DayOfWeek.Sunday && local.Hour < 18;
            if (closed || missing?.Invoke(t) == true) continue;
            int i = bars.Count;
            bars.Add(new(t, 100 + i % 7, 112 + i % 5, 90 - i % 3, 101 + i % 7, 1));
        }
        return [.. bars];
    }

    private static CandleTiming T(int hour, int minute = 0, string zone = NY) => new(CandleTimingMode.Time, zone, new TimeOnly(hour, minute));
    private static CandleTiming D(int y, int m, int d, string zone = NY) => new(CandleTimingMode.Date, zone, Date: new DateOnly(y, m, d));
    private static CandleTiming DT(int y, int m, int d, int h, string zone = NY) =>
        new(CandleTimingMode.DateTime, zone, new TimeOnly(h, 0), new DateOnly(y, m, d));

    /// <summary>A pattern without condition; <paramref name="timings"/> are given oldest first.</summary>
    private static PatternDocument Pattern(params CandleTiming?[] timings)
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = "Temps" };
        var sequence = CandleSequencePreview.Create(timings.Length - 1);
        return doc with { Sequence = sequence with { Candles = sequence.Candles.Zip(timings, (c, t) => c with { Timing = t }).ToArray() } };
    }

    /// <summary>The candle at <paramref name="index"/> (oldest first) relative to the one at <paramref name="reference"/>.</summary>
    private static PatternDocument Relate(PatternDocument pattern, int index, int reference, CandleTimingPosition position)
    {
        var candles = pattern.Sequence.Candles.ToArray();
        candles[index] = candles[index] with { Timing = candles[index].Timing! with { Relation = new(candles[reference].Id, position) } };
        return pattern with { Sequence = pattern.Sequence with { Candles = candles } };
    }

    /// <summary>Detections as the opening instants of the candles, oldest first.</summary>
    private static List<long[]> Detect(PatternDocument pattern, PriceActionCandle[] bars, long duration)
    {
        var placements = new Dictionary<int, IReadOnlyList<int>>();
        var results = PatternPreviewEvaluator.EvaluateHistory(pattern.Sequence, pattern.Validate(), bars, default, duration, placements);
        var found = Enumerable.Range(0, bars.Length).Where(i => results[i].Value == true)
            .Select(n => placements[n].Reverse().Select(o => bars[n - o].TimestampNanoseconds).ToArray()).ToList();
        // The engine's own feed must see exactly the same thing, bar after bar.
        var feed = new StrategyPatternFeed([pattern], duration);
        foreach (var bar in bars) feed.Append(bar);
        Assert.Equal(found.Select(f => f[^1]), feed.OccurrencesOf(pattern.Sequence.Id).Select(o => o.Key.BarTimestampNanoseconds));
        return found;
    }

    private static string Text(IEnumerable<long> instants, string zone = NY) =>
        string.Join(" → ", instants.Select(t => StrategyTime.ToLocal(t, zone).Local.ToString("dd'/'MM'/'yyyy HH:mm")));

    // ───────────── absolute constraints ─────────────

    [Fact]
    public void WithoutConstraint_TheBarsStayConsecutive_AndNothingIsPlaced()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 7, 12), Hour);
        var pattern = Pattern(null, null, null);
        var placements = new Dictionary<int, IReadOnlyList<int>>();
        var results = PatternPreviewEvaluator.EvaluateHistory(pattern.Sequence, pattern.Validate(), bars, default, Hour, placements);
        Assert.Equal(bars.Length - 2, results.Count(r => r.Value == true));
        Assert.True(results[0].Missing && results[1].Missing);
        Assert.Empty(placements);
        Assert.Null(PatternTimeResolver.For(pattern.Sequence, 0));
    }

    [Fact]
    public void TimeConstraint_FindsTheHourOfEveryDay()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 9, 12), Hour);
        Assert.Equal(["05/01/2026 20:00", "06/01/2026 20:00", "07/01/2026 20:00", "08/01/2026 20:00"],
            Detect(Pattern(T(20)), bars, Hour).Select(d => Text(d)));
    }

    [Fact]
    public void DateConstraint_KeepsTheBarsOfThatCalendarDate_OvernightIncluded()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 8, 12), Hour);
        var found = Detect(Pattern(D(2026, 1, 6)), bars, Hour);
        // 00:00–16:00 belongs to the session opened the evening before, 18:00–23:00 to the next one.
        Assert.Equal(17 + 6, found.Count);
        Assert.All(found, f => Assert.Equal(new DateTime(2026, 1, 6), StrategyTime.ToLocal(f[0], NY).Local.Date));
    }

    [Fact]
    public void DateAndTimeConstraint_FindsOneBarOnly()
    {
        var bars = Market(At(2026, 12, 14, 18), At(2026, 12, 23, 12), Hour);
        Assert.Equal("18/12/2026 10:00", Text(Assert.Single(Detect(Pattern(DT(2026, 12, 18, 10)), bars, Hour))));
        Assert.Empty(Detect(Pattern(DT(2026, 12, 18, 20)), bars, Hour));   // Friday evening: closed.
    }

    [Fact]
    public void AnUnconstrainedCandle_StaysContiguousToItsConstrainedNeighbour()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 7, 12), Hour);
        Assert.Equal(["05/01/2026 20:00 → 05/01/2026 21:00", "06/01/2026 20:00 → 06/01/2026 21:00"],
            Detect(Pattern(T(20), null), bars, Hour).Select(d => Text(d)));
        Assert.Equal(["05/01/2026 19:00 → 05/01/2026 20:00", "06/01/2026 19:00 → 06/01/2026 20:00"],
            Detect(Pattern(null, T(20)), bars, Hour).Select(d => Text(d)));
        // Two dates, one at each side of midnight.
        Assert.Equal("05/01/2026 23:00 → 06/01/2026 00:00", Text(Detect(Pattern(D(2026, 1, 5), D(2026, 1, 6)), bars, Hour)[0]));
    }

    // ───────────── relations and day changes ─────────────

    [Fact]
    public void After_From20hTo01h_IsTheNextDay_FiveHoursLater()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 8, 12), Hour);
        var found = Detect(Relate(Pattern(T(20), T(1)), 1, 0, CandleTimingPosition.After), bars, Hour);
        Assert.Equal(["05/01/2026 20:00 → 06/01/2026 01:00", "06/01/2026 20:00 → 07/01/2026 01:00", "07/01/2026 20:00 → 08/01/2026 01:00"],
            found.Select(f => Text(f)));
        Assert.All(found, f => Assert.Equal(5 * Hour, f[1] - f[0]));
    }

    [Fact]
    public void Before_From01hTo20h_IsTheDayBefore_FiveHoursEarlier()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 7, 12), Hour);
        var found = Detect(Relate(Pattern(T(20), T(1)), 0, 1, CandleTimingPosition.Before), bars, Hour);
        Assert.Equal(["05/01/2026 20:00 → 06/01/2026 01:00", "06/01/2026 20:00 → 07/01/2026 01:00"], found.Select(f => Text(f)));
        Assert.All(found, f => Assert.Equal(-5 * Hour, f[0] - f[1]));
    }

    [Theory]
    [InlineData(2026, 3, 31, "31/03/2026 20:00 → 01/04/2026 01:00")]    // Month.
    [InlineData(2025, 12, 31, "31/12/2025 20:00 → 01/01/2026 01:00")]   // Year.
    [InlineData(2026, 1, 4, "04/01/2026 20:00 → 05/01/2026 01:00")]     // Week: Sunday evening → Monday.
    public void MonthYearAndWeekChanges(int y, int m, int d, string expected)
    {
        var bars = Market(At(y, m, d, 18), At(y, m, d, 18) + 12 * Hour, Hour);
        Assert.Equal(expected, Text(Assert.Single(Detect(Relate(Pattern(T(20), T(1)), 1, 0, CandleTimingPosition.After), bars, Hour))));
    }

    [Fact]
    public void AFreeReference_IsNotTheBarNextToTheTimedCandle()
    {
        // A Bearish candle, then the first 01:00 candle after it: A may be any bar since the previous 01:00.
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 7, 12), Hour);
        long marked = At(2026, 1, 6, 10);
        bars = bars.Select(b => b.TimestampNanoseconds == marked ? b with { Open = 108, Close = 100 } : b).ToArray();
        var pattern = Relate(Pattern(null, T(1)), 1, 0, CandleTimingPosition.After);
        var bearish = pattern with
        {
            Sequence = pattern.Sequence with
            {
                Candles = pattern.Sequence.Candles.Select((c, i) => i == 0
                    ? c with { Direction = CandleDirectionConstraint.Bearish, Open = 60, Close = 50 } : c).ToArray()
            }
        };
        Assert.Equal("06/01/2026 10:00 → 07/01/2026 01:00", Text(Assert.Single(Detect(bearish, bars, Hour))));
        // Without any direction the most recent candidate is kept, once per N.
        Assert.Equal(["06/01/2026 00:00 → 06/01/2026 01:00", "07/01/2026 00:00 → 07/01/2026 01:00"], Detect(pattern, bars, Hour).Select(f => Text(f)));
    }

    [Fact]
    public void Before_AnUnconstrainedReference_IsTheNearestHourBeforeEachN()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 6, 23), Hour);
        var found = Detect(Relate(Pattern(T(20), null), 0, 1, CandleTimingPosition.Before), bars, Hour);
        Assert.Equal("05/01/2026 20:00 → 05/01/2026 21:00", Text(found[0]));
        Assert.Contains("05/01/2026 20:00 → 06/01/2026 20:00", found.Select(f => Text(f)));   // Strictly before.
        Assert.Contains("06/01/2026 20:00 → 06/01/2026 21:00", found.Select(f => Text(f)));
    }

    // ───────────── sessions, closures, missing bars, time zones ─────────────

    [Fact]
    public void AClosedMarket_IsCrossed_WithoutInventingABar()
    {
        // Friday 15:00 → first 10:00 after it: Monday, through the week-end.
        var bars = Market(At(2026, 1, 9, 9), At(2026, 1, 13, 12), Hour);
        var found = Detect(Relate(Pattern(DT(2026, 1, 9, 15), T(10)), 1, 0, CandleTimingPosition.After), bars, Hour);
        Assert.Equal("09/01/2026 15:00 → 12/01/2026 10:00", Text(Assert.Single(found)));
        // 17:30 is the maintenance hour: it never exists.
        Assert.Empty(Detect(Pattern(T(17, 30)), bars, Hour));
        var never = Pattern(T(17, 30), T(1));
        var results = PatternPreviewEvaluator.EvaluateHistory(never.Sequence, never.Validate(), bars, default, Hour);
        Assert.DoesNotContain(results, r => r.Value == true);
        Assert.Contains(results, r => r.Missing);
    }

    [Fact]
    public void AMissingBar_IsReportedMissing_AndNotReplacedByTheDayBefore()
    {
        long hole = At(2026, 1, 6, 20);
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 7, 12), Minute, t => t == hole);
        var pattern = Relate(Pattern(T(20), T(1)), 1, 0, CandleTimingPosition.After);
        Assert.Equal("05/01/2026 20:00 → 06/01/2026 01:00", Text(Assert.Single(Detect(pattern, bars, Minute))));
        var results = PatternPreviewEvaluator.EvaluateHistory(pattern.Sequence, pattern.Validate(), bars, default, Minute);
        var second = results[Array.FindIndex(bars, b => b.TimestampNanoseconds == At(2026, 1, 7, 1))];
        Assert.True(second.Missing);
        Assert.Contains("absente", second.Error);
    }

    [Fact]
    public void DaylightSaving_ChangesTheElapsedTime_NotTheClockTimes()
    {
        var pattern = Relate(Pattern(T(20), T(4)), 1, 0, CandleTimingPosition.After);
        // No market bar is removed here: the changes happen on Sunday at 02:00.
        PriceActionCandle[] Continuous(long from, int hours) =>
            Enumerable.Range(0, hours).Select(i => new PriceActionCandle(from + i * Hour, 100, 102, 99, 101, 1)).ToArray();
        long spring = At(2026, 3, 7, 18), autumn = At(2026, 10, 31, 18);
        var summer = Assert.Single(Detect(pattern, Continuous(spring, 14), Hour));
        var winter = Assert.Single(Detect(pattern, Continuous(autumn, 14), Hour));
        Assert.Equal("07/03/2026 20:00 → 08/03/2026 04:00", Text(summer));
        Assert.Equal("31/10/2026 20:00 → 01/11/2026 04:00", Text(winter));
        Assert.Equal(7 * Hour, summer[1] - summer[0]);
        Assert.Equal(9 * Hour, winter[1] - winter[0]);
        // 02:30 does not exist on 08/03/2026; 01:00 exists twice on 01/11/2026.
        Assert.Empty(StrategyTime.Instants(new(2026, 3, 8), new(2, 30), NY));
        Assert.Equal(2, StrategyTime.Instants(new(2026, 11, 1), new(1, 30), NY).Count);
        Assert.Equal(2, Detect(Pattern(T(1)), Continuous(autumn, 14), Hour).Count);
        Assert.Contains("inexistante", CandleTimingRules.Problem(new CandleTiming(CandleTimingMode.DateTime, NY, new(2, 30), new(2026, 3, 8))));
    }

    [Fact]
    public void TheZoneIsExplicit_AndMixedZonesAreOrderedInAbsoluteTime()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 7, 12), Hour);
        Assert.Equal("06/01/2026 08:00", Text(Detect(Pattern(T(14, zone: "Europe/Paris")), bars, Hour)[0]));
        Assert.Equal("06/01/2026 09:00", Text(Detect(Pattern(T(14, zone: StrategyTime.Utc)), bars, Hour)[0]));
        // 20:00 New York is already 02:00 in Paris: 03:00 Paris after it is one hour later, not a day.
        var found = Detect(Relate(Pattern(T(20), T(3, zone: "Europe/Paris")), 1, 0, CandleTimingPosition.After), bars, Hour);
        Assert.Equal(Hour, found[0][1] - found[0][0]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(15)]
    [InlineData(60)]
    [InlineData(240)]
    public void EveryTimeframe_UsesTheBarThatContainsTheTime(int minutes)
    {
        long duration = minutes * Minute;
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 7, 6), Math.Min(duration, Hour));
        if (minutes == 240)                                             // 18:00, 22:00, 02:00…
            bars = bars.Where(b => (StrategyTime.ToLocal(b.TimestampNanoseconds, NY).Local.Hour + 2) % 4 == 0).ToArray();
        var found = Detect(Relate(Pattern(T(20), T(1)), 1, 0, CandleTimingPosition.After), bars, duration);
        Assert.Equal(2, found.Count);
        Assert.All(found, f =>
        {
            foreach (var (open, hour) in f.Zip(new[] { 20, 1 }))
                Assert.Contains(Enumerable.Range(0, minutes), m => StrategyTime.ToLocal(open + m * Minute, NY).Local.TimeOfDay == TimeSpan.FromHours(hour));
        });
    }

    // ───────────── prices, drawings, engine ─────────────

    [Fact]
    public void Conditions_ReadThePlacedCandles_AndPresetsReadTheirMarketNeighbours()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 7, 12), Hour);
        var pattern = Pattern(T(20), T(1));
        var ids = pattern.Sequence.Candles.Select(c => c.Id).ToArray();
        decimal Price(int day, int hour) => bars.Single(b => b.TimestampNanoseconds == At(2026, 1, day, hour)).High;
        PatternDocument With(PatternTerm left, decimal value)
        {
            var root = PatternRule.Group([new(Guid.NewGuid(), new(ids[1], left, "==", new(Constant, Value: value)), [])]);
            return pattern with { Conditions = root, Sequence = PatternDocument.Link(pattern.Sequence, root) };
        }
        void First(PatternTerm left, decimal value) =>
            Assert.Contains("05/01/2026 20:00 → 06/01/2026 01:00", Detect(With(left, value), bars, Hour).Select(f => Text(f)));
        // High(N − 1) is the 20:00 candle of the pattern, not the bar at midnight.
        Assert.NotEqual(Price(5, 20), Price(6, 0));
        First(new(High, FromN: true, Offset: 1), Price(5, 20));
        First(new(High, Offset: 1), Price(5, 20));
        // A pattern reads its own candles only, with or without temporal constraints.
        Assert.Throws<InvalidDataException>(() => With(new(High, FromN: true, Offset: 2), 1).Validate());
        // An average applied to N keeps counting consecutive bars.
        First(new(Average, Left: new(High), Right: new(Constant, Value: 2m)), (Price(6, 1) + Price(6, 0)) / 2);
    }

    [Fact]
    public void ADrawing_IsAnchoredOnThePlacedCandles_AlsoAfterAConfigurationOrARewind()
    {
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 6, 12), Hour);
        var pattern = Pattern(T(20), T(1));
        var ids = pattern.Sequence.Candles.Select(c => c.Id).ToArray();
        var zone = new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, -1, 0, new(ids[0], CandleCharacteristic.High), new(ids[0], CandleCharacteristic.Low));
        pattern = pattern with { Rectangles = [zone] };
        var a = bars.Single(b => b.TimestampNanoseconds == At(2026, 1, 5, 20));
        var session = new PatternRectangleSession(Hour);
        foreach (var bar in bars) session.Append(bar);
        void Check(PatternDocument document, Guid drawing)
        {
            var state = Assert.Single(session.Configure(document).Layers[drawing].Items).State;
            Assert.Equal((a.High, a.Low), (state.Prices.Top, state.Prices.Bottom));
            Assert.Equal(a.TimestampNanoseconds, state.Times.Left.Time);
        }
        Check(pattern, zone.Id);
        var second = zone with { Id = Guid.NewGuid() };
        Check(pattern with { Rectangles = [zone, second] }, second.Id);      // Detection unchanged, new geometry.
        session.Sync(0, 4, i => bars[i], false);
        session.Sync(0, bars.Length, i => bars[i], false);
        Check(pattern with { Rectangles = [zone, second] }, second.Id);
    }

    private static StrategyStep Step(PatternDocument pattern, string name) => StrategyStep.New(name) with
    {
        PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event
    };

    private static StrategyRunner Run(StrategyDocument strategy, IEnumerable<PriceActionCandle> bars)
    {
        var runner = new StrategyRunner(strategy, new Dictionary<Guid, PatternDocument>(), new PatternPresetLibrary(), FuturesInstrument.Nq, Hour);
        foreach (var bar in bars) runner.Append(bar);
        return runner;
    }

    /// <summary>Step 1: a Bearish candle. Step 2: the first 01:00 candle after it.</summary>
    private static (StrategyDocument Strategy, PatternDocument First, PatternDocument Second) TwoSteps()
    {
        var first = Pattern((CandleTiming?)null) with { Name = "A" };
        first = first with
        {
            Sequence = first.Sequence with
            {
                Candles = [first.Sequence.Candles[0] with { Direction = CandleDirectionConstraint.Bearish, Open = 60, Close = 50 }]
            }
        };
        var second = Pattern(T(1) with { Relation = new(first.Sequence.Candles[0].Id, CandleTimingPosition.After) }) with { Name = "B" };
        var strategy = StrategyDocument.New("Deux étapes") with { Steps = [Step(first, "A"), Step(second, "B")] };
        return (strategy.WithLocalPattern(first).WithLocalPattern(second), first, second);
    }

    [Fact]
    public void AStep_MayDependOnACandleOfAnEarlierStep_InBacktestAndReplay()
    {
        var (strategy, _, _) = TwoSteps();
        Assert.Empty(strategy.Diagnose(new Dictionary<Guid, PatternDocument>(), new PatternPresetLibrary()));
        long bearish = At(2026, 1, 6, 10);
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 8, 12), Hour)
            .Select(b => b.TimestampNanoseconds == bearish ? b with { Open = 108, Close = 100 } : b).ToArray();
        var runner = Run(strategy, bars);
        var attempt = Assert.Single(runner.Attempts);
        Assert.Equal([bearish, At(2026, 1, 7, 1)], attempt.Bindings.Select(b => b.Occurrence!.Key.BarTimestampNanoseconds));
        Assert.True(runner.WarmupBars >= 96);
        // The Replay steps back and forward: same states.
        int middle = bars.Length / 2;
        runner.Rewind(middle);
        foreach (var bar in bars[middle..]) runner.Append(bar);
        Assert.Equal(attempt.Bindings.Select(b => b.ValidatedAtNanoseconds), Assert.Single(runner.Attempts).Bindings.Select(b => b.ValidatedAtNanoseconds));
        // The visual and the fast backtests are the same engine on the same bars.
        var fast = StrategyFastBacktest.Run(new StrategyRunner(strategy, new Dictionary<Guid, PatternDocument>(),
            new PatternPresetLibrary(), FuturesInstrument.Nq, Hour), bars);
        Assert.Equal(attempt.Bindings.Select(b => b.ValidatedAtNanoseconds),
            Assert.Single(fast.Runner.Attempts).Bindings.Select(b => b.ValidatedAtNanoseconds));
    }

    [Fact]
    public void StrategiesWithoutConstraint_HaveTheSameAttempts_AndTheSameFile()
    {
        var plain = Pattern(null, null);
        var strategy = (StrategyDocument.New("Sans heure") with { Steps = [Step(plain, "A")] }).WithLocalPattern(plain);
        Assert.DoesNotContain("timing", strategy.LocalPatterns[0].Json, StringComparison.OrdinalIgnoreCase);
        var bars = Market(At(2026, 1, 5, 18), At(2026, 1, 6, 12), Hour);
        var runner = Run(strategy, bars);
        Assert.Equal(bars.Skip(1).Select(b => b.TimestampNanoseconds),
            runner.Attempts.Select(a => a.Bindings[0].Occurrence!.Key.BarTimestampNanoseconds));
        Assert.Equal(0, runner.WarmupBars);
        Assert.Empty(strategy.TimingLinks());
    }

    // ───────────── invalid and circular references ─────────────

    [Fact]
    public void InvalidAndCircularReferences_AreRefused()
    {
        var both = Relate(Relate(Pattern(T(20), T(1)), 1, 0, CandleTimingPosition.After), 0, 1, CandleTimingPosition.Before);
        Assert.Contains("circulaire", Assert.Throws<InvalidDataException>(() => both.Validate()).Message);
        Assert.Contains("circulaire", Assert.Throws<InvalidDataException>(() =>
            Relate(Pattern(T(20), null), 0, 0, CandleTimingPosition.After).Validate()).Message);
        Assert.Contains("contraire", Assert.Throws<InvalidDataException>(() =>
            Relate(Pattern(T(20), null), 0, 1, CandleTimingPosition.After).Validate()).Message);
        Assert.NotNull(CandleTimingRules.Problem(new CandleTiming(CandleTimingMode.Time, NY)));
        Assert.NotNull(CandleTimingRules.Problem(new CandleTiming(CandleTimingMode.Date, NY, new(1, 0))));
        Assert.NotNull(CandleTimingRules.Problem(new CandleTiming(CandleTimingMode.Time, "Mars/Olympus", new(1, 0))));
        Assert.NotNull(CandleTimingRules.Problem(D(2026, 1, 1) with { Relation = new(Guid.NewGuid(), CandleTimingPosition.After) }));
        Assert.Null(CandleTimingRules.Problem(T(1)));
    }

    [Fact]
    public void AReferenceToADeletedOrLaterStep_IsDiagnosed_AndTheReferencedCandleIsNotRemovedSilently()
    {
        var (strategy, _, _) = TwoSteps();
        IReadOnlyList<StrategyDiagnostic> Diagnose(StrategyDocument d) => d.Diagnose(new Dictionary<Guid, PatternDocument>(), new PatternPresetLibrary());
        Assert.Contains(Diagnose(strategy.MoveStep(strategy.Steps[1].Id, 0)), d => d.Message.Contains("bougie de référence"));
        Assert.Contains(Diagnose(strategy.RemoveStep(strategy.Steps[0].Id)), d => d.Message.Contains("bougie de référence"));
        Assert.Equal([strategy.Steps[1]], strategy.StepsReferring(strategy.Steps[0].Id));
        Assert.False(StrategyConstructionEditor.Dissociate(strategy, StrategyElementRef.Step(strategy.Steps[0].Id)).Succeeded);
        var dependency = Assert.Single(StrategyConstructionEditor.Dependencies(strategy, [StrategyElementRef.Step(strategy.Steps[1].Id)]));
        Assert.Equal(StrategyElementRef.Step(strategy.Steps[0].Id), dependency.Missing);

        var pattern = Relate(Pattern(T(20), null, T(1)), 2, 0, CandleTimingPosition.After);
        Assert.Throws<InvalidOperationException>(() => pattern.Sequence.Resize(1));
        Assert.Equal(1, Pattern(T(20), null, T(1)).Sequence.Resize(1).PreviousCandleCount);
    }

    // ───────────── persistence, duplication, groups, presets ─────────────

    [Fact]
    public void Constraints_AreSavedReloadedAndDuplicated_WithRemappedReferences()
    {
        var pattern = Relate(Pattern(DT(2026, 12, 18, 20), D(2026, 12, 18), T(1, 30, "Europe/Paris")), 2, 0, CandleTimingPosition.After);
        using var data = new TemporaryBinaryDataset();
        var store = new PatternDefinitionStore(data.DirectoryPath);
        pattern.Save(store);
        var read = PatternDocument.Load(Assert.Single(store.LoadAll()));
        Assert.Equal(pattern.Sequence.Candles.Select(c => c.Timing), read.Sequence.Candles.Select(c => c.Timing));
        var copy = read.Duplicate("Copie");
        Assert.Equal(copy.Sequence.Candles[0].Id, copy.Sequence.Candles[2].Timing!.Relation!.CandleId);
        Assert.NotEqual(read.Sequence.Candles[0].Id, copy.Sequence.Candles[0].Id);
        Assert.Equal(read.Sequence.Candles.Take(2).Select(c => c.Timing), copy.Sequence.Candles.Take(2).Select(c => c.Timing));
        copy.Validate();
    }

    [Fact]
    public void AnOldSavedPattern_LoadsWithoutConstraint_AndIsWrittenBackIdentically()
    {
        string json = Pattern(null, null).ToJson();
        Assert.DoesNotContain("\"timing\"", json);
        using var parsed = JsonDocument.Parse(json);
        var id = parsed.RootElement.GetProperty("sequence").GetProperty("id").GetGuid();
        var read = PatternDocument.Load(new SavedPatternDefinition(id, "Temps", "", json, DateTimeOffset.UnixEpoch));
        Assert.All(read.Sequence.Candles, c => Assert.Null(c.Timing));
        Assert.Equal(json, read.ToJson());
    }

    private static (StrategyDocument Document, Guid A, Guid B, Func<Guid, long> Start) TwoObjects()
    {
        var a = Pattern(T(20)) with { Name = "A" };
        // Both objects share their mathematical presets, as those created in the Strategy Builder.
        var b = Pattern(T(1) with { Relation = new(a.Sequence.Candles[0].Id, CandleTimingPosition.After) }) with { Name = "B", Presets = a.Presets };
        var document = StrategyDocument.New("Libre").WithLocalPattern(a).WithLocalPattern(b) with
        {
            Workspace = new([a.Sequence.Id, b.Sequence.Id], [])
        };
        return (document, a.Sequence.Id, b.Sequence.Id, id => id == a.Sequence.Id ? 0 : 1);
    }

    private static PatternDocument Local(StrategyDocument document, Guid id) =>
        document.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id];

    [Fact]
    public void GroupingAndDissociating_KeepTheConstraints_AndThePresetIsIndependent()
    {
        var (document, a, b, start) = TwoObjects();
        var selection = new[] { StrategyElementRef.Candles(a), StrategyElementRef.Candles(b) };
        var created = StrategyConstructionEditor.CreatePattern(document, selection, new("AB", true, true), start);
        Assert.True(created.Succeeded, string.Join(" ", created.Problems));
        var group = created.Document.Space.Group(created.Created!.Value.Id)!;
        var joined = Local(created.Document, group.Members[0].Id);
        Assert.Equal(Local(document, b).Sequence.Candles[0].Timing, joined.Sequence.Candles[1].Timing);
        Assert.Empty(CandleTimingRules.External(joined.Sequence));
        Assert.Equal("05/01/2026 20:00 → 06/01/2026 01:00",
            Text(Detect(joined, Market(At(2026, 1, 5, 18), At(2026, 1, 6, 12), Hour), Hour)[0]));

        var preset = created.PatternPreset!;
        Assert.Equal(preset.Sequence.Candles[0].Id, preset.Sequence.Candles[1].Timing!.Relation!.CandleId);
        Assert.DoesNotContain(joined.Sequence.Candles, c => c.Id == preset.Sequence.Candles[0].Id);

        var split = StrategyConstructionEditor.Dissociate(created.Document, created.Created.Value);
        Assert.True(split.Succeeded);
        foreach (var id in new[] { a, b })
            Assert.Equal(Local(document, id).Sequence.Candles[0].Timing, Local(split.Document, id).Sequence.Candles[0].Timing);

        // Grouped in the opposite order, the relation would be false: refused, never rewritten.
        var reversed = StrategyConstructionEditor.CreatePattern(document, selection, new("BA", true, false), id => -start(id));
        Assert.Contains("contraire", Assert.Single(reversed.Problems));
        // Alone, B would lose its reference in the library.
        using var data = new TemporaryBinaryDataset();
        Assert.Throws<InvalidDataException>(() => Local(document, b).Save(new PatternDefinitionStore(data.DirectoryPath)));
    }

    [Fact]
    public void DuplicatingAStrategyGroup_LinksTheCopiesTogether_AndAStepAloneKeepsItsReference()
    {
        var (strategy, first, _) = TwoSteps();
        var alone = StrategyConstructionEditor.Duplicate(strategy, StrategyElementRef.Step(strategy.Steps[1].Id), out _);
        var copied = Local(alone.Document, alone.Document.Steps[2].PatternId!.Value);
        Assert.Equal(first.Sequence.Candles[0].Id, copied.Sequence.Candles[0].Timing!.Relation!.CandleId);

        var group = new StrategyConstructionGroup(Guid.NewGuid(), StrategyGroupKind.Strategy, "G",
            [.. strategy.Steps.Select(s => StrategyElementRef.Step(s.Id))]);
        var grouped = strategy with { Workspace = strategy.Space.WithGroup(group) };
        var result = StrategyConstructionEditor.Duplicate(grouped, StrategyElementRef.Group(group.Id), out _);
        var a = Local(result.Document, result.Document.Steps[2].PatternId!.Value);
        var b = Local(result.Document, result.Document.Steps[3].PatternId!.Value);
        Assert.Equal(a.Sequence.Candles[0].Id, b.Sequence.Candles[0].Timing!.Relation!.CandleId);
        Assert.Empty(result.Document.Diagnose(new Dictionary<Guid, PatternDocument>(), new PatternPresetLibrary()));
    }

    // ───────────── indications ─────────────

    [Fact]
    public void Labels_ShowTheConstraint_AndTheDayShiftFromTheReference()
    {
        string Label(PatternDocument p, int index) =>
            CandleTimingRules.Label(p.Sequence.Candles[index], id => p.Sequence.Candles.FirstOrDefault(c => c.Id == id));
        Assert.Equal("", Label(Pattern((CandleTiming?)null), 0));
        Assert.Equal("20:00", Label(Pattern(T(20, zone: "UTC")), 0));             // UTC: the axis of the main chart.
        Assert.Equal("20:00 NY", Label(Pattern(T(20)), 0));
        Assert.Equal("20:00 Paris", Label(Pattern(T(20, zone: "Europe/Paris")), 0));
        Assert.Equal("18/12/2026 NY", Label(Pattern(D(2026, 12, 18)), 0));
        Assert.Equal("18/12/2026 20:00 NY", Label(Pattern(DT(2026, 12, 18, 20)), 0));
        Assert.Equal("01:00 NY +1J", Label(Relate(Pattern(T(20), T(1)), 1, 0, CandleTimingPosition.After), 1));
        Assert.Equal("20:00 NY −1J", Label(Relate(Pattern(T(20), T(1)), 0, 1, CandleTimingPosition.Before), 0));
        Assert.Equal("22:00 NY", Label(Relate(Pattern(T(20), T(22)), 1, 0, CandleTimingPosition.After), 1));
        Assert.Equal("01:00 NY", Label(Relate(Pattern(null, T(1)), 1, 0, CandleTimingPosition.After), 1));
        Assert.Equal("⚠ 01:00 NY", Label(Pattern(T(1) with { Relation = new(Guid.NewGuid(), CandleTimingPosition.After) }), 0));
    }
}
