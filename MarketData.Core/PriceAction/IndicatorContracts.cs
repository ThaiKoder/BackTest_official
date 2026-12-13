namespace MarketData.Core.PriceAction;

public enum IndicatorCategory : byte
{
    Source,
    Mathematical,
    Comparison,
    Logical,
    Temporal,
    Candle,
    Extrema,
    Movement,
    Volatility,
    Period,
    Level,
    Geometry,
    Interaction,
    Gap,
    Sequence,
    Composite
}

public sealed record IndicatorPortDefinition(
    string Key,
    IndicatorValueType ValueType,
    bool IsRequired = true);

public sealed record IndicatorDescriptor(
    string Id,
    string Name,
    string Description,
    IndicatorCategory Category,
    Version Version,
    IReadOnlyList<IndicatorPortDefinition> Inputs,
    IReadOnlyList<IndicatorPortDefinition> Outputs,
    IReadOnlyList<IndicatorParameterDefinition> Parameters,
    int MinimumHistory,
    IReadOnlyList<string>? Dependencies = null,
    IndicatorDisplayConfiguration? Display = null);

public sealed record IndicatorInitializationContext(
    string InstrumentId,
    decimal TickSize,
    TimeSpan Timeframe,
    IReadOnlyDictionary<string, object?> Parameters);

public sealed record IndicatorUpdateContext(
    long TimestampNanoseconds,
    long SequenceNumber,
    PriceActionCandle? Candle,
    IReadOnlyDictionary<string, IndicatorValue> Inputs);

public sealed record IndicatorResult(
    long TimestampNanoseconds,
    IReadOnlyDictionary<string, IndicatorValue> Outputs);

public interface IPriceActionIndicator
{
    IndicatorDescriptor Descriptor { get; }

    void Initialize(IndicatorInitializationContext context);

    IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history);

    IndicatorResult Update(IndicatorUpdateContext update);

    void Reset();
}

internal static class IndicatorHistory
{
    public static IReadOnlyList<IndicatorResult> Calculate(
        IPriceActionIndicator indicator,
        IReadOnlyList<IndicatorUpdateContext> history,
        bool resetBeforeCalculation)
    {
        ArgumentNullException.ThrowIfNull(indicator);
        ArgumentNullException.ThrowIfNull(history);
        if (resetBeforeCalculation)
        {
            indicator.Reset();
        }

        var results = new IndicatorResult[history.Count];
        for (int index = 0; index < history.Count; index++)
        {
            results[index] = indicator.Update(history[index]);
        }
        return results;
    }
}

public enum IndicatorDisplayKind : byte
{
    HorizontalLine,
    Line,
    Curve,
    Zone,
    Point,
    Marker,
    Label,
    Histogram,
    NumericSeries,
    CandleColor,
    Background,
    Segment,
    Composite
}

public enum IndicatorLineStyle : byte
{
    Solid,
    Dashed,
    Dotted
}

public enum IndicatorLabelPosition : byte
{
    Auto,
    Above,
    Below,
    Left,
    Right,
    Center
}

public sealed record IndicatorDisplayConfiguration(
    IndicatorDisplayKind Kind,
    string OutputKey,
    string Color,
    double Opacity = 1,
    double Thickness = 1,
    bool IsVisible = true,
    IndicatorLineStyle Style = IndicatorLineStyle.Solid,
    double Size = 6,
    string? Text = null,
    IndicatorLabelPosition Position = IndicatorLabelPosition.Auto,
    bool ExtendRight = false,
    bool ExtendLeft = false,
    bool ShowHistory = true,
    bool ShowProvisional = true,
    bool ShowConfirmed = true,
    bool ShowInvalidated = false,
    int? LengthBars = null,
    int HistoryLimit = 2000)
{
    public IndicatorDisplayConfiguration Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(OutputKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(Color);
        if (Opacity is < 0 or > 1 || Thickness <= 0 || Size <= 0 ||
            LengthBars <= 0 || HistoryLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Opacity),
                "Opacity, thickness, size, bar length or history limit is outside its valid range.");
        }

        return this;
    }
}

public sealed class IndicatorRegistry
{
    private readonly Dictionary<string, Func<IPriceActionIndicator>> _factories =
        new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Identifiers => _factories.Keys;

    public void Register(Func<IPriceActionIndicator> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        IPriceActionIndicator sample = factory()
            ?? throw new InvalidOperationException("An indicator factory returned null.");
        string id = sample.Descriptor.Id;
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (!_factories.TryAdd(id, factory))
        {
            throw new InvalidOperationException($"Indicator '{id}' is already registered.");
        }
    }

    public IPriceActionIndicator Create(string id) =>
        _factories.TryGetValue(id, out Func<IPriceActionIndicator>? factory)
            ? factory()
            : throw new KeyNotFoundException($"Unknown indicator '{id}'.");
}

public static class PriceActionIndicatorCatalog
{
    public static IndicatorRegistry CreateDefault()
    {
        var registry = new IndicatorRegistry();
        registry.Register(() => new CurrentCandleIndicator());
        registry.Register(() => new ConditionalCandleSequenceIndicator());
        registry.Register(() => new HistoricalCandleSelectorIndicator());
        registry.Register(() => new MatchingCandleSelectorIndicator());
        registry.Register(() => new NumericConstantIndicator());
        registry.Register(() => new CandleMetricsIndicator());
        registry.Register(() => new SelectedCandleMetricsIndicator());
        registry.Register(() => new NumericBuilderOperatorIndicator());
        registry.Register(() => new UnaryNumericBuilderIndicator());
        registry.Register(() => new NumericLagIndicator());
        registry.Register(() => new RollingNumericWindowIndicator());
        registry.Register(() => new ComparisonBuilderOperatorIndicator());
        registry.Register(() => new LogicalBuilderOperatorIndicator());
        registry.Register(() => new NamedNumericPresetIndicator());
        registry.Register(() => new LogicalNotBuilderIndicator());
        registry.Register(() => new NamedBooleanFilterIndicator());
        registry.Register(() => new RollingExtremaIndicator());
        registry.Register(() => new LocalPivotIndicator());
        registry.Register(() => new ReversalPivotIndicator());
        registry.Register(() => new MovementMetricsIndicator());
        registry.Register(() => new VolatilityIndicator());
        registry.Register(() => new PeriodIndicator());
        registry.Register(() => new SessionIndicator());
        registry.Register(() => new LevelGeneratorIndicator());
        registry.Register(() => new ZoneGeneratorIndicator());
        registry.Register(() => new LevelMetricsIndicator());
        registry.Register(() => new ZoneMetricsIndicator());
        registry.Register(() => new LineGeneratorIndicator());
        registry.Register(() => new LineMetricsIndicator());
        registry.Register(() => new LinearRegressionIndicator());
        registry.Register(() => new QuadraticCurveIndicator());
        registry.Register(() => new PointFromNumberIndicator());
        registry.Register(() => new SegmentFromPointsIndicator());
        registry.Register(() => new RectangleFromPointsIndicator());
        registry.Register(() => new ConditionalRectangleFromPointsIndicator());
        registry.Register(() => new LevelInteractionTargetIndicator());
        registry.Register(() => new ZoneInteractionTargetIndicator());
        registry.Register(() => new LineInteractionTargetIndicator());
        registry.Register(() => new CurveInteractionTargetIndicator());
        registry.Register(() => new PriceInteractionIndicator());
        registry.Register(() => new GapIndicator());
        registry.Register(() => new SequenceMatcherIndicator());
        registry.Register(() => new CompositePresetIndicator());
        return registry;
    }
}
