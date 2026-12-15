using Avalonia;
using BacktestApp.Controls;

namespace DatasetToolTest.BackTestApp.Controls;

public sealed class CandleSnapResolverTests
{
    private const long Fixed = 1_000_000_000L;
    private const long Minute = 60 * 1_000_000_000L;

    private sealed class FakeSource(params (long O, long H, long L, long C)[] candles) : ICandleSnapSource
    {
        public int LastIndex { get; set; } = candles.Length - 1;
        public long TimestampNs(int index) => index * Minute;
        public long Open(int index) => candles[index].O * Fixed;
        public long High(int index) => candles[index].H * Fixed;
        public long Low(int index) => candles[index].L * Fixed;
        public long Close(int index) => candles[index].C * Fixed;
    }

    // 1 minute = 100 px ; 1 point de prix = 10 px (Y croissant vers le bas)
    private static double X(long ns) => ns / (double)Minute * 100;
    private static double Y(long priceFixed) => 1000 - priceFixed / (double)Fixed * 10;

    private static CandleSnapHit? Resolve(FakeSource source, double x, double price, double distance = 14)
    {
        var mouse = new Point(x, 1000 - price * 10);
        return CandleSnapResolver.Resolve(
            source, mouse, (long)(x / 100 * Minute), distance, 40, X, Y);
    }

    [Fact]
    public void Wick_Tips_Return_The_Exact_High_And_Low()
    {
        var source = new FakeSource((100, 110, 90, 105));

        CandleSnapHit high = Resolve(source, 3, 110.4)!.Value;
        CandleSnapHit low = Resolve(source, -2, 89.7)!.Value;

        Assert.Equal(CandleSnapKind.High, high.Kind);
        Assert.Equal(new ChartPoint(0, 110 * Fixed), high.Point);
        Assert.Equal(CandleSnapKind.Low, low.Kind);
        Assert.Equal(new ChartPoint(0, 90 * Fixed), low.Point);
    }

    [Fact]
    public void Bullish_Body_Uses_Close_As_High_And_Open_As_Low()
    {
        var source = new FakeSource((100, 120, 80, 110));

        Assert.Equal(110 * Fixed, Resolve(source, 10, 110.3)!.Value.Point.PriceFixed);
        Assert.Equal(CandleSnapKind.BodyHigh, Resolve(source, 10, 110.3)!.Value.Kind);
        Assert.Equal(100 * Fixed, Resolve(source, 10, 99.8)!.Value.Point.PriceFixed);
        Assert.Equal(CandleSnapKind.BodyLow, Resolve(source, 10, 99.8)!.Value.Kind);
    }

    [Fact]
    public void Bearish_Body_Uses_Open_As_High_And_Close_As_Low()
    {
        var source = new FakeSource((110, 120, 80, 100));

        CandleSnapHit bodyHigh = Resolve(source, 10, 110.2)!.Value;
        CandleSnapHit bodyLow = Resolve(source, 10, 100.2)!.Value;

        Assert.Equal((CandleSnapKind.BodyHigh, 110 * Fixed), (bodyHigh.Kind, bodyHigh.Point.PriceFixed));
        Assert.Equal((CandleSnapKind.BodyLow, 100 * Fixed), (bodyLow.Kind, bodyLow.Point.PriceFixed));
        Assert.True(bodyHigh.IsBodyBorder);
        Assert.Equal(X(0) - 20, bodyHigh.BodyLeft);
        Assert.Equal(X(0) + 20, bodyHigh.BodyRight);
    }

    [Fact]
    public void Body_Border_Is_Reachable_Anywhere_Along_Its_Width()
    {
        var source = new FakeSource((100, 120, 80, 110));

        CandleSnapHit? edge = Resolve(source, 18, 110);

        Assert.Equal(CandleSnapKind.BodyHigh, edge!.Value.Kind);
        Assert.Equal(0, edge.Value.Point.TimestampNs);
    }

    [Fact]
    public void Doji_And_Wickless_Candles_Resolve_Deterministically()
    {
        var doji = new FakeSource((100, 100, 100, 100));

        CandleSnapHit first = Resolve(doji, 0, 100)!.Value;
        CandleSnapHit second = Resolve(doji, 0, 100)!.Value;

        Assert.Equal(CandleSnapKind.High, first.Kind);   // priorité High > Low > BodyHigh > BodyLow
        Assert.Equal(first, second);
        Assert.Equal(100 * Fixed, first.Point.PriceFixed);

        var wickless = new FakeSource((100, 110, 100, 110));
        Assert.Equal(CandleSnapKind.High, Resolve(wickless, 0, 110)!.Value.Kind);
        Assert.Equal(CandleSnapKind.Low, Resolve(wickless, 0, 100)!.Value.Kind);
    }

    [Fact]
    public void Nothing_Is_Returned_Beyond_The_Snap_Distance()
    {
        var source = new FakeSource((100, 110, 90, 105));

        Assert.Null(Resolve(source, 3, 125));    // 150 px au-dessus du High
        Assert.NotNull(Resolve(source, 3, 111)); // 10 px
    }

    [Fact]
    public void Closest_Candidate_Wins_Between_Two_Candles()
    {
        var source = new FakeSource((100, 110, 90, 105), (100, 110, 90, 105));

        Assert.Equal(0, Resolve(source, 45, 110, distance: 60)!.Value.CandleIndex);
        Assert.Equal(1, Resolve(source, 55, 110, distance: 60)!.Value.CandleIndex);
    }

    [Fact]
    public void Candles_Beyond_The_Replay_Boundary_Are_Never_Offered()
    {
        var source = new FakeSource((100, 110, 90, 105), (100, 150, 90, 105)) { LastIndex = 0 };

        CandleSnapHit? hit = Resolve(source, 100, 150, distance: 30);

        Assert.True(hit is null || hit.Value.CandleIndex == 0);
    }

    [Fact]
    public void Empty_Source_Returns_Nothing()
    {
        Assert.Null(Resolve(new FakeSource(), 0, 100));
    }
}
