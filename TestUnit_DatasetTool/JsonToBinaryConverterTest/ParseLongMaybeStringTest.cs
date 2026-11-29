using DatasetTool;
using System.Text;
using System.Text.Json;

namespace DatasetToolTest.JsonToBinaryConverterTest;

public sealed class ParseLongMaybeStringTests
{
    [Theory]
    [InlineData("123456", 123456L)]
    [InlineData("\"123456\"", 123456L)]
    [InlineData("-42", -42L)]
    [InlineData("\"-42\"", -42L)]
    [InlineData("0", 0L)]
    [InlineData("9223372036854775807", long.MaxValue)]
    [InlineData("-9223372036854775808", long.MinValue)]
    public void ParseLongMaybeString_Accepts_Valid_Integer_Representations(
        string json,
        long expected)
    {
        Assert.Equal(expected, Parse(json));
    }

    [Theory]
    [InlineData("\"abc\"")]
    [InlineData("\"9223372036854775808\"")]
    [InlineData("9223372036854775808")]
    [InlineData("1.5")]
    public void ParseLongMaybeString_Rejects_Invalid_Or_Overflowing_Numbers(string json)
    {
        Assert.ThrowsAny<Exception>(() => Parse(json));
    }

    [Theory]
    [InlineData("true", "True")]
    [InlineData("null", "Null")]
    [InlineData("{}", "StartObject")]
    public void ParseLongMaybeString_Reports_Unexpected_Token(string json, string token)
    {
        var exception = Assert.Throws<FormatException>(() => Parse(json));

        Assert.Contains("Nombre invalide", exception.Message);
        Assert.Contains(token, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static long Parse(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        Assert.True(reader.Read());
        return JsonToBinaryConverter.ParseLongMaybeString(ref reader);
    }
}
