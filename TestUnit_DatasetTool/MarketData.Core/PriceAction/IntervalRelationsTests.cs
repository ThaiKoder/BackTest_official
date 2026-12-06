using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class IntervalRelationsTests
{
    [Fact]
    public void Relations_Calculate_Inclusion_Overlap_Intersection_And_Distance()
    {
        var first = new PriceInterval(10, 20);
        var inside = new PriceInterval(12, 18);
        var overlap = new PriceInterval(15, 25);
        var distant = new PriceInterval(30, 40);

        Assert.True(IntervalRelations.Includes(first, inside));
        Assert.True(IntervalRelations.Engulfs(first, inside, strict: true));
        Assert.Equal(5, IntervalRelations.Overlap(first, overlap));
        Assert.Equal(new PriceInterval(15, 20),
            IntervalRelations.Intersection(first, overlap));
        Assert.Equal(10, IntervalRelations.Distance(first, distant));
        Assert.Null(IntervalRelations.Intersection(first, distant));
    }

    [Fact]
    public void Similarity_Normalizes_Against_Each_Supported_Reference()
    {
        var first = new PriceInterval(0, 10);
        var second = new PriceInterval(5, 25);

        Assert.Equal(0.5m,
            IntervalRelations.Similarity(first, second, IntervalNormalization.First));
        Assert.Equal(0.25m,
            IntervalRelations.Similarity(first, second, IntervalNormalization.Second));
        Assert.Equal(0.2m,
            IntervalRelations.Similarity(first, second, IntervalNormalization.Union));
        Assert.Null(IntervalRelations.Similarity(
            new PriceInterval(1, 1), new PriceInterval(1, 1), IntervalNormalization.Union));
    }

    [Fact]
    public void CrossingDirection_Reports_Only_Entry_Transitions()
    {
        var target = new PriceInterval(10, 20);

        Assert.Equal(PriceDirection.Up,
            IntervalRelations.CrossingDirection(9, 10, target));
        Assert.Equal(PriceDirection.Down,
            IntervalRelations.CrossingDirection(21, 20, target));
        Assert.Equal(PriceDirection.Neutral,
            IntervalRelations.CrossingDirection(12, 15, target));
    }

    [Fact]
    public void Candle_Intervals_Distinguish_Body_And_Full_Range()
    {
        var candle = new PriceActionCandle(1, 100, 115, 90, 110, 1);

        Assert.Equal(new PriceInterval(100, 110), PriceInterval.FromBody(candle));
        Assert.Equal(new PriceInterval(90, 115), PriceInterval.FromRange(candle));
        Assert.Equal(-15, IntervalRelations.AmplitudeDifference(
            PriceInterval.FromBody(candle), PriceInterval.FromRange(candle)));
        Assert.Throws<ArgumentException>(() => new PriceInterval(2, 1));
    }
}
