namespace MarketData.Core.PriceAction;

public enum UnaryNumericOperation : byte
{
    Absolute,
    Negate,
    PositivePart,
    NegativePart,
    Sign,
    Percentage,
    Square,
    SquareRoot
}

public enum RollingNumericOperation : byte
{
    Latest,
    Sum,
    Average,
    Minimum,
    Maximum,
    StandardDeviation
}

public sealed class NumericConstantIndicator : IPriceActionIndicator
{
    private decimal _value;
    public IndicatorDescriptor Descriptor { get; } = new(
        "source.number.constant", "Number constant",
        "Publishes a configurable numeric constant for formulas.",
        IndicatorCategory.Source, new Version(1, 0), [],
        [new("value", IndicatorValueType.Number)],
        [new("value", IndicatorParameterKind.Custom, typeof(decimal), 0m)], 0);
    public void Initialize(IndicatorInitializationContext context) =>
        _value = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters)
            .Get<decimal>("value");
    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);
    public IndicatorResult Update(IndicatorUpdateContext update) => Result(update, _value);
    public void Reset() { }
    internal static IndicatorResult Result(IndicatorUpdateContext update, decimal value) => new(
        update.TimestampNanoseconds,
        new Dictionary<string, IndicatorValue> { ["value"] = new(IndicatorValueType.Number, value) });
}

public sealed class UnaryNumericBuilderIndicator : IPriceActionIndicator
{
    private UnaryNumericOperation _operation;
    public IndicatorDescriptor Descriptor { get; } = new(
        "operator.numeric.unary", "Unary numeric operator",
        "Applies absolute, sign, positive/negative part, square or square-root transformations.",
        IndicatorCategory.Mathematical, new Version(1, 0),
        [new("value", IndicatorValueType.Number)], [new("result", IndicatorValueType.Number)],
        [new("operation", IndicatorParameterKind.Custom, typeof(UnaryNumericOperation), UnaryNumericOperation.Absolute)], 1);
    public void Initialize(IndicatorInitializationContext context) =>
        _operation = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters)
            .Get<UnaryNumericOperation>("operation");
    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);
    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        decimal value = update.Inputs["value"].Require<decimal>(IndicatorValueType.Number);
        decimal result = _operation switch
        {
            UnaryNumericOperation.Absolute => Math.Abs(value),
            UnaryNumericOperation.Negate => -value,
            UnaryNumericOperation.PositivePart => Math.Max(0, value),
            UnaryNumericOperation.NegativePart => Math.Max(0, -value),
            UnaryNumericOperation.Sign => Math.Sign(value),
            UnaryNumericOperation.Percentage => value / 100m,
            UnaryNumericOperation.Square => value * value,
            UnaryNumericOperation.SquareRoot when value >= 0 => (decimal)Math.Sqrt((double)value),
            UnaryNumericOperation.SquareRoot => 0,
            _ => value
        };
        return new IndicatorResult(update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue> { ["result"] = new(IndicatorValueType.Number, result) });
    }
    public void Reset() { }
}

public sealed class NumericLagIndicator : IPriceActionIndicator
{
    private readonly List<decimal> _values = [];
    private int _barsAgo;
    public IndicatorDescriptor Descriptor { get; } = new(
        "window.number.lag", "Previous numeric value",
        "Returns a connected numeric value from N bars ago.",
        IndicatorCategory.Mathematical, new Version(1, 0),
        [new("value", IndicatorValueType.Number)], [new("result", IndicatorValueType.Number)],
        [new("barsAgo", IndicatorParameterKind.Offset, typeof(int), 1)], 1);
    public void Initialize(IndicatorInitializationContext context)
    {
        _barsAgo = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters)
            .Get<int>("barsAgo");
        ArgumentOutOfRangeException.ThrowIfNegative(_barsAgo);
        Reset();
    }
    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: true);
    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        decimal value = update.Inputs["value"].Require<decimal>(IndicatorValueType.Number);
        _values.Add(value);
        decimal selected = _values[Math.Max(0, _values.Count - 1 - _barsAgo)];
        if (_values.Count > _barsAgo + 1) _values.RemoveAt(0);
        return new IndicatorResult(update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue> { ["result"] = new(IndicatorValueType.Number, selected) });
    }
    public void Reset() => _values.Clear();
}

public sealed class RollingNumericWindowIndicator : IPriceActionIndicator
{
    private readonly Queue<(long Timestamp, decimal Value)> _values = new();
    private int _lookback;
    private RollingNumericOperation _operation;
    public IndicatorDescriptor Descriptor { get; } = new(
        "window.number.rolling", "Rolling numeric window",
        "Builds a numeric series and calculates sum, average, extrema or standard deviation over N bars.",
        IndicatorCategory.Mathematical, new Version(1, 0),
        [new("value", IndicatorValueType.Number)],
        [new("result", IndicatorValueType.Number), new("series", IndicatorValueType.Series)],
        [
            new("lookback", IndicatorParameterKind.Lookback, typeof(int), 14),
            new("operation", IndicatorParameterKind.Custom, typeof(RollingNumericOperation), RollingNumericOperation.Average)
        ], 1);
    public void Initialize(IndicatorInitializationContext context)
    {
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        _lookback = parameters.Get<int>("lookback");
        _operation = parameters.Get<RollingNumericOperation>("operation");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_lookback);
        Reset();
    }
    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: true);
    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        decimal value = update.Inputs["value"].Require<decimal>(IndicatorValueType.Number);
        _values.Enqueue((update.TimestampNanoseconds, value));
        while (_values.Count > _lookback) _values.Dequeue();
        decimal[] values = _values.Select(item => item.Value).ToArray();
        decimal result = _operation switch
        {
            RollingNumericOperation.Latest => values[^1],
            RollingNumericOperation.Sum => values.Sum(),
            RollingNumericOperation.Average => values.Average(),
            RollingNumericOperation.Minimum => values.Min(),
            RollingNumericOperation.Maximum => values.Max(),
            RollingNumericOperation.StandardDeviation => StandardDeviation(values),
            _ => values[^1]
        };
        var series = new TimeSeries(
            IndicatorValueType.Number,
            _values.Select(item => item.Timestamp).ToArray(),
            _values.Select(item => (object?)item.Value).ToArray());
        return new IndicatorResult(update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                ["result"] = new(IndicatorValueType.Number, result),
                ["series"] = new(IndicatorValueType.Series, series)
            });
    }
    public void Reset() => _values.Clear();
    private static decimal StandardDeviation(IReadOnlyList<decimal> values)
    {
        if (values.Count < 2) return 0;
        decimal mean = values.Average();
        decimal variance = values.Sum(value => (value - mean) * (value - mean)) / values.Count;
        return (decimal)Math.Sqrt((double)variance);
    }
}
