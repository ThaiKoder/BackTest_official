namespace DatasetToolTest.TestInfrastructure;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CandleChartTestCollection
{
    public const string Name = "Candle chart";
}
