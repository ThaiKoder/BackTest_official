using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using static BacktestApp.Strategy.StrategyTermKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyExpressionTests
{
    private const string NewYork = StrategyTime.NewYork;
    private const string Paris = "Europe/Paris";
    private const string Utc = StrategyTime.Utc;
    private static readonly long Minute = 60_000_000_000L;

    // ───────────── helpers ─────────────

    private static long Ns(int year, int month, int day, int hour, int minute) =>
        StrategyTime.FromUtc(new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero));

    private static PriceActionCandle Bar(long open, decimal o, decimal h, decimal l, decimal c) => new(open, o, h, l, c, 1);

    /// <summary>Context at <paramref name="now"/> with the given one-minute closed bars (oldest first).</summary>
    private static (StrategyMarketContext Context, StrategyExpressionEvaluator Evaluator) At(long now,
        IReadOnlyList<PriceActionCandle>? bars = null, FuturesInstrument? instrument = null)
    {
        bars ??= [];
        var context = new StrategyMarketContext(new PatternPresetLibrary(), instrument ?? FuturesInstrument.Nq, Minute);
        context.MoveTo(now, bars.Count, barsAgo => bars[bars.Count - 1 - barsAgo]);
        return (context, new StrategyExpressionEvaluator(context));
    }

    private static StrategyValue Value(StrategyExpressionEvaluator evaluator, StrategyTerm term)
    {
        var result = evaluator.Evaluate(term);
        Assert.True(result.Value.HasValue, result.Label);
        return result.Value!.Value;
    }

    private static StrategyCondition Compare(StrategyTerm left, string op, StrategyTerm right) =>
        StrategyCondition.Leaf(new StrategyComparison(left, op, right));

    private static StrategyCondition NewYorkWindow() => StrategyCondition.All(
        Compare(StrategyTerm.Read(TimeOfDayOf, StrategyTerm.Now(), NewYork), ">=", StrategyTerm.Clock(9, 30, NewYork)),
        Compare(StrategyTerm.Read(TimeOfDayOf, StrategyTerm.Now(), NewYork), "<", StrategyTerm.Clock(11, 0, NewYork)));

    private static bool? Truth(long now, StrategyCondition condition)
    {
        StrategyExpressionEvaluator.Check(condition, new PatternPresetLibrary());
        return At(now).Evaluator.Evaluate(condition).Value;
    }

    private static PatternTerm Preset(string name) =>
        new(PatternTermKind.Preset, Reference: new PatternPresetLibrary().Items.Single(p => p.Name == name).Id);

    // ───────────── time zones ─────────────

    [Fact]
    public void NewYorkWindow_FollowsDaylightSaving_WithoutFixedUtcOffset()
    {
        var window = NewYorkWindow();
        // Friday 6 March 2026, EST (UTC−5): 09:30 New York = 14:30 UTC.
        Assert.False(Truth(Ns(2026, 3, 6, 14, 29), window));
        Assert.True(Truth(Ns(2026, 3, 6, 14, 30), window));
        Assert.True(Truth(Ns(2026, 3, 6, 15, 59), window));
        Assert.False(Truth(Ns(2026, 3, 6, 16, 0), window));
        // Monday 9 March 2026, EDT (UTC−4) after the US switch: 09:30 New York = 13:30 UTC.
        Assert.False(Truth(Ns(2026, 3, 9, 13, 29), window));
        Assert.True(Truth(Ns(2026, 3, 9, 13, 30), window));
        Assert.True(Truth(Ns(2026, 3, 9, 14, 59), window));
        Assert.False(Truth(Ns(2026, 3, 9, 15, 0), window));
    }

    [Fact]
    public void EuropeanAndAmericanSwitchDates_AreDistinct()
    {
        StrategyTerm Hour(string zone) => StrategyTerm.Read(HourOf, StrategyTerm.Now(), zone);
        // Between the US (8 March) and EU (29 March) switches New York is only 5 hours behind Paris.
        var march9 = At(Ns(2026, 3, 9, 14, 30)).Evaluator;
        Assert.Equal(10m, Value(march9, Hour(NewYork)).Number);
        Assert.Equal(15m, Value(march9, Hour(Paris)).Number);
        var march30 = At(Ns(2026, 3, 30, 14, 30)).Evaluator;
        Assert.Equal(10m, Value(march30, Hour(NewYork)).Number);
        Assert.Equal(16m, Value(march30, Hour(Paris)).Number);
        Assert.Equal(14m, Value(march30, Hour(Utc)).Number);
    }

    [Fact]
    public void CalendarReadings_UseTheExplicitZoneForDateAndDayOfWeek()
    {
        // Monday 03:00 UTC is still Sunday 23:00 in New York.
        var evaluator = At(Ns(2026, 3, 9, 3, 0)).Evaluator;
        var now = StrategyTerm.Now();
        Assert.Equal(StrategyValue.OfDate(new DateOnly(2026, 3, 8), NewYork), Value(evaluator, StrategyTerm.Read(DateOf, now, NewYork)));
        Assert.Equal(StrategyValue.OfDate(new DateOnly(2026, 3, 9), Utc), Value(evaluator, StrategyTerm.Read(DateOf, now, Utc)));
        Assert.True(evaluator.Evaluate(Compare(StrategyTerm.Read(DayOfWeekOf, now, NewYork), "==",
            StrategyTerm.On(DayOfWeek.Sunday))).Value);
        Assert.Equal(23m, Value(evaluator, StrategyTerm.Read(HourOf, now, NewYork)).Number);
        Assert.Equal(8m, Value(evaluator, StrategyTerm.Read(DayOf, now, NewYork)).Number);
        Assert.Equal(0m, Value(evaluator, StrategyTerm.Read(MinuteOf, now, NewYork)).Number);
        Assert.Equal(0m, Value(evaluator, StrategyTerm.Read(SecondOf, now, NewYork)).Number);
    }

    [Fact]
    public void Zones_MustBeExplicitAndNeverMixed()
    {
        var presets = new PatternPresetLibrary();
        var now = StrategyTerm.Now();
        void Refused(StrategyCondition condition, string message) =>
            Assert.Contains(message, Assert.Throws<InvalidOperationException>(() =>
                StrategyExpressionEvaluator.Check(condition, presets)).Message);

        Refused(Compare(StrategyTerm.Read(TimeOfDayOf, now, NewYork), ">=", StrategyTerm.Clock(9, 30, Utc)),
            "Fuseaux horaires différents");
        Refused(Compare(new StrategyTerm(TimeOfDayOf, now), ">=", StrategyTerm.Clock(9, 30, NewYork)),
            "choisissez explicitement un fuseau");
        Refused(Compare(StrategyTerm.Read(TimeOfDayOf, now, NewYork), ">=",
            new StrategyTerm(TimeOfDayConstant, Nanoseconds: 1)), "choisissez explicitement un fuseau");
        Refused(Compare(StrategyTerm.Read(HourOf, now, "Asia/Tokyo"), ">", StrategyTerm.Const(9)), "non pris en charge");
        Refused(Compare(new StrategyTerm(CurrentTime, Zone: NewYork), ">", StrategyTerm.At(DateTimeOffset.UnixEpoch)),
            "ne porte pas de fuseau");
        Refused(Compare(StrategyTerm.Binary(Subtract, StrategyTerm.Read(HourOf, now, Paris),
            StrategyTerm.Read(HourOf, now, NewYork)), ">", StrategyTerm.Const(0)), "Fuseaux horaires différents");
        // A plain constant adopts the zone of the reading it is compared with.
        StrategyExpressionEvaluator.Check(Compare(StrategyTerm.Read(HourOf, now, NewYork), ">=", StrategyTerm.Const(9)), presets);
    }

    [Fact]
    public void Types_PreventMixingPricesInstantsAndDurations()
    {
        var presets = new PatternPresetLibrary();
        var price = StrategyTerm.Of(new PatternTerm(PatternTermKind.Close));
        var now = StrategyTerm.Now();
        void Refused(StrategyTerm left, StrategyTerm right) =>
            Assert.Throws<InvalidOperationException>(() =>
                StrategyExpressionEvaluator.Check(new StrategyComparison(left, ">", right), presets));

        Refused(price, now);
        Refused(now, StrategyTerm.During(TimeSpan.FromMinutes(5)));
        Refused(StrategyTerm.Binary(Add, now, now), now);
        Refused(StrategyTerm.Binary(Multiply, now, StrategyTerm.Const(2)), now);
        Refused(StrategyTerm.Read(HourOf, price, NewYork), StrategyTerm.Const(1));
        Refused(StrategyTerm.Unary(Absolute, now), now);
        Assert.Throws<InvalidOperationException>(() => StrategyExpressionEvaluator.Check(
            new StrategyComparison(price, "≈", price), presets));

        Assert.Equal(new StrategyType(StrategyValueKind.Duration),
            StrategyExpressionEvaluator.TypeOf(StrategyTerm.Binary(Subtract, now, StrategyTerm.OpenOf()), presets));
        Assert.Equal(new StrategyType(StrategyValueKind.Timestamp), StrategyExpressionEvaluator.TypeOf(
            StrategyTerm.Binary(Add, now, StrategyTerm.During(TimeSpan.FromHours(1))), presets));
        Assert.Equal(new StrategyType(StrategyValueKind.Number), StrategyExpressionEvaluator.TypeOf(
            StrategyTerm.Binary(Divide, StrategyTerm.During(TimeSpan.FromHours(1)), StrategyTerm.During(TimeSpan.FromMinutes(15))), presets));
        Assert.Equal(new StrategyType(StrategyValueKind.Number, NewYork), StrategyExpressionEvaluator.TypeOf(
            StrategyTerm.Binary(Subtract, StrategyTerm.Read(HourOf, now, NewYork), StrategyTerm.Const(9)), presets));
    }

    // ───────────── instants and durations ─────────────

    [Fact]
    public void DurationsBetweenEvents_AreTypedAndExact()
    {
        long start = Ns(2026, 3, 9, 13, 30);
        var bars = Enumerable.Range(0, 3).Select(i => Bar(start + i * Minute, 100, 101, 99, 100)).ToArray();
        var evaluator = At(start + 3 * Minute + 15_000_000_000L, bars).Evaluator; // 13:33:15
        var now = StrategyTerm.Now();

        var sinceOpen = Value(evaluator, StrategyTerm.Binary(Subtract, now, StrategyTerm.OpenOf(2)));
        Assert.Equal(StrategyValue.OfDuration(3 * Minute + 15_000_000_000L), sinceOpen);
        Assert.Equal(StrategyValue.OfTimestamp(start + 3 * Minute - 1), Value(evaluator, StrategyTerm.CloseOf()));
        Assert.Equal(StrategyValue.OfTimestamp(start + Minute), Value(evaluator, StrategyTerm.OpenOf(1)));
        Assert.Equal(StrategyValue.OfTimestamp(start + 2 * Minute),
            Value(evaluator, StrategyTerm.Binary(Add, StrategyTerm.OpenOf(2), StrategyTerm.During(TimeSpan.FromMinutes(2)))));
        Assert.Equal(StrategyValue.OfDuration(-90 * 1_000_000_000L), Value(evaluator,
            StrategyTerm.Binary(Multiply, StrategyTerm.During(TimeSpan.FromSeconds(-45)), StrategyTerm.Const(2))));
        Assert.Equal(StrategyValue.OfDuration(90 * 1_000_000_000L), Value(evaluator, StrategyTerm.Unary(Absolute,
            StrategyTerm.During(TimeSpan.FromSeconds(-90)))));
        Assert.Equal(4m, Value(evaluator, StrategyTerm.Binary(Divide,
            StrategyTerm.During(TimeSpan.FromHours(1)), StrategyTerm.During(TimeSpan.FromMinutes(15)))).Number);
        Assert.Equal(StrategyValue.OfDuration(StrategyValue.NanosecondsPerDay * 3), Value(evaluator, StrategyTerm.Binary(Subtract,
            StrategyTerm.OnDate(new DateOnly(2026, 3, 9), NewYork), StrategyTerm.OnDate(new DateOnly(2026, 3, 6), NewYork))));
        Assert.Equal(StrategyValue.OfDuration(90 * Minute), Value(evaluator, StrategyTerm.Binary(Subtract,
            StrategyTerm.Clock(11, 0, NewYork), StrategyTerm.Clock(9, 30, NewYork))));
        Assert.True(evaluator.Evaluate(Compare(StrategyTerm.Binary(Subtract, now, StrategyTerm.OpenOf(2)), ">=",
            StrategyTerm.During(TimeSpan.FromMinutes(3)))).Value);
        Assert.True(evaluator.Evaluate(Compare(now, "<", StrategyTerm.At(new DateTimeOffset(2026, 3, 9, 13, 34, 0, TimeSpan.Zero)))).Value);
    }

    [Fact]
    public void Clock_IsTheSimulatedTime_NeverTheComputerClock()
    {
        var evaluator = At(Ns(2020, 1, 2, 12, 0)).Evaluator;
        Assert.Equal(StrategyValue.OfDate(new DateOnly(2020, 1, 2), Utc),
            Value(evaluator, StrategyTerm.Read(DateOf, StrategyTerm.Now(), Utc)));
        Assert.True(evaluator.Evaluate(Compare(StrategyTerm.Now(), "<",
            StrategyTerm.At(new DateTimeOffset(2021, 1, 1, 0, 0, 0, TimeSpan.Zero)))).Value);
    }

    [Fact]
    public void FutureBars_AreRefusedAndMissingHistoryIsUnavailableNotFalse()
    {
        long start = Ns(2026, 3, 9, 13, 30);
        PriceActionCandle[] bars = [Bar(start, 100, 101, 99, 100)];
        var context = new StrategyMarketContext(new PatternPresetLibrary(), FuturesInstrument.Nq, Minute);
        // N closes at 13:30:59.999999999: evaluating it at 13:30:30 would read the future.
        Assert.Throws<InvalidOperationException>(() => context.MoveTo(start + Minute / 2, 1, i => bars[^(i + 1)]));

        var evaluator = At(start + Minute, bars).Evaluator;
        var result = evaluator.Evaluate(StrategyTerm.OpenOf(1));
        Assert.Null(result.Value);
        Assert.True(result.Missing);
        var comparison = evaluator.Evaluate(Compare(StrategyTerm.Now(), ">", StrategyTerm.OpenOf(1)));
        Assert.Null(comparison.Value);
        Assert.True(comparison.Missing);

        var empty = At(start).Evaluator;
        Assert.True(empty.Evaluate(StrategyTerm.CloseOf()).Missing);
        Assert.True(empty.Evaluate(StrategyTerm.Of(new PatternTerm(PatternTermKind.Close))).Missing);
    }

    // ───────────── reuse of Price Action Studio mathematics ─────────────

    [Fact]
    public void PriceLeaves_ReuseExistingPresetsAndNOffsets()
    {
        long start = Ns(2026, 3, 9, 13, 30);
        PriceActionCandle[] bars =
        [
            Bar(start, 100m, 102m, 98m, 101m),
            Bar(start + Minute, 101m, 105m, 100.5m, 104.25m)
        ];
        var evaluator = At(start + 2 * Minute, bars).Evaluator;

        Assert.Equal(3.25m, Value(evaluator, StrategyTerm.Of(Preset("Body"))).Number);
        Assert.Equal(4m, Value(evaluator, StrategyTerm.Of(Preset("Range") with { Offset = 1 })).Number);
        Assert.Equal(101m, Value(evaluator, StrategyTerm.Of(Preset("BodyHigh") with { Offset = 1 })).Number);
        // Close(N) − 5 × TickSize, NQ tick = 0.25.
        var stop = StrategyTerm.Binary(Subtract, StrategyTerm.Of(new PatternTerm(PatternTermKind.Close)),
            StrategyTerm.Binary(Multiply, StrategyTerm.Const(5), new StrategyTerm(TickSize)));
        Assert.Equal(103m, Value(evaluator, stop).Number);
        Assert.True(evaluator.Evaluate(StrategyTerm.Of(new PatternTerm(PatternTermKind.Close, Offset: 2))).Missing);
        // Body(N) > Body(N − 1) × 150 %, entirely inside the existing price language.
        var body = Preset("Body");
        Assert.True(evaluator.Evaluate(Compare(StrategyTerm.Of(body), ">", StrategyTerm.Of(new PatternTerm(PatternTermKind.Multiply,
            body with { Offset = 1 }, new PatternTerm(PatternTermKind.Percent, Value: 150))))).Value);
    }

    [Fact]
    public void InstrumentSources_ComeFromFuturesInstrument()
    {
        var nq = At(Ns(2026, 3, 9, 13, 30)).Evaluator;
        Assert.Equal(0.25m, Value(nq, new StrategyTerm(TickSize)).Number);
        Assert.Equal(5m, Value(nq, new StrategyTerm(TickValue)).Number);
        Assert.Equal(20m, Value(nq, new StrategyTerm(PointValue)).Number);

        var unknown = At(Ns(2026, 3, 9, 13, 30),
            instrument: new FuturesInstrument("X", FuturesInstrument.Nq.TickSizeFixed, null, "USD")).Evaluator;
        Assert.True(unknown.Evaluate(new StrategyTerm(TickValue)).Missing);
        Assert.True(unknown.Evaluate(new StrategyTerm(PointValue)).Missing);
    }

    // ───────────── logic and errors ─────────────

    [Fact]
    public void Groups_UseThreeValuedLogicAndReportEveryNode()
    {
        var evaluator = At(Ns(2026, 3, 9, 13, 30)).Evaluator;
        var truth = Compare(StrategyTerm.Const(1), "<", StrategyTerm.Const(2));
        var lie = Compare(StrategyTerm.Const(1), ">", StrategyTerm.Const(2));
        var missing = Compare(StrategyTerm.CloseOf(), ">", StrategyTerm.Now());
        var error = Compare(StrategyTerm.Binary(Divide, StrategyTerm.Const(1), StrategyTerm.Const(0)), ">", StrategyTerm.Const(0));

        Assert.True(evaluator.Evaluate(StrategyCondition.Any(missing, truth)).Value);
        Assert.False(evaluator.Evaluate(StrategyCondition.All(missing, lie)).Value);
        var unknown = evaluator.Evaluate(StrategyCondition.All(truth, missing));
        Assert.Null(unknown.Value);
        Assert.True(unknown.Missing);
        Assert.True(evaluator.Evaluate(missing.Not()).Missing);
        var failed = evaluator.Evaluate(StrategyCondition.All(truth, missing, error));
        Assert.False(failed.Missing);
        Assert.Equal("Division par zéro.", failed.Error);
        Assert.False(evaluator.Evaluate(StrategyCondition.Any(lie, lie)).Value);
        Assert.True(evaluator.Evaluate(StrategyCondition.All(lie.Not(), truth)).Value);

        var root = StrategyCondition.Any(truth, missing);
        evaluator.Evaluate(root);
        Assert.True(evaluator.ResultFor(truth.Id).Value);
        Assert.True(evaluator.ResultFor(missing.Id).Missing);
        Assert.True(evaluator.ResultFor(root.Id).Value);
    }

    [Fact]
    public void NumericFailures_AreErrorsNotUnavailableData()
    {
        var evaluator = At(Ns(2026, 3, 9, 13, 30)).Evaluator;
        var overflow = evaluator.Evaluate(StrategyTerm.Binary(Add,
            new StrategyTerm(TimestampConstant, Nanoseconds: long.MaxValue - 1), StrategyTerm.During(TimeSpan.FromHours(1))));
        Assert.Null(overflow.Value);
        Assert.False(overflow.Missing);
        Assert.Equal("Dépassement numérique.", overflow.Error);
        var zero = evaluator.Evaluate(StrategyTerm.Binary(Divide, StrategyTerm.During(TimeSpan.FromHours(1)),
            StrategyTerm.During(TimeSpan.Zero)));
        Assert.Equal("Division par zéro.", zero.Error);
    }

    [Fact]
    public void Descriptions_ShowEveryZoneExplicitly()
    {
        var library = new PatternPresetLibrary();
        Assert.Equal(
            "(TimeOfDay(CurrentTime) [America/New_York] >= 09:30 [America/New_York] AND " +
            "TimeOfDay(CurrentTime) [America/New_York] < 11:00 [America/New_York])",
            NewYorkWindow().Describe(library.Resolve));
        Assert.Equal("(CurrentTime − OpenTime(N − 2)) >= 00:30:00", Compare(
            StrategyTerm.Binary(Subtract, StrategyTerm.Now(), StrategyTerm.OpenOf(2)), ">=",
            StrategyTerm.During(TimeSpan.FromMinutes(30))).Describe(library.Resolve));
        Assert.Equal("NOT Hour(CurrentTime) [UTC] == 9", Compare(StrategyTerm.Read(HourOf, StrategyTerm.Now(), Utc), "==",
            StrategyTerm.Const(9)).Not().Describe(library.Resolve));
    }
}
