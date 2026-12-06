namespace MarketData.Core.PriceAction;

public static class GapOutputKeys
{
    public const string Opening = "gap.opening";
    public const string Range = "gap.range";
    public const string Value = "gap.value";
    public const string Zone = "gap.zone";
    public const string Direction = "gap.direction";
    public const string Size = "gap.size";
    public const string Upper = "gap.upper";
    public const string Lower = "gap.lower";
    public const string FillRatio = "gap.fill_ratio";
    public const string RemainingSize = "gap.remaining_size";
    public const string Age = "gap.age";
    public const string FillDuration = "gap.fill_duration";
    public const string IsFilled = "gap.is_filled";
}

public sealed class GapIndicator : IPriceActionIndicator
{
    private PriceGapEngine? _engine;

    public IndicatorDescriptor Descriptor { get; } = new(
        "gap.detect_and_track",
        "Gap detector and tracker",
        "Distinguishes opening and range gaps and tracks persistent fill metrics.",
        IndicatorCategory.Gap,
        new Version(1, 0),
        [],
        [
            new(GapOutputKeys.Opening, IndicatorValueType.Gap),
            new(GapOutputKeys.Range, IndicatorValueType.Gap),
            new(GapOutputKeys.Value, IndicatorValueType.Gap),
            new(GapOutputKeys.Zone, IndicatorValueType.Zone),
            new(GapOutputKeys.Direction, IndicatorValueType.Number),
            new(GapOutputKeys.Size, IndicatorValueType.Number),
            new(GapOutputKeys.Upper, IndicatorValueType.Number),
            new(GapOutputKeys.Lower, IndicatorValueType.Number),
            new(GapOutputKeys.FillRatio, IndicatorValueType.Number),
            new(GapOutputKeys.RemainingSize, IndicatorValueType.Number),
            new(GapOutputKeys.Age, IndicatorValueType.Number),
            new(GapOutputKeys.FillDuration, IndicatorValueType.Number),
            new(GapOutputKeys.IsFilled, IndicatorValueType.Boolean)
        ],
        [new("minimumSize", IndicatorParameterKind.Threshold, typeof(decimal), 0m)],
        2);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        _engine = new PriceGapEngine(parameters.Get<decimal>("minimumSize"));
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
        PriceGapEngine engine = _engine
            ?? throw new InvalidOperationException("The gap indicator is not initialized.");
        PriceActionCandle candle = update.Candle
            ?? throw new InvalidOperationException("Gap detection requires an OHLC candle.");
        GapEngineResult result = engine.Update(candle);
        PriceGap? opening = result.CreatedGaps.LastOrDefault(item => item.Kind == PriceGapKind.Opening);
        PriceGap? range = result.CreatedGaps.LastOrDefault(item => item.Kind == PriceGapKind.Range);
        var outputs = new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
        {
            [GapOutputKeys.Opening] = GapValue(opening, "No opening gap was created."),
            [GapOutputKeys.Range] = GapValue(range, "No range gap was created.")
        };

        if (result.SelectedGap is not GapMetrics selected)
        {
            AddMissingMetrics(outputs);
        }
        else
        {
            PriceGap gap = selected.Gap;
            outputs[GapOutputKeys.Value] = new(IndicatorValueType.Gap, gap);
            outputs[GapOutputKeys.Zone] = new(IndicatorValueType.Zone, gap.Zone);
            outputs[GapOutputKeys.Direction] = Number((decimal)gap.Direction);
            outputs[GapOutputKeys.Size] = Number(gap.InitialSize);
            outputs[GapOutputKeys.Upper] = Number(gap.Zone.Upper);
            outputs[GapOutputKeys.Lower] = Number(gap.Zone.Lower);
            outputs[GapOutputKeys.FillRatio] = Number(gap.FillRatio);
            outputs[GapOutputKeys.RemainingSize] = Number(gap.RemainingSize);
            outputs[GapOutputKeys.Age] = Number(selected.AgeNanoseconds);
            outputs[GapOutputKeys.FillDuration] = selected.FillDurationNanoseconds.HasValue
                ? Number(selected.FillDurationNanoseconds.Value)
                : Missing(IndicatorValueType.Number, "The selected gap is not filled.");
            outputs[GapOutputKeys.IsFilled] = new(IndicatorValueType.Boolean, gap.IsFilled);
        }

        return new IndicatorResult(update.TimestampNanoseconds, outputs);
    }

    public void Reset() => _engine?.Reset();

    private static IndicatorValue GapValue(PriceGap? gap, string error) => gap is null
        ? Missing(IndicatorValueType.Gap, error)
        : new IndicatorValue(IndicatorValueType.Gap, gap);

    private static void AddMissingMetrics(IDictionary<string, IndicatorValue> outputs)
    {
        outputs[GapOutputKeys.Value] = Missing(IndicatorValueType.Gap, "No gap is available.");
        outputs[GapOutputKeys.Zone] = Missing(IndicatorValueType.Zone, "No gap zone is available.");
        foreach (string key in new[]
                 {
                     GapOutputKeys.Direction,
                     GapOutputKeys.Size,
                     GapOutputKeys.Upper,
                     GapOutputKeys.Lower,
                     GapOutputKeys.FillRatio,
                     GapOutputKeys.RemainingSize,
                     GapOutputKeys.Age,
                     GapOutputKeys.FillDuration
                 })
        {
            outputs[key] = Missing(IndicatorValueType.Number, "No gap is available.");
        }

        outputs[GapOutputKeys.IsFilled] = Missing(
            IndicatorValueType.Boolean, "No gap is available.");
    }

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);

    private static IndicatorValue Missing(IndicatorValueType type, string error) =>
        IndicatorValue.Invalid(type, error);
}
