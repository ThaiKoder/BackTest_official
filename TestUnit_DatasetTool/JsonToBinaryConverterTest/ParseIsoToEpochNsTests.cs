using DatasetTool;
using System.Globalization;

namespace DatasetToolTest.JsonToBinaryConverterTest;

public sealed class ParseIsoToEpochNsTests
{
    [Theory]
    [InlineData("2022-06-10T12:30:00Z", 0L)]
    [InlineData("2022-06-10T12:30:00.1Z", 100_000_000L)]
    [InlineData("2022-06-10T12:30:00.123Z", 123_000_000L)]
    [InlineData("2022-06-10T12:30:00.123456Z", 123_456_000L)]
    [InlineData("2022-06-10T12:30:00.123456789Z", 123_456_789L)]
    [InlineData("2022-06-10T12:30:00.123456789999Z", 123_456_789L)]
    [InlineData("2022-06-10T14:30:00.123456789+02:00", 123_456_789L)]
    public void ParseIsoToEpochNs_Returns_Exact_Nanoseconds(
        string value,
        long fractionalNanoseconds)
    {
        long seconds = DateTimeOffset.Parse(
                "2022-06-10T12:30:00Z",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
            .ToUnixTimeSeconds();

        Assert.Equal(
            seconds * 1_000_000_000L + fractionalNanoseconds,
            JsonToBinaryConverter.ParseIsoToEpochNs(value));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-date")]
    [InlineData("2022-06-10T12:30:00.Z")]
    [InlineData("2022-06-10T12:30:00.xyzZ")]
    [InlineData("2022-06-10T12:30:00.123")]
    public void ParseIsoToEpochNs_Rejects_Invalid_Inputs(string value)
    {
        Assert.ThrowsAny<Exception>(() => JsonToBinaryConverter.ParseIsoToEpochNs(value));
    }
}
