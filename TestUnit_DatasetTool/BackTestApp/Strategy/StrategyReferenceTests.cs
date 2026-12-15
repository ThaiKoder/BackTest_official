using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using static BacktestApp.Controls.PatternTermKind;
using F = BacktestApp.Strategy.StrategyObjectField;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyReferenceTests
{
    private static readonly long Minute = 60_000_000_000L;
    private static readonly long T0 = StrategyTime.FromUtc(new DateTimeOffset(2026, 3, 9, 13, 30, 0, TimeSpan.Zero));

    private static PriceActionCandle Bar(int i, decimal o, decimal h, decimal l, decimal c) => new(T0 + i * Minute, o, h, l, c, 1);

    // Bullish N creates a detection with a zone from N to N + 1 between Low(N) and High(N):
    // its right end is pending when the occurrence is detected.
    private sealed record Setup(PatternDocument Document, Guid Zone)
    {
        internal Guid PatternId => Document.Sequence.Id;
    }

    private static Setup Pattern()
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var n = doc.Sequence.Candles.Single().Id;
        var rule = PatternRule.Group([new(Guid.NewGuid(), new(n, new(Close), ">", new(Open)), [])]);
        var zone = new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, 0, 1,
            new(n, CandleCharacteristic.High), new(n, CandleCharacteristic.Low));
        doc = doc with { Name = "Zone", Conditions = rule, Sequence = PatternDocument.Link(doc.Sequence, rule), Rectangles = [zone] };
        return new(doc, zone.Id);
    }

    private static readonly PriceActionCandle[] Series =
    [
        Bar(0, 100m, 101m, 99m, 99.5m),
        Bar(1, 99.5m, 102m, 98m, 101m),       // occurrence A: zone [98; 102]
        Bar(2, 101m, 101.5m, 100m, 100.5m),
        Bar(3, 100.5m, 104m, 100m, 103.5m),   // occurrence B: zone [100; 104]
        Bar(4, 103.5m, 103.8m, 102m, 102.5m)
    ];

    private static StrategyPatternFeed Feed(Setup setup, int through)
    {
        var feed = new StrategyPatternFeed([setup.Document], Minute);
        for (int i = 0; i <= through; i++) feed.Append(Series[i]);
        return feed;
    }

    private static StrategyMarketContext At(StrategyPatternFeed feed)
    {
        var context = new StrategyMarketContext(new PatternPresetLibrary(), FuturesInstrument.Nq, Minute) { Occurrences = feed };
        var bars = feed.Bars;
        context.MoveTo(context.CloseTimeOf(bars[^1]), bars.Count, i => bars[bars.Count - 1 - i]);
        return context;
    }

    private static StrategyValue Value(StrategyExpressionEvaluator evaluator, StrategyTerm term)
    {
        var result = evaluator.Evaluate(term);
        Assert.True(result.Value.HasValue, result.Label);
        return result.Value!.Value;
    }

    private static readonly Guid Step1 = Guid.NewGuid();

    // Validates step 1 on occurrence A at its detection, then advances to bar 4.
    private static (StrategyPatternFeed Feed, StrategyMarketContext Context, StrategyExpressionEvaluator Evaluator)
        AfterStep1(Setup setup)
    {
        var feed = Feed(setup, 1);
        var a = Assert.Single(feed.OccurrencesOf(setup.PatternId));
        var validatedAt = T0 + 2 * Minute - 1;
        Assert.Equal(validatedAt, a.AvailableAtNanoseconds);
        for (int i = 2; i < Series.Length; i++) feed.Append(Series[i]);
        var context = At(feed);
        context.Bind(new StrategyStepBinding(Step1, validatedAt, a));
        return (feed, context, new StrategyExpressionEvaluator(context));
    }

    [Fact]
    public void StepReference_KeepsTheRetainedOccurrence_WhileLatestMovesOn()
    {
        var setup = Pattern();
        var (feed, _, evaluator) = AfterStep1(setup);
        Assert.Equal(2, feed.OccurrencesOf(setup.PatternId).Count);
        var fromStep = StrategyTerm.FromStep(Step1, setup.PatternId);
        var latest = new StrategyOccurrenceReference(setup.PatternId);

        Assert.Equal(102m, Value(evaluator, StrategyTerm.Object(fromStep, setup.Zone, F.Top)).Number);
        Assert.Equal(104m, Value(evaluator, StrategyTerm.Object(latest, setup.Zone, F.Top)).Number);
        Assert.Equal(T0 + Minute, Value(evaluator, StrategyTerm.OccurrenceField(fromStep, F.BarTime)).Integer);
        Assert.Equal(T0 + 3 * Minute, Value(evaluator, StrategyTerm.OccurrenceField(latest, F.BarTime)).Integer);
        Assert.Equal(T0 + 2 * Minute - 1, Value(evaluator, StrategyTerm.StepTime(Step1)).Integer);
        // Time elapsed since the validation of step 1, with the generic operators.
        Assert.Equal(StrategyValue.OfDuration(3 * Minute), Value(evaluator,
            StrategyTerm.Binary(StrategyTermKind.Subtract, StrategyTerm.CloseOf(), StrategyTerm.StepTime(Step1))));
    }

    [Fact]
    public void CapturedState_IsFrozenAtValidation_WhileTheLiveStateFollowsTheDrawing()
    {
        var setup = Pattern();
        var (feed, context, evaluator) = AfterStep1(setup);
        var fromStep = StrategyTerm.FromStep(Step1, setup.PatternId);

        // At detection the right end (N + 1) did not exist yet.
        var captured = evaluator.Evaluate(StrategyTerm.Object(fromStep, setup.Zone, F.End));
        Assert.True(captured.Missing, captured.Label);
        Assert.Equal(T0 + 2 * Minute, Value(evaluator, StrategyTerm.Object(fromStep, setup.Zone, F.End, live: true)).Integer);

        // A capture made now sees the end, without altering the binding.
        var now = feed.Capture(context.Steps[Step1].Occurrence!);
        context.Bind(new StrategyStepBinding(Step1, context.Steps[Step1].ValidatedAtNanoseconds, now));
        Assert.Equal(T0 + 2 * Minute, Value(evaluator, StrategyTerm.Object(fromStep, setup.Zone, F.End)).Integer);
    }

    [Fact]
    public void OccurrencePrice_StaysAttachedToTheOccurrenceBar()
    {
        var setup = Pattern();
        var (_, _, evaluator) = AfterStep1(setup);
        var fromStep = StrategyTerm.FromStep(Step1, setup.PatternId);
        var latest = new StrategyOccurrenceReference(setup.PatternId);
        decimal At(StrategyOccurrenceReference reference, PatternTermKind kind, int offset = 0) =>
            Value(evaluator, StrategyTerm.AtOccurrence(reference, new PatternTerm(kind, Offset: offset))).Number;

        Assert.Equal(102m, At(fromStep, High));
        Assert.Equal(101m, At(fromStep, High, 1));
        Assert.Equal(104m, At(latest, High));
        Assert.Equal(101.5m, At(latest, High, 1));
        Assert.Equal(4m, Value(evaluator, StrategyTerm.AtOccurrence(fromStep,
            new PatternTerm(Subtract, new(High), new(Low)))).Number);
        // The current bar is restored after each occurrence read.
        Assert.Equal(103.8m, Value(evaluator, StrategyTerm.Of(new PatternTerm(High))).Number);
        Assert.Equal(101.5m, Value(evaluator, StrategyTerm.Of(new PatternTerm(High, Offset: 2))).Number);
        // Before the occurrence bar there is no history.
        Assert.True(evaluator.Evaluate(StrategyTerm.AtOccurrence(fromStep, new PatternTerm(High, Offset: 2))).Missing);
    }

    [Fact]
    public void UnvalidatedFutureOrMismatchedStepBindings_AreReportedExplicitly()
    {
        var setup = Pattern();
        var (feed, context, evaluator) = AfterStep1(setup);
        var fromStep = StrategyTerm.FromStep(Step1, setup.PatternId);
        var top = StrategyTerm.Object(fromStep, setup.Zone, F.Top);

        context.Bind(new StrategyStepBinding(Step1, context.CurrentTimeNanoseconds + 1, feed.OccurrencesOf(setup.PatternId)[0]));
        Assert.True(evaluator.Evaluate(top).Missing);
        Assert.True(evaluator.Evaluate(StrategyTerm.StepTime(Step1)).Missing);

        context.Bind(new StrategyStepBinding(Step1, T0, null));
        var none = evaluator.Evaluate(top);
        Assert.False(none.Missing);
        Assert.Equal("Cette étape n'a retenu aucune occurrence.", none.Error);
        Assert.Equal(T0, Value(evaluator, StrategyTerm.StepTime(Step1)).Integer);

        var other = Pattern();
        var foreign = evaluator.Evaluate(StrategyTerm.Object(StrategyTerm.FromStep(Step1, other.PatternId), setup.Zone, F.Top));
        Assert.Equal("Cette étape n'a retenu aucune occurrence.", foreign.Error);
        context.Bind(new StrategyStepBinding(Step1, T0, feed.OccurrencesOf(setup.PatternId)[0]));
        foreign = evaluator.Evaluate(StrategyTerm.Object(StrategyTerm.FromStep(Step1, other.PatternId), setup.Zone, F.Top));
        Assert.Equal("L'étape a retenu un autre pattern.", foreign.Error);

        context.Unbind(Step1);
        Assert.True(evaluator.Evaluate(top).Missing);
        context.Bind(new StrategyStepBinding(Step1, T0, null));
        context.ClearSteps();
        Assert.Empty(context.Steps);
    }

    [Fact]
    public void Rewind_RestoresExactlyTheStateOfTheShorterPast()
    {
        var setup = Pattern();
        var rewound = Feed(setup, 4);
        rewound.Rewind(2);
        var fresh = Feed(setup, 1);
        static object Shape(StrategyPatternFeed feed, Guid id) => feed.OccurrencesOf(id)
            .Select(o => (o.Key, o.Rank, o.AvailableAtNanoseconds, Live: feed.Live(o.Key, o.Objects[0].DrawingId)!.Value.State.Times.End))
            .ToArray().Aggregate("", (text, item) => text + item);
        Assert.Equal(Shape(fresh, setup.PatternId), Shape(rewound, setup.PatternId));
        Assert.Equal(2, rewound.Bars.Count);

        for (int i = 2; i < Series.Length; i++) { rewound.Append(Series[i]); fresh.Append(Series[i]); }
        Assert.Equal(Shape(Feed(setup, 4), setup.PatternId), Shape(rewound, setup.PatternId));
        Assert.Equal(Shape(fresh, setup.PatternId), Shape(rewound, setup.PatternId));
    }

    [Fact]
    public void ReferenceScope_ReportsMissingAndOutOfOrderReferences()
    {
        var setup = Pattern();
        var presets = new PatternPresetLibrary();
        var line = new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Top, 0, 1,
            new(setup.Document.Sequence.Candles.Single().Id, CandleCharacteristic.High), new(Guid.Empty, CandleCharacteristic.Low))
        { Options = new() { Kind = PatternDrawingKind.HorizontalLine, Style = new(ShowFill: false) } };
        var withLine = setup.Document with { Rectangles = [.. setup.Document.Rectangles, line] };
        var patterns = new Dictionary<Guid, PatternDocument> { [setup.PatternId] = withLine };
        var step2 = Guid.NewGuid();
        var scope = new StrategyReferenceScope(patterns, [new(Step1, "Étape 1", setup.PatternId), new(step2, "Étape 2", null)]);
        void Ok(StrategyTerm term) => StrategyExpressionEvaluator.Check(
            new StrategyComparison(term, "==", term), presets, scope: scope);
        string Refused(StrategyTerm term) => Assert.Throws<InvalidOperationException>(() => Ok(term)).Message;

        var latest = new StrategyOccurrenceReference(setup.PatternId);
        var fromStep = StrategyTerm.FromStep(Step1, setup.PatternId);
        Ok(StrategyTerm.Object(latest, setup.Zone, F.Top));
        Ok(StrategyTerm.Object(fromStep, setup.Zone, F.Top));
        Ok(StrategyTerm.LineAt(fromStep, line.Id, StrategyTerm.CloseOf()));
        Ok(StrategyTerm.AtOccurrence(fromStep, new PatternTerm(High)));
        Ok(StrategyTerm.StepTime(step2));

        Assert.Contains("Pattern référencé introuvable", Refused(StrategyTerm.Object(new(Guid.NewGuid()), setup.Zone, F.Top)));
        Assert.Contains("Dessin introuvable", Refused(StrategyTerm.Object(latest, Guid.NewGuid(), F.Top)));
        Assert.Contains("concerne une ligne", Refused(StrategyTerm.Object(latest, setup.Zone, F.Price1)));
        Assert.Contains("concerne une ligne", Refused(StrategyTerm.LineAt(latest, setup.Zone, StrategyTerm.CloseOf())));
        Assert.Contains("étape supprimée ou placée après", Refused(StrategyTerm.StepTime(Guid.NewGuid())));
        Assert.Contains("étape supprimée ou placée après",
            Refused(StrategyTerm.Object(StrategyTerm.FromStep(Guid.NewGuid(), setup.PatternId), setup.Zone, F.Top)));
        Assert.Contains("ne retient pas ce pattern",
            Refused(StrategyTerm.Object(StrategyTerm.FromStep(step2, setup.PatternId), setup.Zone, F.Top)));
        // Without a scope only the types are checked.
        StrategyExpressionEvaluator.Check(new StrategyComparison(StrategyTerm.StepTime(Guid.NewGuid()), "==",
            StrategyTerm.StepTime(Guid.NewGuid())), presets);
    }
}
