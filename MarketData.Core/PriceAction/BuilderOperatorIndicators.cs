namespace MarketData.Core.PriceAction;

public enum NumericBuilderOperation : byte
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Minimum,
    Maximum
}

public enum ComparisonBuilderOperation : byte
{
    GreaterThan,
    GreaterOrEqual,
    LessThan,
    LessOrEqual,
    Equal,
    NotEqual,
    ApproximatelyEqual
}

public enum LogicalBuilderOperation : byte
{
    And,
    Or,
    ExclusiveOr
}

public sealed class NumericBuilderOperatorIndicator : IPriceActionIndicator
{
    private NumericBuilderOperation _operation;

    public IndicatorDescriptor Descriptor { get; } = new(
        "operator.numeric",
        "Numeric operator",
        "Combines two numeric outputs with a safe, predefined arithmetic operation.",
        IndicatorCategory.Mathematical,
        new Version(1, 0),
        [new("left", IndicatorValueType.Number), new("right", IndicatorValueType.Number)],
        [new("result", IndicatorValueType.Number)],
        [new("operation", IndicatorParameterKind.Custom, typeof(NumericBuilderOperation), NumericBuilderOperation.Add)],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _operation = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters)
            .Get<NumericBuilderOperation>("operation");
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        decimal left = update.Inputs["left"].Require<decimal>(IndicatorValueType.Number);
        decimal right = update.Inputs["right"].Require<decimal>(IndicatorValueType.Number);
        decimal? result = _operation switch
        {
            NumericBuilderOperation.Add => MathematicalOperators.Add(left, right),
            NumericBuilderOperation.Subtract => MathematicalOperators.Subtract(left, right),
            NumericBuilderOperation.Multiply => MathematicalOperators.Multiply(left, right),
            NumericBuilderOperation.Divide => MathematicalOperators.Divide(left, right),
            NumericBuilderOperation.Minimum => Math.Min(left, right),
            NumericBuilderOperation.Maximum => Math.Max(left, right),
            _ => throw new InvalidOperationException($"Unsupported operation '{_operation}'.")
        };
        return Result(
            update.TimestampNanoseconds,
            result.HasValue
                ? new IndicatorValue(IndicatorValueType.Number, result.Value)
                : IndicatorValue.Invalid(IndicatorValueType.Number, "Division by zero."));
    }

    public void Reset()
    {
    }

    private static IndicatorResult Result(long timestamp, IndicatorValue value) => new(
        timestamp,
        new Dictionary<string, IndicatorValue>(StringComparer.Ordinal) { ["result"] = value });
}

public sealed class ComparisonBuilderOperatorIndicator : IPriceActionIndicator
{
    private ComparisonBuilderOperation _operation;
    private decimal _tolerance;

    public IndicatorDescriptor Descriptor { get; } = new(
        "operator.comparison",
        "Comparison operator",
        "Compares two numeric outputs and produces a boolean result.",
        IndicatorCategory.Comparison,
        new Version(1, 0),
        [new("left", IndicatorValueType.Number), new("right", IndicatorValueType.Number)],
        [new("result", IndicatorValueType.Boolean)],
        [
            new("operation", IndicatorParameterKind.Custom, typeof(ComparisonBuilderOperation), ComparisonBuilderOperation.GreaterThan),
            new("tolerance", IndicatorParameterKind.Tolerance, typeof(decimal), 0m)
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        _operation = parameters.Get<ComparisonBuilderOperation>("operation");
        _tolerance = parameters.Get<decimal>("tolerance");
        ArgumentOutOfRangeException.ThrowIfNegative(_tolerance);
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        decimal left = update.Inputs["left"].Require<decimal>(IndicatorValueType.Number);
        decimal right = update.Inputs["right"].Require<decimal>(IndicatorValueType.Number);
        bool result = _operation switch
        {
            ComparisonBuilderOperation.GreaterThan => ComparisonOperators.GreaterThan(left, right),
            ComparisonBuilderOperation.GreaterOrEqual => ComparisonOperators.GreaterOrEqual(left, right),
            ComparisonBuilderOperation.LessThan => ComparisonOperators.LessThan(left, right),
            ComparisonBuilderOperation.LessOrEqual => ComparisonOperators.LessOrEqual(left, right),
            ComparisonBuilderOperation.Equal => ComparisonOperators.Equal(left, right),
            ComparisonBuilderOperation.NotEqual => !ComparisonOperators.Equal(left, right),
            ComparisonBuilderOperation.ApproximatelyEqual =>
                ComparisonOperators.ApproximatelyEqual(left, right, _tolerance),
            _ => throw new InvalidOperationException($"Unsupported operation '{_operation}'.")
        };
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                ["result"] = new(IndicatorValueType.Boolean, result)
            });
    }

    public void Reset()
    {
    }
}

public sealed class LogicalBuilderOperatorIndicator : IPriceActionIndicator
{
    private LogicalBuilderOperation _operation;
    private bool _negate;

    public IndicatorDescriptor Descriptor { get; } = new(
        "operator.logical",
        "Logical operator",
        "Combines boolean conditions into nested AND, OR or XOR blocks.",
        IndicatorCategory.Logical,
        new Version(1, 0),
        [new("left", IndicatorValueType.Boolean), new("right", IndicatorValueType.Boolean)],
        [new("result", IndicatorValueType.Boolean)],
        [
            new("operation", IndicatorParameterKind.Custom, typeof(LogicalBuilderOperation), LogicalBuilderOperation.And),
            new("negate", IndicatorParameterKind.Enabled, typeof(bool), false)
        ],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var parameters = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters);
        _operation = parameters.Get<LogicalBuilderOperation>("operation");
        _negate = parameters.Get<bool>("negate");
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        bool left = update.Inputs["left"].Require<bool>(IndicatorValueType.Boolean);
        bool right = update.Inputs["right"].Require<bool>(IndicatorValueType.Boolean);
        bool result = _operation switch
        {
            LogicalBuilderOperation.And => left && right,
            LogicalBuilderOperation.Or => left || right,
            LogicalBuilderOperation.ExclusiveOr => left ^ right,
            _ => throw new InvalidOperationException($"Unsupported operation '{_operation}'.")
        };
        if (_negate)
        {
            result = !result;
        }

        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                ["result"] = new(IndicatorValueType.Boolean, result)
            });
    }

    public void Reset()
    {
    }
}

public sealed class NamedNumericPresetIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "preset.numeric.named",
        "Named mathematical preset",
        "Names a connected numeric expression so it can be reused by comparisons and other formulas.",
        IndicatorCategory.Mathematical,
        new Version(1, 0),
        [new("expression", IndicatorValueType.Number)],
        [new("result", IndicatorValueType.Number)],
        [new("description", IndicatorParameterKind.Custom, typeof(string), string.Empty)],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters)
            .Get<string>("description");
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        IndicatorValue value = update.Inputs["expression"];
        if (value.Type != IndicatorValueType.Number)
        {
            throw new InvalidOperationException("A mathematical preset requires a numeric expression.");
        }
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                ["result"] = value
            });
    }

    public void Reset()
    {
    }
}

public sealed class LogicalNotBuilderIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "operator.logical.not",
        "Logical NOT",
        "Negates one connected boolean condition without converting evaluation errors into true.",
        IndicatorCategory.Logical,
        new Version(1, 0),
        [new("value", IndicatorValueType.Boolean)],
        [new("result", IndicatorValueType.Boolean)],
        [],
        1);

    public void Initialize(IndicatorInitializationContext context) =>
        ArgumentNullException.ThrowIfNull(context);

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        bool value = update.Inputs["value"].Require<bool>(IndicatorValueType.Boolean);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                ["result"] = new(IndicatorValueType.Boolean, !value)
            });
    }

    public void Reset()
    {
    }
}

public sealed class NamedBooleanFilterIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "preset.boolean.named",
        "Named boolean filter",
        "Names a connected boolean condition so it can be reused by patterns and logical groups.",
        IndicatorCategory.Logical,
        new Version(1, 0),
        [new("condition", IndicatorValueType.Boolean)],
        [new("result", IndicatorValueType.Boolean)],
        [new("description", IndicatorParameterKind.Custom, typeof(string), string.Empty)],
        1);

    public void Initialize(IndicatorInitializationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = new IndicatorParameterSet(Descriptor.Parameters, context.Parameters)
            .Get<string>("description");
    }

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        bool value = update.Inputs["condition"].Require<bool>(IndicatorValueType.Boolean);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>(StringComparer.Ordinal)
            {
                ["result"] = new(IndicatorValueType.Boolean, value)
            });
    }

    public void Reset()
    {
    }
}
