using DatasetTool;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DatasetToolTest.JsonToBinaryConverterTest;

public sealed class ReadCandleTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadCandle_Parses_All_Required_Fields(bool useStrings)
    {
        string Quote(long value) => useStrings
            ? $"\"{value.ToString(CultureInfo.InvariantCulture)}\""
            : value.ToString(CultureInfo.InvariantCulture);

        string json = $$"""
        {
          "hd": { "ts_event": "2010-06-07T15:17:00.123456789Z" },
          "open": {{Quote(100)}},
          "high": {{Quote(110)}},
          "low": {{Quote(90)}},
          "close": {{Quote(105)}},
          "volume": {{Quote(1000)}},
          "symbol": "NQH0"
        }
        """;

        var candle = ParseOne(json);

        Assert.Equal(1_275_923_820_123_456_789L, candle.TsNs);
        Assert.Equal(100, candle.O);
        Assert.Equal(110, candle.H);
        Assert.Equal(90, candle.L);
        Assert.Equal(105, candle.C);
        Assert.Equal(1000U, candle.V);
        Assert.Equal(1, candle.SymbolCode);
    }

    [Fact]
    public void ReadCandle_Accepts_Any_Order_And_Skips_Unknown_Nested_Values()
    {
        const string json = """
        {
          "some_nested": { "x": [1, 2, 3], "y": { "z": true } },
          "close": 105,
          "volume": 1000,
          "open": 100,
          "hd": { "publisher_id": 1, "ts_event": "2010-06-07T15:17:00Z" },
          "low": 90,
          "some_array": [{ "a": 1 }, { "b": 2 }],
          "high": 110
        }
        """;

        var candle = ParseOne(json);

        Assert.Equal(100, candle.O);
        Assert.Equal(110, candle.H);
        Assert.Equal(90, candle.L);
        Assert.Equal(105, candle.C);
        Assert.Equal(1000U, candle.V);
    }

    [Theory]
    [InlineData("\"1793232000000000000\"")]
    [InlineData("1793232000000000000")]
    public void ReadCandle_Accepts_Unix_Nanoseconds_As_String_Or_Number(
        string timestampJson)
    {
        string json = $$"""
        {
          "hd": { "ts_event": {{timestampJson}} },
          "open": "29675000000000",
          "high": "29682000000000",
          "low": "29669000000000",
          "close": "29680250000000",
          "volume": "128"
        }
        """;

        Candle1m candle = ParseOne(json);

        Assert.Equal(1_793_232_000_000_000_000L, candle.TsNs);
        Assert.Equal(29_675_000_000_000L, candle.O);
        Assert.Equal(29_680_250_000_000L, candle.C);
    }

    [Theory]
    [InlineData("hd.ts_event", """{ "hd":{}, "open":0, "high":0, "low":0, "close":0, "volume":0 }""")]
    [InlineData("open", """{ "hd":{"ts_event":"2010-06-07T15:17:00Z"}, "high":0, "low":0, "close":0, "volume":0 }""")]
    [InlineData("high", """{ "hd":{"ts_event":"2010-06-07T15:17:00Z"}, "open":0, "low":0, "close":0, "volume":0 }""")]
    [InlineData("low", """{ "hd":{"ts_event":"2010-06-07T15:17:00Z"}, "open":0, "high":0, "close":0, "volume":0 }""")]
    [InlineData("close", """{ "hd":{"ts_event":"2010-06-07T15:17:00Z"}, "open":0, "high":0, "low":0, "volume":0 }""")]
    [InlineData("volume", """{ "hd":{"ts_event":"2010-06-07T15:17:00Z"}, "open":0, "high":0, "low":0, "close":0 }""")]
    public void ReadCandle_Rejects_Each_Missing_Required_Field(string field, string json)
    {
        var exception = Assert.Throws<FormatException>(() => ParseOne(json));

        Assert.Contains(field, exception.Message);
    }

    [Fact]
    public void ReadCandle_Distinguishes_Zero_From_A_Missing_Field()
    {
        const string json = """
        {
          "hd": { "ts_event": "2010-06-07T15:17:00Z" },
          "open": 0, "high": 0, "low": 0, "close": 0, "volume": 0
        }
        """;

        var candle = ParseOne(json);

        Assert.Equal(0, candle.O);
        Assert.Equal(0, candle.H);
        Assert.Equal(0, candle.L);
        Assert.Equal(0, candle.C);
        Assert.Equal(0U, candle.V);
    }

    [Theory]
    [InlineData("""{ "hd":42, "open":1, "high":1, "low":1, "close":1, "volume":1 }""")]
    [InlineData("""{ "hd":{"ts_event":"bad"}, "open":1, "high":1, "low":1, "close":1, "volume":1 }""")]
    [InlineData("""{ "hd":{"ts_event":"2010-06-07T15:17:00Z"}, "open":true, "high":1, "low":1, "close":1, "volume":1 }""")]
    [InlineData("""{ "hd":{"ts_event":"2010-06-07T15:17:00Z"}, "open":1, "high":1, "low":1, "close":1, "volume":-1 }""")]
    public void ReadCandle_Rejects_Invalid_Field_Types_And_Values(string json)
    {
        Assert.ThrowsAny<Exception>(() => ParseOne(json));
    }

    private static Candle1m ParseOne(string json)
    {
        var reader = new Utf8JsonReader(
            Encoding.UTF8.GetBytes(json),
            isFinalBlock: true,
            state: default);

        Assert.True(reader.Read());
        Assert.Equal(JsonTokenType.StartObject, reader.TokenType);
        return JsonToBinaryConverter.ReadCandle(ref reader);
    }
}
