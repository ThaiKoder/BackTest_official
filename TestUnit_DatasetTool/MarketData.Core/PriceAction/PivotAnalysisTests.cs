using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class PivotAnalysisTests
{
    [Theory]
    [InlineData(PriceDirection.Up, 100, 110, 0, PivotRelation.HigherHigh)]
    [InlineData(PriceDirection.Up, 110, 100, 0, PivotRelation.LowerHigh)]
    [InlineData(PriceDirection.Up, 100, 100.5, 1, PivotRelation.EqualHigh)]
    [InlineData(PriceDirection.Down, 100, 110, 0, PivotRelation.HigherLow)]
    [InlineData(PriceDirection.Down, 110, 100, 0, PivotRelation.LowerLow)]
    [InlineData(PriceDirection.Down, 100, 99.5, 1, PivotRelation.EqualLow)]
    public void Compare_Classifies_Hh_Hl_Lh_Ll_And_Equals(
        PriceDirection direction,
        double previousPrice,
        double currentPrice,
        double tolerance,
        PivotRelation expected)
    {
        PricePivot previous = Pivot(1, (decimal)previousPrice, direction);
        PricePivot current = Pivot(2, (decimal)currentPrice, direction);

        Assert.Equal(expected,
            PivotAnalysis.Compare(previous, current, (decimal)tolerance));
    }

    [Fact]
    public void Selection_Supports_Type_Age_And_Alternating_Sequences()
    {
        PricePivot[] pivots =
        [
            Pivot(1, 100, PriceDirection.Up),
            Pivot(2, 90, PriceDirection.Down),
            Pivot(3, 110, PriceDirection.Up),
            Pivot(4, 95, PriceDirection.Down)
        ];

        Assert.Equal([3L], PivotAnalysis.SelectLast(
            pivots, 1, PriceDirection.Up).Select(pivot => pivot.Point.TimestampNanoseconds));
        Assert.True(PivotAnalysis.IsAlternating(pivots));
        Assert.True(PivotAnalysis.AreSimilar(
            [Pivot(1, 100, PriceDirection.Up), Pivot(3, 100.5m, PriceDirection.Up)],
            1,
            PriceDirection.Up));
        Assert.Equal(
            [4L, 3L],
            PivotAnalysis.SelectByImportance(
                pivots,
                pivot => pivot.Point.Price == 95 ? 10 : pivot.Point.TimestampNanoseconds,
                2).Select(pivot => pivot.Point.TimestampNanoseconds));
    }

    [Fact]
    public void Describe_Uses_Explicit_Strength_Method_And_Exposes_All_Characteristics()
    {
        PricePivot previous = Pivot(10, 100, PriceDirection.Up);
        PricePivot current = Pivot(20, 110, PriceDirection.Up);

        PivotCharacteristics characteristics = PivotAnalysis.Describe(
            current,
            currentTimestampNanoseconds: 30,
            prominence: 12,
            durationBars: 4,
            count: 3,
            previous,
            PivotStrengthMethod.ProminencePerBar);

        Assert.Equal(110, characteristics.Price);
        Assert.Equal(PriceDirection.Up, characteristics.Type);
        Assert.Equal(10, characteristics.AgeNanoseconds);
        Assert.Equal(12, characteristics.Prominence);
        Assert.Equal(3, characteristics.Strength);
        Assert.Equal(10, characteristics.Distance);
        Assert.Equal(10, characteristics.DurationNanoseconds);
        Assert.Equal(3, characteristics.Count);
        Assert.Equal(10m / 11m, characteristics.Similarity);
    }

    [Fact]
    public void Similar_Pivot_Groups_Enable_Double_And_Triple_Extrema_Composition()
    {
        PricePivot[] doubleTop =
        [Pivot(1, 100, PriceDirection.Up), Pivot(3, 100.5m, PriceDirection.Up)];
        PricePivot[] tripleBottom =
        [
            Pivot(1, 90, PriceDirection.Down),
            Pivot(3, 89.75m, PriceDirection.Down),
            Pivot(5, 90.25m, PriceDirection.Down)
        ];

        Assert.True(PivotAnalysis.AreSimilar(doubleTop, 1, PriceDirection.Up));
        Assert.True(PivotAnalysis.AreSimilar(tripleBottom, 1, PriceDirection.Down));
    }

    private static PricePivot Pivot(
        long timestamp,
        decimal price,
        PriceDirection direction) => new(
            Guid.NewGuid(),
            new PricePoint(timestamp, price),
            direction,
            ConfirmationState.Confirmed,
            timestamp + 1);
}
