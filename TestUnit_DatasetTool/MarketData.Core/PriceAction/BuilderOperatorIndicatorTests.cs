using MarketData.Core.PriceAction;

namespace TestUnit_DatasetTool.MarketData.Core.PriceAction;

public sealed class BuilderOperatorIndicatorTests
{
    [Fact]
    public void ComparisonOperator_SupportsNotEqual()
    {
        var indicator = new ComparisonBuilderOperatorIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "test",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?>
            {
                ["operation"] = ComparisonBuilderOperation.NotEqual,
                ["tolerance"] = 0m
            }));

        IndicatorResult result = indicator.Update(new IndicatorUpdateContext(
            1, 0, null,
            new Dictionary<string, IndicatorValue>
            {
                ["left"] = new(IndicatorValueType.Number, 10m),
                ["right"] = new(IndicatorValueType.Number, 11m)
            }));

        Assert.True(result.Outputs["result"].Require<bool>(IndicatorValueType.Boolean));
    }

    [Fact]
    public void DefaultCatalog_ExposesSafeNumericComparisonAndLogicalOperators()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.Contains("operator.numeric", registry.Identifiers);
        Assert.Contains("operator.comparison", registry.Identifiers);
        Assert.Contains("operator.logical", registry.Identifiers);
        Assert.Contains("preset.numeric.named", registry.Identifiers);
        Assert.Contains("preset.boolean.named", registry.Identifiers);
        Assert.Contains("operator.logical.not", registry.Identifiers);
    }

    [Fact]
    public void Operators_CanBeConnectedIntoNestedTypedConditionGraph()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();
        Guid comparisonA = Guid.NewGuid();
        Guid comparisonB = Guid.NewGuid();
        Guid logical = Guid.NewGuid();
        var builder = new IndicatorGraphBuilder();
        builder.Add(comparisonA, registry.Create("operator.comparison"), new Dictionary<string, object?>
        {
            ["operation"] = ComparisonBuilderOperation.GreaterThan,
            ["tolerance"] = 0m
        });
        builder.Add(comparisonB, registry.Create("operator.comparison"), new Dictionary<string, object?>
        {
            ["operation"] = ComparisonBuilderOperation.LessOrEqual,
            ["tolerance"] = 0m
        });
        builder.Add(logical, registry.Create("operator.logical"), new Dictionary<string, object?>
        {
            ["operation"] = LogicalBuilderOperation.And,
            ["negate"] = false
        });
        builder.Connect(comparisonA, "result", logical, "left");
        builder.Connect(comparisonB, "result", logical, "right");
        IndicatorGraph graph = builder.Build(new IndicatorInitializationContext(
            "test", 0.25m, TimeSpan.FromMinutes(1), new Dictionary<string, object?>()));
        var external = new Dictionary<IndicatorInputReference, IndicatorValue>
        {
            [new(comparisonA, "left")] = Number(10),
            [new(comparisonA, "right")] = Number(5),
            [new(comparisonB, "left")] = Number(3),
            [new(comparisonB, "right")] = Number(3)
        };

        IndicatorGraphResult result = graph.Update(1, 0, externalInputs: external);

        Assert.True(result.NodeResults[logical].Outputs["result"]
            .Require<bool>(IndicatorValueType.Boolean));
    }

    [Fact]
    public void NumericDivisionByZero_IsExplicitlyInvalid()
    {
        var indicator = new NumericBuilderOperatorIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "test",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?> { ["operation"] = NumericBuilderOperation.Divide }));

        IndicatorResult result = indicator.Update(new IndicatorUpdateContext(
            1,
            0,
            null,
            new Dictionary<string, IndicatorValue>
            {
                ["left"] = Number(10),
                ["right"] = Number(0)
            }));

        Assert.False(result.Outputs["result"].IsValid);
        Assert.Equal("Division by zero.", result.Outputs["result"].Error);
    }

    [Fact]
    public void NamedMathematicalPresetPublishesTheConnectedExpressionWithoutReevaluation()
    {
        var indicator = new NamedNumericPresetIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "test",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?> { ["description"] = "Editable body formula" }));

        IndicatorResult result = indicator.Update(new IndicatorUpdateContext(
            1,
            0,
            null,
            new Dictionary<string, IndicatorValue>
            {
                ["expression"] = Number(12.5m)
            }));

        Assert.Equal(12.5m, result.Outputs["result"]
            .Require<decimal>(IndicatorValueType.Number));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NamedBooleanFilterPassesThroughAValidCondition(bool value)
    {
        var indicator = new NamedBooleanFilterIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "test", 0.25m, TimeSpan.FromMinutes(1),
            new Dictionary<string, object?> { ["description"] = "Reusable filter" }));

        IndicatorResult result = indicator.Update(new IndicatorUpdateContext(
            1, 0, null,
            new Dictionary<string, IndicatorValue>
            {
                ["condition"] = new(IndicatorValueType.Boolean, value)
            }));

        Assert.Equal(value, result.Outputs["result"]
            .Require<bool>(IndicatorValueType.Boolean));
    }

    [Fact]
    public void NamedBooleanFilterDoesNotConvertAnInvalidCondition()
    {
        var indicator = new NamedBooleanFilterIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "test", 0.25m, TimeSpan.FromMinutes(1),
            new Dictionary<string, object?> { ["description"] = string.Empty }));

        Assert.Throws<InvalidOperationException>(() => indicator.Update(
            new IndicatorUpdateContext(
                1, 0, null,
                new Dictionary<string, IndicatorValue>
                {
                    ["condition"] = IndicatorValue.Invalid(
                        IndicatorValueType.Boolean, "Upstream comparison failed.")
                })));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void LogicalNotNegatesOneCondition(bool input, bool expected)
    {
        var indicator = new LogicalNotBuilderIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "test", 0.25m, TimeSpan.FromMinutes(1), new Dictionary<string, object?>()));

        IndicatorResult result = indicator.Update(new IndicatorUpdateContext(
            1,
            0,
            null,
            new Dictionary<string, IndicatorValue>
            {
                ["value"] = new(IndicatorValueType.Boolean, input)
            }));

        Assert.Equal(expected, result.Outputs["result"]
            .Require<bool>(IndicatorValueType.Boolean));
    }

    [Fact]
    public void LogicalNotDoesNotTurnAnInvalidConditionIntoTrue()
    {
        var indicator = new LogicalNotBuilderIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "test", 0.25m, TimeSpan.FromMinutes(1), new Dictionary<string, object?>()));

        Assert.Throws<InvalidOperationException>(() => indicator.Update(
            new IndicatorUpdateContext(
                1,
                0,
                null,
                new Dictionary<string, IndicatorValue>
                {
                    ["value"] = IndicatorValue.Invalid(
                        IndicatorValueType.Boolean,
                        "Missing comparison input.")
                })));
    }

    [Theory]
    [InlineData(UnaryNumericOperation.Sign, -5, -1)]
    [InlineData(UnaryNumericOperation.Sign, 0, 0)]
    [InlineData(UnaryNumericOperation.Sign, 7, 1)]
    [InlineData(UnaryNumericOperation.Percentage, 30, 0.3)]
    public void UnaryNumericOperatorSupportsSignAndPercentageNotation(
        UnaryNumericOperation operation,
        decimal input,
        decimal expected)
    {
        var indicator = new UnaryNumericBuilderIndicator();
        indicator.Initialize(new IndicatorInitializationContext(
            "test",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?> { ["operation"] = operation }));

        IndicatorResult result = indicator.Update(new IndicatorUpdateContext(
            1,
            0,
            null,
            new Dictionary<string, IndicatorValue> { ["value"] = Number(input) }));

        Assert.Equal(expected, result.Outputs["result"]
            .Require<decimal>(IndicatorValueType.Number));
    }

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);
}
