namespace MarketData.Core.PriceAction;

public sealed class PointFromNumberIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "drawing.point_from_number", "Point from number",
        "Turns any numeric calculation into a drawable price point at the current candle time.",
        IndicatorCategory.Geometry, new Version(1, 0),
        [new("value", IndicatorValueType.Number)], [new("point", IndicatorValueType.Point)], [], 1);
    public void Initialize(IndicatorInitializationContext context) => Reset();
    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);
    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        decimal value = update.Inputs["value"].Require<decimal>(IndicatorValueType.Number);
        return new IndicatorResult(update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                ["point"] = new(IndicatorValueType.Point, new PricePoint(update.TimestampNanoseconds, value))
            });
    }
    public void Reset() { }
}

public sealed class SegmentFromPointsIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "drawing.segment_from_points", "Segment from points",
        "Draws a finite segment between two connected price points.",
        IndicatorCategory.Geometry, new Version(1, 0),
        [new("first", IndicatorValueType.Point), new("second", IndicatorValueType.Point)],
        [new("segment", IndicatorValueType.Segment)], [], 1);
    public void Initialize(IndicatorInitializationContext context) => Reset();
    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);
    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PricePoint first = update.Inputs["first"].Require<PricePoint>(IndicatorValueType.Point);
        PricePoint second = update.Inputs["second"].Require<PricePoint>(IndicatorValueType.Point);
        return new IndicatorResult(update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                ["segment"] = new(IndicatorValueType.Segment, new PriceSegment(first, second))
            });
    }
    public void Reset() { }
}

public sealed class RectangleFromPointsIndicator : IPriceActionIndicator
{
    private long _extensionNanoseconds;
    public IndicatorDescriptor Descriptor { get; } = new(
        "drawing.rectangle_from_points", "Rectangle from points",
        "Creates a price rectangle from two corners and optionally extends it by N bars.",
        IndicatorCategory.Geometry, new Version(1, 0),
        [new("first", IndicatorValueType.Point), new("second", IndicatorValueType.Point)],
        [new("rectangle", IndicatorValueType.Zone)],
        [new("extendBars", IndicatorParameterKind.MaximumDuration, typeof(int), 0)], 1);
    public void Initialize(IndicatorInitializationContext context)
    {
        int extendBars = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters)
            .Get<int>("extendBars");
        ArgumentOutOfRangeException.ThrowIfNegative(extendBars);
        _extensionNanoseconds = checked(extendBars * context.Timeframe.Ticks * 100L);
    }
    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);
    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PricePoint first = update.Inputs["first"].Require<PricePoint>(IndicatorValueType.Point);
        PricePoint second = update.Inputs["second"].Require<PricePoint>(IndicatorValueType.Point);
        PriceZone zone = RectangleFromPoints(
            first, second, _extensionNanoseconds, "builder.rectangle");
        return new IndicatorResult(update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                ["rectangle"] = new(IndicatorValueType.Zone, zone)
            });
    }
    public void Reset() { }

    internal static PriceZone RectangleFromPoints(
        PricePoint first,
        PricePoint second,
        long extensionNanoseconds,
        string identitySource)
    {
        long start = Math.Min(first.TimestampNanoseconds, second.TimestampNanoseconds);
        long end = checked(Math.Max(first.TimestampNanoseconds, second.TimestampNanoseconds) +
                           extensionNanoseconds);
        return new PriceZone(
            PriceObjectIdentity.Create(
                "zone", start, identitySource, first.Price, second.Price),
            Math.Min(first.Price, second.Price),
            Math.Max(first.Price, second.Price),
            start,
            end);
    }
}

public sealed class ConditionalRectangleFromPointsIndicator : IPriceActionIndicator
{
    private long _extensionNanoseconds;
    public IndicatorDescriptor Descriptor { get; } = new(
        "drawing.rectangle_when", "Rectangle when condition is true",
        "Creates and retains a rectangle only when a connected boolean condition is true.",
        IndicatorCategory.Geometry, new Version(1, 0),
        [
            new("condition", IndicatorValueType.Boolean),
            new("first", IndicatorValueType.Point),
            new("second", IndicatorValueType.Point)
        ],
        [new("rectangle", IndicatorValueType.Zone)],
        [new("extendBars", IndicatorParameterKind.MaximumDuration, typeof(int), 20)], 1);

    public void Initialize(IndicatorInitializationContext context)
    {
        int extendBars = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters)
            .Get<int>("extendBars");
        ArgumentOutOfRangeException.ThrowIfNegative(extendBars);
        _extensionNanoseconds = checked(extendBars * context.Timeframe.Ticks * 100L);
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        bool condition = update.Inputs["condition"]
            .Require<bool>(IndicatorValueType.Boolean);
        if (!condition)
        {
            return new IndicatorResult(update.TimestampNanoseconds,
                new Dictionary<string, IndicatorValue>
                {
                    ["rectangle"] = IndicatorValue.Invalid(
                        IndicatorValueType.Zone,
                        "The drawing condition is false.")
                });
        }
        PricePoint first = update.Inputs["first"].Require<PricePoint>(IndicatorValueType.Point);
        PricePoint second = update.Inputs["second"].Require<PricePoint>(IndicatorValueType.Point);
        PriceZone zone = RectangleFromPointsIndicator.RectangleFromPoints(
            first, second, _extensionNanoseconds, "builder.conditional-rectangle");
        return new IndicatorResult(update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                ["rectangle"] = new(IndicatorValueType.Zone, zone)
            });
    }

    public void Reset() { }
}
