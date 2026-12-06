using MarketData.Core.PriceAction;
using System.Text.Json;

namespace DatasetToolTest.PriceAction;

public sealed class IndicatorGraphTests
{
    [Fact]
    public void Graph_Passes_Typed_Output_To_Dependent_Indicator()
    {
        var source = new ConstantIndicator(5);
        var doubleValue = new MultiplyIndicator(2);
        Guid sourceId = Guid.NewGuid();
        Guid targetId = Guid.NewGuid();
        var builder = new IndicatorGraphBuilder();
        builder.Add(sourceId, source);
        builder.Add(targetId, doubleValue);
        builder.Connect(sourceId, "value", targetId, "value");
        IndicatorGraph graph = builder.Build(Initialization());

        IndicatorGraphResult result = graph.Update(100, 0);

        Assert.Equal(10m, result.NodeResults[targetId]
            .Outputs["value"].Require<decimal>(IndicatorValueType.Number));
        Assert.Equal(1, source.UpdateCount);
        Assert.Equal(1, doubleValue.UpdateCount);
    }

    [Fact]
    public void Graph_Rejects_Incompatible_Ports_And_Circular_Dependencies()
    {
        Guid firstId = Guid.NewGuid();
        Guid secondId = Guid.NewGuid();
        var mismatch = new IndicatorGraphBuilder();
        mismatch.Add(firstId, new BooleanIndicator());
        mismatch.Add(secondId, new MultiplyIndicator(2));
        Assert.Throws<InvalidOperationException>(
            () => mismatch.Connect(firstId, "value", secondId, "value"));

        var cycle = new IndicatorGraphBuilder();
        cycle.Add(firstId, new MultiplyIndicator(2));
        cycle.Add(secondId, new MultiplyIndicator(3));
        cycle.Connect(firstId, "value", secondId, "value");
        cycle.Connect(secondId, "value", firstId, "value");
        Assert.Throws<InvalidOperationException>(() => cycle.Build(Initialization()));
    }

    [Fact]
    public void Graph_Shares_Strictly_Identical_Calculations()
    {
        var first = new ConstantIndicator(5);
        var duplicate = new ConstantIndicator(5);
        Guid firstId = Guid.NewGuid();
        Guid duplicateId = Guid.NewGuid();
        var builder = new IndicatorGraphBuilder();
        builder.Add(firstId, first);
        builder.Add(duplicateId, duplicate);
        IndicatorGraph graph = builder.Build(Initialization());

        IndicatorGraphResult result = graph.Update(100, 0);

        Assert.Equal(2, graph.NodeCount);
        Assert.Equal(1, graph.CalculationCount);
        Assert.Same(result.NodeResults[firstId], result.NodeResults[duplicateId]);
        Assert.Equal(1, first.UpdateCount);
        Assert.Equal(0, duplicate.UpdateCount);
    }

    [Fact]
    public void Graph_Does_Not_Share_Nodes_With_Distinct_External_Inputs()
    {
        Guid firstId = Guid.NewGuid();
        Guid secondId = Guid.NewGuid();
        var first = new MultiplyIndicator(2);
        var second = new MultiplyIndicator(2);
        var builder = new IndicatorGraphBuilder();
        builder.Add(firstId, first);
        builder.Add(secondId, second);
        IndicatorGraph graph = builder.Build(Initialization());
        var inputs = new Dictionary<IndicatorInputReference, IndicatorValue>
        {
            [new(firstId, "value")] = new(IndicatorValueType.Number, 3m),
            [new(secondId, "value")] = new(IndicatorValueType.Number, 5m)
        };

        IndicatorGraphResult result = graph.Update(100, 0, externalInputs: inputs);

        Assert.Equal(2, graph.CalculationCount);
        Assert.Equal(6m, result.NodeResults[firstId]
            .Outputs["value"].Require<decimal>(IndicatorValueType.Number));
        Assert.Equal(10m, result.NodeResults[secondId]
            .Outputs["value"].Require<decimal>(IndicatorValueType.Number));
    }

    [Fact]
    public void Graph_Historical_And_Incremental_Execution_Agree()
    {
        var builder = new IndicatorGraphBuilder();
        Guid nodeId = Guid.NewGuid();
        builder.Add(nodeId, new ConstantIndicator(7));
        IndicatorGraph graph = builder.Build(Initialization());
        IndicatorUpdateContext[] history =
        [
            new(10, 0, null, new Dictionary<string, IndicatorValue>()),
            new(20, 1, null, new Dictionary<string, IndicatorValue>())
        ];

        IReadOnlyList<IndicatorGraphResult> historical = graph.CalculateHistory(history);
        graph.Reset();
        IndicatorGraphResult first = graph.Update(10, 0);
        IndicatorGraphResult second = graph.Update(20, 1);

        Assert.Equal(first.NodeResults[nodeId].TimestampNanoseconds,
            historical[0].NodeResults[nodeId].TimestampNanoseconds);
        Assert.Equal(first.NodeResults[nodeId].Outputs["value"],
            historical[0].NodeResults[nodeId].Outputs["value"]);
        Assert.Equal(second.NodeResults[nodeId].TimestampNanoseconds,
            historical[1].NodeResults[nodeId].TimestampNanoseconds);
        Assert.Equal(second.NodeResults[nodeId].Outputs["value"],
            historical[1].NodeResults[nodeId].Outputs["value"]);
    }

    [Fact]
    public void ParameterSet_Applies_Defaults_And_Rejects_Unknown_Values()
    {
        IndicatorParameterDefinition[] definitions =
        [
            new("lookback", IndicatorParameterKind.Lookback, typeof(int), 20),
            new("enabled", IndicatorParameterKind.Enabled, typeof(bool), true)
        ];

        var parameters = new IndicatorParameterSet(definitions,
            new Dictionary<string, object?> { ["lookback"] = 50 });

        Assert.Equal(50, parameters.Get<int>("lookback"));
        Assert.True(parameters.Get<bool>("enabled"));
        Assert.Throws<ArgumentException>(() => new IndicatorParameterSet(
            definitions, new Dictionary<string, object?> { ["other"] = 1 }));
        string json = JsonSerializer.Serialize(definitions);
        Assert.Contains("System.Int32", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Registry_Enforces_Unique_Identifiers_And_Creates_Fresh_Instances()
    {
        var registry = new IndicatorRegistry();
        registry.Register(() => new ConstantIndicator(5));

        IPriceActionIndicator first = registry.Create("test.constant.5");
        IPriceActionIndicator second = registry.Create("test.constant.5");

        Assert.NotSame(first, second);
        Assert.Throws<InvalidOperationException>(
            () => registry.Register(() => new ConstantIndicator(5)));
        Assert.Throws<KeyNotFoundException>(() => registry.Create("missing"));
    }

    private static IndicatorInitializationContext Initialization() => new(
        "NQZ26",
        0.25m,
        TimeSpan.FromMinutes(1),
        new Dictionary<string, object?>());

    private abstract class TestIndicator : IPriceActionIndicator
    {
        public abstract IndicatorDescriptor Descriptor { get; }
        public int UpdateCount { get; private set; }

        public void Initialize(IndicatorInitializationContext context)
        {
        }

        public IReadOnlyList<IndicatorResult> CalculateHistory(
            IReadOnlyList<IndicatorUpdateContext> history) =>
            history.Select(Update).ToArray();

        public IndicatorResult Update(IndicatorUpdateContext update)
        {
            UpdateCount++;
            return Calculate(update);
        }

        public void Reset()
        {
            UpdateCount = 0;
        }

        protected abstract IndicatorResult Calculate(IndicatorUpdateContext update);

        protected static IndicatorDescriptor Describe(
            string id,
            IndicatorValueType output,
            IndicatorValueType? input = null) => new(
                id,
                id,
                id,
                IndicatorCategory.Mathematical,
                new Version(1, 0),
                input.HasValue ? [new IndicatorPortDefinition("value", input.Value)] : [],
                [new IndicatorPortDefinition("value", output)],
                [],
                0);
    }

    private sealed class ConstantIndicator(decimal value) : TestIndicator
    {
        public override IndicatorDescriptor Descriptor { get; } =
            Describe($"test.constant.{value}", IndicatorValueType.Number);

        protected override IndicatorResult Calculate(IndicatorUpdateContext update) => new(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                ["value"] = new(IndicatorValueType.Number, value)
            });
    }

    private sealed class MultiplyIndicator(decimal multiplier) : TestIndicator
    {
        public override IndicatorDescriptor Descriptor { get; } =
            Describe($"test.multiply.{multiplier}", IndicatorValueType.Number,
                IndicatorValueType.Number);

        protected override IndicatorResult Calculate(IndicatorUpdateContext update) => new(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                ["value"] = new(
                    IndicatorValueType.Number,
                    update.Inputs["value"].Require<decimal>(IndicatorValueType.Number) * multiplier)
            });
    }

    private sealed class BooleanIndicator : TestIndicator
    {
        public override IndicatorDescriptor Descriptor { get; } =
            Describe("test.boolean", IndicatorValueType.Boolean);

        protected override IndicatorResult Calculate(IndicatorUpdateContext update) => new(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                ["value"] = new(IndicatorValueType.Boolean, true)
            });
    }
}
