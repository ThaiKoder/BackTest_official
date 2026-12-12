namespace MarketData.Core.PriceAction;

public static class InteractionOutputKeys
{
    public const string Target = "interaction.target";
    public const string Events = "interaction.events";
    public const string PenetrationDepth = "interaction.penetration_depth";
    public const string MaximumExcursion = "interaction.maximum_excursion";
    public const string TimeInside = "interaction.time_inside";
    public const string TimeOutside = "interaction.time_outside";
    public const string IsInside = "interaction.is_inside";
}

public sealed class LevelInteractionTargetIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = TargetDescriptor(
        "interaction.target.level", "Level interaction target", IndicatorValueType.Level);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceLevel level = update.Inputs["value"].Require<PriceLevel>(IndicatorValueType.Level);
        return Result(update.TimestampNanoseconds, new HorizontalInteractionTarget(level));
    }

    public void Reset()
    {
    }

    internal static IndicatorDescriptor TargetDescriptor(
        string id,
        string name,
        IndicatorValueType inputType) => new(
            id,
            name,
            "Adapts a typed price object to the generic interaction target contract.",
            IndicatorCategory.Interaction,
            new Version(1, 0),
            [new("value", inputType)],
            [new(InteractionOutputKeys.Target, IndicatorValueType.InteractionTarget)],
            [],
            0);

    internal static IndicatorResult Result(long timestamp, IPriceInteractionTarget target) => new(
        timestamp,
        new Dictionary<string, IndicatorValue>
        {
            [InteractionOutputKeys.Target] = new(IndicatorValueType.InteractionTarget, target)
        });
}

public sealed class ZoneInteractionTargetIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = LevelInteractionTargetIndicator.TargetDescriptor(
        "interaction.target.zone", "Zone interaction target", IndicatorValueType.Zone);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceZone zone = update.Inputs["value"].Require<PriceZone>(IndicatorValueType.Zone);
        return LevelInteractionTargetIndicator.Result(
            update.TimestampNanoseconds, new ZoneInteractionTarget(zone));
    }

    public void Reset()
    {
    }
}

public sealed class LineInteractionTargetIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = LevelInteractionTargetIndicator.TargetDescriptor(
        "interaction.target.line", "Line interaction target", IndicatorValueType.Line);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceLine line = update.Inputs["value"].Require<PriceLine>(IndicatorValueType.Line);
        Guid id = PriceObjectIdentity.Create(
            "line-target", 0, "geometry", line.Slope, line.Intercept, line.OriginX, line.XScale);
        return LevelInteractionTargetIndicator.Result(
            update.TimestampNanoseconds, new LineInteractionTarget(id, line));
    }

    public void Reset()
    {
    }
}

public sealed class CurveInteractionTargetIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = LevelInteractionTargetIndicator.TargetDescriptor(
        "interaction.target.curve", "Curve interaction target", IndicatorValueType.Curve);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceCurve curve = update.Inputs["value"].Require<PriceCurve>(IndicatorValueType.Curve);
        Guid id = PriceObjectIdentity.Create(
            "curve-target", 0, "geometry",
            curve.Coefficients.Append(curve.DomainStart).Append(curve.DomainEnd).ToArray());
        return LevelInteractionTargetIndicator.Result(
            update.TimestampNanoseconds, new CurveInteractionTarget(id, curve));
    }

    public void Reset()
    {
    }
}

public sealed class PriceInteractionIndicator : IPriceActionIndicator
{
    private PriceInteractionDetector? _detector;
    private Guid? _targetId;
    private readonly List<PriceActionEvent> _events = [];
    private InteractionOptions _options = new();

    public IndicatorDescriptor Descriptor { get; } = new(
        "interaction.detect",
        "Price interaction detector",
        "Emits unique transition events for levels, zones, lines and curves.",
        IndicatorCategory.Interaction,
        new Version(1, 0),
        [new("target", IndicatorValueType.InteractionTarget)],
        [
            new(InteractionOutputKeys.Events, IndicatorValueType.Sequence),
            new(InteractionOutputKeys.PenetrationDepth, IndicatorValueType.Number),
            new(InteractionOutputKeys.MaximumExcursion, IndicatorValueType.Number),
            new(InteractionOutputKeys.TimeInside, IndicatorValueType.Number),
            new(InteractionOutputKeys.TimeOutside, IndicatorValueType.Number),
            new(InteractionOutputKeys.IsInside, IndicatorValueType.Boolean)
        ],
        [
            new("source", IndicatorParameterKind.Source, typeof(InteractionPriceSource), InteractionPriceSource.Close),
            new("tolerance", IndicatorParameterKind.Tolerance, typeof(decimal), 0m),
            new("direction", IndicatorParameterKind.Direction, typeof(PriceDirection), PriceDirection.Neutral),
            new("minimumDepth", IndicatorParameterKind.Threshold, typeof(decimal), 0m),
            new("minimumDistance", IndicatorParameterKind.MinimumDistance, typeof(decimal), 0m),
            new("requiredCloses", IndicatorParameterKind.MinimumOccurrences, typeof(int), 1),
            new("minimumDurationNanoseconds", IndicatorParameterKind.MinimumDuration, typeof(long), 0L),
            new("maximumDurationNanoseconds", IndicatorParameterKind.MaximumDuration, typeof(long?), null),
            new("confirmationMode", IndicatorParameterKind.ConfirmationMode, typeof(ConfirmationMode), ConfirmationMode.Immediate),
            new("countConsecutiveTouches", IndicatorParameterKind.Custom, typeof(bool), false)
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        _options = new InteractionOptions(
            parameters.Get<InteractionPriceSource>("source"),
            parameters.Get<decimal>("tolerance"),
            parameters.Get<PriceDirection>("direction"),
            parameters.Get<decimal>("minimumDepth"),
            parameters.Get<decimal>("minimumDistance"),
            parameters.Get<int>("requiredCloses"),
            parameters.Get<long>("minimumDurationNanoseconds"),
            parameters.Values["maximumDurationNanoseconds"] as long?,
            parameters.Get<ConfirmationMode>("confirmationMode"),
            parameters.Get<bool>("countConsecutiveTouches"));
        Reset();
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: true);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceActionCandle candle = update.Candle
            ?? throw new InvalidOperationException("Price interactions require an OHLC candle.");
        IPriceInteractionTarget target = update.Inputs["target"]
            .Require<IPriceInteractionTarget>(IndicatorValueType.InteractionTarget);
        if (_targetId.HasValue && _targetId != target.Id)
        {
            throw new InvalidOperationException("An interaction detector cannot change target without reset.");
        }

        _targetId = target.Id;
        _detector ??= new PriceInteractionDetector(target, _options);
        InteractionUpdateResult result = _detector.Update(candle);
        _events.AddRange(result.Events);
        ConfirmationState sequenceState = _events.Any(item => item.State == ConfirmationState.Provisional)
            ? ConfirmationState.Provisional
            : ConfirmationState.Confirmed;
        var sequence = new EventSequence(target.Id, _events.ToArray(), sequenceState);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [InteractionOutputKeys.Events] = new(IndicatorValueType.Sequence, sequence),
                [InteractionOutputKeys.PenetrationDepth] = Number(result.PenetrationDepth),
                [InteractionOutputKeys.MaximumExcursion] = Number(result.MaximumExcursion),
                [InteractionOutputKeys.TimeInside] = Number(result.TimeInsideNanoseconds),
                [InteractionOutputKeys.TimeOutside] = Number(result.TimeOutsideNanoseconds),
                [InteractionOutputKeys.IsInside] = new(IndicatorValueType.Boolean, result.IsInside)
            });
    }

    public void Reset()
    {
        _detector?.Reset();
        _detector = null;
        _targetId = null;
        _events.Clear();
    }

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);
}
