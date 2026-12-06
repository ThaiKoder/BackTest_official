using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class MeasurementConverterTests
{
    [Fact]
    public void ConvertPrice_Uses_Instrument_Tick_Size_And_References()
    {
        var converter = new MeasurementConverter(0.25m);

        Assert.Equal(4, converter.ConvertPrice(
            1, MeasurementUnit.Points, MeasurementUnit.Ticks));
        Assert.Equal(2, converter.ConvertPrice(
            1, MeasurementUnit.Percentage, MeasurementUnit.Points,
            referencePrice: 200));
        Assert.Equal(2, converter.ConvertPrice(
            4, MeasurementUnit.Points, MeasurementUnit.StandardDeviation,
            standardDeviation: 2));
    }

    [Fact]
    public void ConvertPrice_Rejects_Missing_References_And_NonPrice_Units()
    {
        var converter = new MeasurementConverter(0.25m);

        Assert.Throws<ArgumentOutOfRangeException>(() => converter.ConvertPrice(
            1, MeasurementUnit.Percentage, MeasurementUnit.Points));
        Assert.Throws<ArgumentException>(() => converter.ConvertPrice(
            1, MeasurementUnit.Bars, MeasurementUnit.Points));
    }

    [Fact]
    public void ConvertDuration_Converts_Seconds_And_Minutes()
    {
        Assert.Equal(120, MeasurementConverter.ConvertDuration(
            2, MeasurementUnit.Minutes, MeasurementUnit.Seconds));
        Assert.Equal(2, MeasurementConverter.ConvertDuration(
            120, MeasurementUnit.Seconds, MeasurementUnit.Minutes));
    }
}
