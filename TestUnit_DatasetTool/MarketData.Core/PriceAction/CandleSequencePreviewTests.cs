using MarketData.Core.PriceAction;

namespace TestUnit_DatasetTool.MarketData.Core.PriceAction;

public sealed class CandleSequencePreviewTests
{
    [Fact]
    public void DefaultSequence_HasStableTemporalReferences_AndAlignedValidOhlc()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(5);

        Assert.True(sequence.IsValid);
        Assert.Equal([5, 4, 3, 2, 1, 0], sequence.Candles.Select(candle => candle.BarsAgo));
        Assert.All(sequence.Candles, candle =>
        {
            Assert.Equal(CandleDirectionConstraint.Both, candle.Direction);
            Assert.False(candle.IsExplicitlyModified);
            Assert.Equal(CandleSequencePreview.InitialOpen, candle.Open);
            Assert.Equal(CandleSequencePreview.InitialHigh, candle.High);
            Assert.Equal(CandleSequencePreview.InitialLow, candle.Low);
            Assert.Equal(CandleSequencePreview.InitialClose, candle.Close);
        });
    }

    [Fact]
    public void Resize_PreservesExistingIds_AndInitializesOnlyNewBarsAgo()
    {
        CandleSequencePreview original = CandleSequencePreview.Create(2);
        Dictionary<int, Guid> ids = original.Candles.ToDictionary(candle => candle.BarsAgo, candle => candle.Id);

        CandleSequencePreview enlarged = original.Resize(5);
        CandleSequencePreview reduced = enlarged.Resize(1);

        Assert.Equal(ids[0], enlarged.Candles.Single(candle => candle.BarsAgo == 0).Id);
        Assert.Equal(ids[1], enlarged.Candles.Single(candle => candle.BarsAgo == 1).Id);
        Assert.Equal(ids[2], enlarged.Candles.Single(candle => candle.BarsAgo == 2).Id);
        Assert.Equal(ids[0], reduced.Candles.Single(candle => candle.BarsAgo == 0).Id);
        Assert.Equal(ids[1], reduced.Candles.Single(candle => candle.BarsAgo == 1).Id);
        Assert.True(enlarged.IsValid);
        Assert.True(reduced.IsValid);
    }

    [Fact]
    public void Resize_RejectsRemovalOfACandleReferencedByAFilter()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(3);
        CandlePreviewConfiguration referenced = sequence.Candles.Single(candle =>
            candle.BarsAgo == 3) with
        {
            FilterReferences = ["filter.body.minimum"]
        };
        sequence = sequence.UpdateCandle(referenced);

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            sequence.Resize(2));

        Assert.Contains("N - 3", exception.Message);
        Assert.Equal(4, sequence.Candles.Count);
    }

    [Fact]
    public void DirectionChanges_ReflowDependentsDeterministically_AndBothRealigns()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(2);
        CandlePreviewConfiguration middle = sequence.Candles.Single(candle => candle.BarsAgo == 1);

        CandleSequencePreview bullish = sequence.UpdateCandle(middle with
        {
            Direction = CandleDirectionConstraint.Bullish
        });
        CandlePreviewConfiguration bullishMiddle = bullish.Candles.Single(candle => candle.BarsAgo == 1);
        CandlePreviewConfiguration current = bullish.Candles.Single(candle => candle.BarsAgo == 0);

        Assert.True(bullishMiddle.Close > bullishMiddle.Open);
        Assert.False(current.IsExplicitlyModified);
        Assert.Equal(Center(bullishMiddle), Center(current));
        Assert.Equal(
            CandleSequencePreview.DirectionStep,
            Center(bullishMiddle) - Center(bullish.Candles.Single(candle => candle.BarsAgo == 2)));

        CandleSequencePreview restored = bullish.UpdateCandle(bullishMiddle with
        {
            Direction = CandleDirectionConstraint.Both
        });
        Assert.Equal(
            Center(restored.Candles.Single(candle => candle.BarsAgo == 2)),
            Center(restored.Candles.Single(candle => candle.BarsAgo == 1)));
    }

    [Fact]
    public void BearishReflowIsStableAcrossRepeatedUpdates()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(2);
        CandlePreviewConfiguration middle = sequence.Candles.Single(candle => candle.BarsAgo == 1);
        sequence = sequence.UpdateCandle(middle with
        {
            Direction = CandleDirectionConstraint.Bearish
        });
        CandlePreviewConfiguration bearish = sequence.Candles.Single(candle => candle.BarsAgo == 1);
        CandleSequencePreview repeated = sequence.UpdateCandle(bearish);

        Assert.True(bearish.Close < bearish.Open);
        Assert.Equal(
            -CandleSequencePreview.DirectionStep,
            Center(bearish) - Center(sequence.Candles.Single(candle => candle.BarsAgo == 2)));
        Assert.Equal(sequence.Candles, repeated.Candles);
    }

    [Fact]
    public void ZeroRangeCandleUsesTheReferenceDomainWithoutDivisionByZero()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(0);
        CandlePreviewConfiguration candle = sequence.Candles[0];
        sequence = sequence.UpdateCandle(candle with
        {
            Open = 50,
            High = 50,
            Low = 50,
            Close = 50,
            IsOhlcExplicitlyModified = true
        });

        CandlePreviewPriceScale scale = CandlePreviewPriceScale.FromCandles(sequence.Candles);

        Assert.Equal(CandlePreviewPriceScale.InitialMinimum, scale.Minimum);
        Assert.Equal(CandlePreviewPriceScale.InitialMaximum, scale.Maximum);
        Assert.Equal(60, scale.PriceToY(50, 10, 100), 8);
    }

    [Fact]
    public void Scale_IsCommon_ExtendsBeyondReferenceDomain_AndMapsPricesMonotonically()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(1);
        CandlePreviewConfiguration current = sequence.Candles.Single(candle => candle.BarsAgo == 0);
        sequence = sequence.UpdateCandle(current with
        {
            Open = 110,
            High = 140,
            Low = -20,
            Close = 120,
            IsOhlcExplicitlyModified = true
        });

        CandlePreviewPriceScale scale = CandlePreviewPriceScale.FromCandles(sequence.Candles);

        Assert.Equal(-20, scale.Minimum);
        Assert.Equal(140, scale.Maximum);
        Assert.True(scale.PriceToY(140, 10, 100) < scale.PriceToY(0, 10, 100));
        Assert.Equal(10, scale.PriceToY(140, 10, 100), 8);
    }

    [Theory]
    [InlineData(CandleDirectionConstraint.Bullish, CandleInteractionZone.BodyTop, CandleCharacteristic.Close)]
    [InlineData(CandleDirectionConstraint.Bullish, CandleInteractionZone.BodyBottom, CandleCharacteristic.Open)]
    [InlineData(CandleDirectionConstraint.Bearish, CandleInteractionZone.BodyTop, CandleCharacteristic.Open)]
    [InlineData(CandleDirectionConstraint.Bearish, CandleInteractionZone.BodyBottom, CandleCharacteristic.Close)]
    [InlineData(CandleDirectionConstraint.Both, CandleInteractionZone.BodyTop, CandleCharacteristic.BodyHigh)]
    [InlineData(CandleDirectionConstraint.Both, CandleInteractionZone.BodyBottom, CandleCharacteristic.BodyLow)]
    public void BodyZonesResolveByConstraint(
        CandleDirectionConstraint direction,
        CandleInteractionZone zone,
        CandleCharacteristic expected)
    {
        CandlePreviewConfiguration candle = CandleSequencePreview.Create(0).Candles[0] with
        {
            Direction = direction
        };

        Assert.Equal(expected, candle.Resolve(zone));
    }

    private static decimal Center(CandlePreviewConfiguration candle) =>
        (candle.High + candle.Low) / 2m;
}
