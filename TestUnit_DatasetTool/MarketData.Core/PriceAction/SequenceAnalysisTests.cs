using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class SequenceAnalysisTests
{
    [Fact]
    public void Ordered_Sequence_Confirms_And_Preserves_Named_References()
    {
        SequenceDefinition definition = Definition(
            "swing",
            Step("high", "high"),
            Step("low", "low"),
            Step("second_high", "high"));
        var engine = new PriceSequenceEngine([definition]);
        PriceActionEvent first = Event("high", 10);
        PriceActionEvent low = Event("low", 20);
        PriceActionEvent second = Event("high", 30);

        engine.Process(first);
        engine.Process(low);
        SequenceInstance instance = Assert.Single(engine.Process(second).Instances
            .Where(item => item.State == SequenceState.Confirmed));

        Assert.Equal(first, Assert.Single(instance.GetReferences("high")));
        Assert.Equal(low, Assert.Single(instance.GetReferences("low")));
        Assert.Equal(second, Assert.Single(instance.GetReferences("second_high")));
        Assert.Equal(30, instance.FormationTimestampNanoseconds);
        Assert.Equal(30, instance.ConfirmationTimestampNanoseconds);
    }

    [Fact]
    public void Confirmation_Is_Detected_Now_And_Never_Backdated_To_Formation()
    {
        var definition = new SequenceDefinition(
            "confirmed-later",
            [Step("setup", "setup")],
            ConfirmationEventKinds: Kinds("confirm"));
        var engine = new PriceSequenceEngine([definition]);

        SequenceInstance pending = Assert.Single(engine.Process(Event("setup", 10)).Instances);
        SequenceInstance confirmed = Assert.Single(engine.Process(Event("confirm", 25)).Instances);

        Assert.Equal(SequenceState.PendingConfirmation, pending.State);
        Assert.Equal(10, pending.FormationTimestampNanoseconds);
        Assert.Null(pending.ConfirmationTimestampNanoseconds);
        Assert.Equal(SequenceState.Confirmed, confirmed.State);
        Assert.Equal(25, confirmed.ConfirmationTimestampNanoseconds);
        Assert.Equal(25, confirmed.LastDetectionTimestampNanoseconds);
    }

    [Fact]
    public void Overlapping_Instances_Do_Not_Mix_Their_Event_References()
    {
        var engine = new PriceSequenceEngine(
            [Definition("double-top", Step("first", "high"), Step("middle", "low"), Step("second", "high"))]);
        engine.Process(Event("high", 0));
        engine.Process(Event("low", 10));
        engine.Process(Event("high", 20));
        engine.Process(Event("low", 30));
        SequenceEngineResult result = engine.Process(Event("high", 40));

        SequenceInstance[] confirmed = result.Instances
            .Where(item => item.State == SequenceState.Confirmed)
            .OrderBy(item => item.StartedAtNanoseconds)
            .ToArray();

        Assert.Equal(2, confirmed.Length);
        Assert.Equal([0L, 20L], confirmed[0].GetReferences("first")
            .Concat(confirmed[0].GetReferences("second"))
            .Select(item => item.DetectionTimestampNanoseconds));
        Assert.Equal([20L, 40L], confirmed[1].GetReferences("first")
            .Concat(confirmed[1].GetReferences("second"))
            .Select(item => item.DetectionTimestampNanoseconds));
        Assert.Equal(10, Assert.Single(confirmed[0].GetReferences("middle"))
            .DetectionTimestampNanoseconds);
        Assert.Equal(30, Assert.Single(confirmed[1].GetReferences("middle"))
            .DetectionTimestampNanoseconds);
    }

    [Fact]
    public void Optional_Step_Can_Be_Captured_Or_Skipped()
    {
        var optional = new SequenceStepDefinition("optional", Kinds("x"), IsOptional: true);
        var engine = new PriceSequenceEngine(
            [Definition("optional", Step("start", "a"), optional, Step("end", "b"))]);
        engine.Process(Event("a", 0));
        engine.Process(Event("b", 10));
        engine.Process(Event("a", 20));
        engine.Process(Event("x", 25));
        SequenceEngineResult result = engine.Process(Event("b", 30));

        SequenceInstance[] confirmed = result.Instances
            .Where(item => item.State == SequenceState.Confirmed)
            .OrderBy(item => item.StartedAtNanoseconds)
            .ToArray();

        Assert.Equal(2, confirmed.Length);
        Assert.False(confirmed[0].References.ContainsKey("optional"));
        Assert.Equal("x", Assert.Single(confirmed[1].GetReferences("optional")).Kind);
    }

    [Fact]
    public void Repetitions_And_Minimum_Distance_Are_Enforced()
    {
        var repeated = new SequenceStepDefinition(
            "repeated", Kinds("a"), MinimumOccurrences: 2, MaximumOccurrences: 3);
        var spaced = new SequenceStepDefinition(
            "end", Kinds("b"), MinimumDistanceNanoseconds: 10);
        var engine = new PriceSequenceEngine([Definition("repeat", repeated, spaced)]);
        engine.Process(Event("a", 0));
        engine.Process(Event("a", 5));
        engine.Process(Event("b", 12));

        Assert.DoesNotContain(engine.Process(Event("noop", 14)).Instances,
            item => item.State == SequenceState.Confirmed);
        SequenceInstance confirmed = Assert.Single(engine.Process(Event("b", 15)).Instances
            .Where(item => item.State == SequenceState.Confirmed));

        Assert.Equal(2, confirmed.GetReferences("repeated").Count);
    }

    [Fact]
    public void Consecutive_Step_Invalidates_On_Unexpected_Event()
    {
        var consecutive = new SequenceStepDefinition(
            "end", Kinds("b"), RequiresConsecutive: true);
        var engine = new PriceSequenceEngine(
            [Definition("consecutive", Step("start", "a"), consecutive)]);
        engine.Process(Event("a", 0));

        SequenceInstance invalidated = Assert.Single(engine.Process(Event("x", 10)).Instances);

        Assert.Equal(SequenceState.Invalidated, invalidated.State);
        Assert.Equal(10, invalidated.InvalidationTimestampNanoseconds);
    }

    [Fact]
    public void Expiration_Uses_Detection_Time_Not_Theoretical_Deadline()
    {
        var definition = new SequenceDefinition(
            "expires",
            [Step("start", "a"), Step("end", "b")],
            ExpirationNanoseconds: 15);
        var engine = new PriceSequenceEngine([definition]);
        engine.Process(Event("a", 0));

        SequenceInstance expired = Assert.Single(engine.Process(Event("x", 20)).Instances);

        Assert.Equal(SequenceState.Expired, expired.State);
        Assert.Equal(20, expired.ExpirationTimestampNanoseconds);
    }

    [Fact]
    public void Step_Maximum_Delay_Expires_An_Incomplete_Instance()
    {
        var delayed = new SequenceStepDefinition(
            "end", Kinds("b"), MaximumDelayNanoseconds: 5);
        var engine = new PriceSequenceEngine(
            [Definition("step-delay", Step("start", "a"), delayed)]);
        engine.Process(Event("a", 0));

        SequenceInstance expired = Assert.Single(engine.Process(Event("b", 6)).Instances);

        Assert.Equal(SequenceState.Expired, expired.State);
        Assert.False(expired.References.ContainsKey("end"));
    }

    [Fact]
    public void Explicit_Priority_Resolves_Simultaneous_Confirmation_And_Invalidation()
    {
        var invalidationFirst = new SequenceDefinition(
            "invalid-first",
            [Step("setup", "a")],
            Kinds("decision"),
            Kinds("decision"));
        var confirmationFirst = invalidationFirst with
        {
            Id = "confirm-first",
            TransitionPriority =
            [
                SequenceTerminalTransition.Confirmation,
                SequenceTerminalTransition.Invalidation,
                SequenceTerminalTransition.Expiration
            ]
        };
        var engine = new PriceSequenceEngine([invalidationFirst, confirmationFirst]);
        engine.Process(Event("a", 0));

        SequenceEngineResult result = engine.Process(Event("decision", 10));

        Assert.Equal(SequenceState.Invalidated, Assert.Single(result.Instances
            .Where(item => item.DefinitionId == "invalid-first")).State);
        Assert.Equal(SequenceState.Confirmed, Assert.Single(result.Instances
            .Where(item => item.DefinitionId == "confirm-first")).State);
    }

    [Fact]
    public void Duplicate_Events_Are_Ignored_And_Instance_Ids_Are_Deterministic()
    {
        SequenceDefinition definition = Definition("single", Step("only", "a"));
        PriceActionEvent occurrence = Event("a", 0);
        var first = new PriceSequenceEngine([definition]);
        var second = new PriceSequenceEngine([definition]);

        SequenceEngineResult initial = first.Process(occurrence);
        SequenceEngineResult duplicate = first.Process(occurrence);
        SequenceEngineResult replay = second.Process(occurrence);
        first.Reset();
        SequenceEngineResult afterReset = first.Process(occurrence);

        Assert.Single(duplicate.Instances);
        Assert.Empty(duplicate.ChangedInstances);
        Assert.Equal(Assert.Single(initial.Instances).Id, Assert.Single(replay.Instances).Id);
        Assert.Single(afterReset.ChangedInstances);
    }

    [Fact]
    public void Invalid_Event_Timestamps_Are_Rejected()
    {
        var engine = new PriceSequenceEngine([Definition("single", Step("only", "a"))]);
        var antedated = new PriceActionEvent(
            Guid.NewGuid(), "a", 20, 10, ConfirmationState.Confirmed, 10);
        var invalidatedWithoutTimestamp = new PriceActionEvent(
            Guid.NewGuid(), "a", 10, 10, ConfirmationState.Invalidated);

        Assert.Throws<ArgumentException>(() => engine.Process(antedated));
        Assert.Throws<ArgumentException>(() => engine.Process(invalidatedWithoutTimestamp));
    }

    [Fact]
    public void Indicator_Processes_Only_New_Events_From_A_Cumulative_Sequence()
    {
        SequenceDefinition definition = Definition("ab", Step("start", "a"), Step("end", "b"));
        var indicator = new SequenceMatcherIndicator();
        indicator.Initialize(Initialization([definition]));
        PriceActionEvent first = Event("a", 0);
        PriceActionEvent second = Event("b", 10);
        indicator.Update(Update(0, [first]));

        IndicatorResult result = indicator.Update(Update(10, [first, second]));
        SequenceEngineResult state = result.Outputs[SequenceOutputKeys.Instances]
            .Require<SequenceEngineResult>(IndicatorValueType.SequenceState);

        Assert.Single(state.Instances.Where(item => item.State == SequenceState.Confirmed));
        Assert.Equal(1m, result.Outputs[SequenceOutputKeys.ConfirmedCount]
            .Require<decimal>(IndicatorValueType.Number));
    }

    [Fact]
    public void Default_Catalog_Registers_Sequence_Matcher()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<SequenceMatcherIndicator>(registry.Create("sequence.match"));
    }

    private static SequenceDefinition Definition(
        string id,
        params SequenceStepDefinition[] steps) => new(id, steps);

    private static SequenceStepDefinition Step(string key, string kind) =>
        new(key, Kinds(kind));

    private static IReadOnlySet<string> Kinds(params string[] values) =>
        new HashSet<string>(values, StringComparer.Ordinal);

    private static PriceActionEvent Event(string kind, long timestamp) => new(
        Guid.NewGuid(),
        kind,
        timestamp,
        timestamp,
        ConfirmationState.Confirmed,
        timestamp);

    private static IndicatorInitializationContext Initialization(
        IReadOnlyList<SequenceDefinition> definitions) => new(
            "NQZ26",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?> { ["definitions"] = definitions });

    private static IndicatorUpdateContext Update(
        long timestamp,
        IReadOnlyList<PriceActionEvent> events) => new(
            timestamp,
            timestamp,
            null,
            new Dictionary<string, IndicatorValue>
            {
                ["events"] = new(
                    IndicatorValueType.Sequence,
                    new EventSequence(Guid.NewGuid(), events, ConfirmationState.Confirmed))
            });
}
