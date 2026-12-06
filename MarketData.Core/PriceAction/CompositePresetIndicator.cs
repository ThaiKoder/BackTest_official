namespace MarketData.Core.PriceAction;

public static class CompositeOutputKeys
{
    public const string Match = "composite.match";
    public const string Bias = "composite.bias";
    public const string Version = "composite.version";
    public const string CriterionCount = "composite.criterion_count";
}

public sealed class CompositePresetIndicator : IPriceActionIndicator
{
    private readonly CompositePresetRegistry _registry;
    private CompositePreset? _preset;
    private IReadOnlyDictionary<string, decimal> _overrides =
        new Dictionary<string, decimal>();

    public CompositePresetIndicator(CompositePresetRegistry? registry = null)
    {
        _registry = registry ?? DefaultCompositePresets.Create();
    }

    public IndicatorDescriptor Descriptor { get; } = new(
        "composite.preset",
        "Composite preset",
        "Evaluates a versioned, user-configurable composite preset on shared atomic outputs.",
        IndicatorCategory.Composite,
        new Version(1, 0),
        [new("context", IndicatorValueType.CompositeContext)],
        [
            new(CompositeOutputKeys.Match, IndicatorValueType.Boolean),
            new(CompositeOutputKeys.Bias, IndicatorValueType.Number),
            new(CompositeOutputKeys.Version, IndicatorValueType.Number),
            new(CompositeOutputKeys.CriterionCount, IndicatorValueType.Number)
        ],
        [
            new("presetId", IndicatorParameterKind.Custom, typeof(string), string.Empty, true),
            new(
                "parameterOverrides",
                IndicatorParameterKind.Custom,
                typeof(IReadOnlyDictionary<string, decimal>),
                new Dictionary<string, decimal>())
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        string id = parameters.Get<string>("presetId");
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        _preset = _registry.Get(id);
        _overrides = parameters.Get<IReadOnlyDictionary<string, decimal>>("parameterOverrides");
        CompositePresetEvaluator.ResolveParameters(_preset.Parameters, _overrides);
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return history.Select(Update).ToArray();
    }

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        CompositePreset preset = _preset
            ?? throw new InvalidOperationException("The composite preset indicator is not initialized.");
        CompositeObservation observation = update.Inputs["context"]
            .Require<CompositeObservation>(IndicatorValueType.CompositeContext);
        bool match = CompositePresetEvaluator.Evaluate(preset, observation, _overrides);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [CompositeOutputKeys.Match] = new(IndicatorValueType.Boolean, match),
                [CompositeOutputKeys.Bias] = Number((decimal)preset.Bias),
                [CompositeOutputKeys.Version] = Number(preset.Version.Major),
                [CompositeOutputKeys.CriterionCount] = Number(preset.Criteria.Count)
            });
    }

    public void Reset()
    {
    }

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);
}
