using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class RollingExtremaIndicatorTests
{
    [Fact]
    public void Update_Returns_Window_Extrema_And_Absolute_Indexes()
    {
        var indicator = new RollingExtremaIndicator();
        indicator.Initialize(Initialization(
            CandlePriceSource.Close, lookback: 3, offset: 0, includeCurrent: true));

        IndicatorResult first = indicator.Update(Update(0, 10));
        indicator.Update(Update(1, 15));
        IndicatorResult result = indicator.Update(Update(2, 12));

        Assert.False(first.Outputs[ExtremaOutputKeys.Highest].IsValid);
        AssertNumber(result, ExtremaOutputKeys.Highest, 15);
        AssertNumber(result, ExtremaOutputKeys.Lowest, 10);
        AssertNumber(result, ExtremaOutputKeys.HighestIndex, 1);
        AssertNumber(result, ExtremaOutputKeys.LowestIndex, 0);
    }

    [Fact]
    public void Update_Applies_Offset_And_Current_Bar_Exclusion()
    {
        var indicator = new RollingExtremaIndicator();
        indicator.Initialize(Initialization(
            CandlePriceSource.High, lookback: 2, offset: 1, includeCurrent: false));

        indicator.Update(Update(0, 10));
        indicator.Update(Update(1, 20));
        indicator.Update(Update(2, 30));
        IndicatorResult result = indicator.Update(Update(3, 100));

        AssertNumber(result, ExtremaOutputKeys.Highest, 20);
        AssertNumber(result, ExtremaOutputKeys.Lowest, 10);
        AssertNumber(result, ExtremaOutputKeys.HighestIndex, 1);
    }

    [Fact]
    public void Default_Catalog_Registers_Rolling_Extrema()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.Contains("extrema.rolling", registry.Identifiers);
        Assert.IsType<RollingExtremaIndicator>(registry.Create("extrema.rolling"));
    }

    private static IndicatorInitializationContext Initialization(
        CandlePriceSource source,
        int lookback,
        int offset,
        bool includeCurrent) => new(
            "NQZ26",
            0.25m,
            TimeSpan.FromMinutes(1),
            new Dictionary<string, object?>
            {
                ["source"] = source,
                ["lookback"] = lookback,
                ["offset"] = offset,
                ["includeCurrent"] = includeCurrent
            });

    private static IndicatorUpdateContext Update(long index, decimal value) => new(
        index,
        index,
        new PriceActionCandle(index, value, value, value, value, 0),
        new Dictionary<string, IndicatorValue>());

    private static void AssertNumber(IndicatorResult result, string key, decimal expected) =>
        Assert.Equal(expected, result.Outputs[key].Require<decimal>(IndicatorValueType.Number));
}
