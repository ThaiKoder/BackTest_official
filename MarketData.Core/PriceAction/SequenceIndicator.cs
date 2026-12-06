namespace MarketData.Core.PriceAction;

public static class SequenceOutputKeys
{
    public const string Instances = "sequence.instances";
    public const string ActiveCount = "sequence.active_count";
    public const string ConfirmedCount = "sequence.confirmed_count";
    public const string InvalidatedCount = "sequence.invalidated_count";
    public const string ExpiredCount = "sequence.expired_count";
}

public sealed class SequenceMatcherIndicator : IPriceActionIndicator
{
    private PriceSequenceEngine? _engine;

    public IndicatorDescriptor Descriptor { get; } = new(
        "sequence.match",
        "Event sequence matcher",
        "Matches concurrent named event sequences with explicit terminal priorities.",
        IndicatorCategory.Sequence,
        new Version(1, 0),
        [new("events", IndicatorValueType.Sequence)],
        [
            new(SequenceOutputKeys.Instances, IndicatorValueType.SequenceState),
            new(SequenceOutputKeys.ActiveCount, IndicatorValueType.Number),
            new(SequenceOutputKeys.ConfirmedCount, IndicatorValueType.Number),
            new(SequenceOutputKeys.InvalidatedCount, IndicatorValueType.Number),
            new(SequenceOutputKeys.ExpiredCount, IndicatorValueType.Number)
        ],
        [
            new(
                "definitions",
                IndicatorParameterKind.Custom,
                typeof(IReadOnlyList<SequenceDefinition>),
                Array.Empty<SequenceDefinition>(),
                true)
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        _engine = new PriceSequenceEngine(
            parameters.Get<IReadOnlyList<SequenceDefinition>>("definitions"));
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        Reset();
        return history.Select(Update).ToArray();
    }

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceSequenceEngine engine = _engine
            ?? throw new InvalidOperationException("The sequence indicator is not initialized.");
        EventSequence events = update.Inputs["events"]
            .Require<EventSequence>(IndicatorValueType.Sequence);
        SequenceEngineResult result = engine.Process(events.Events);
        SequenceInstance[] instances = result.Instances.ToArray();
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [SequenceOutputKeys.Instances] = new(IndicatorValueType.SequenceState, result),
                [SequenceOutputKeys.ActiveCount] = Number(instances.Count(item =>
                    item.State is SequenceState.Forming or SequenceState.PendingConfirmation)),
                [SequenceOutputKeys.ConfirmedCount] = Number(instances.Count(item =>
                    item.State == SequenceState.Confirmed)),
                [SequenceOutputKeys.InvalidatedCount] = Number(instances.Count(item =>
                    item.State == SequenceState.Invalidated)),
                [SequenceOutputKeys.ExpiredCount] = Number(instances.Count(item =>
                    item.State == SequenceState.Expired))
            });
    }

    public void Reset() => _engine?.Reset();

    private static IndicatorValue Number(int value) =>
        new(IndicatorValueType.Number, (decimal)value);
}
