using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using System.Globalization;
using System.Text;

namespace DatasetToolTest.JsonToBinaryConverterTest;

public sealed class ConvertJsonTests
{
    [Fact]
    public void ConvertJson_Writes_Only_Unique_Records_For_The_Matching_Quarter()
    {
        using var data = new TemporaryBinaryDataset();
        string input = data.PathFor("candles.jsonl");
        string output = data.PathFor("candles.bin");

        string first = Json("2026-01-05T12:00:00Z", "NQH6", 100);
        string duplicateTimestamp = Json("2026-01-05T12:00:00Z", "NQH6", 999);
        string wrongQuarter = Json("2026-01-05T12:01:00Z", "NQM6", 200);
        string second = Json("2026-01-05T12:02:00Z", "NQH6", 300);
        File.WriteAllText(
            input,
            string.Join('\n', first, duplicateTimestamp, wrongQuarter, second),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        JsonToBinaryConverter.ConvertJson(input, output);

        Assert.Equal(2 * JsonToBinaryConverter.CandleRecordSize, new FileInfo(output).Length);
        using var reader = new BinaryReader(File.OpenRead(output));
        AssertRecord(reader, ToNs("2026-01-05T12:00:00Z"), open: 100, symbol: 1);
        AssertRecord(reader, ToNs("2026-01-05T12:02:00Z"), open: 300, symbol: 1);
        Assert.Equal(reader.BaseStream.Length, reader.BaseStream.Position);
        Assert.False(File.Exists(output + ".tmp"));
    }

    [Fact]
    public void ConvertJson_Replaces_An_Existing_Output_Only_After_Success()
    {
        using var data = new TemporaryBinaryDataset();
        string input = data.PathFor("candles.jsonl");
        string output = data.PathFor("candles.bin");
        File.WriteAllText(input, Json("2026-01-05T12:00:00Z", "NQH6", 100));
        File.WriteAllBytes(output, [1, 2, 3]);

        JsonToBinaryConverter.ConvertJson(input, output);

        Assert.Equal(JsonToBinaryConverter.CandleRecordSize, new FileInfo(output).Length);
    }

    [Fact]
    public void ConvertJson_Reports_Line_And_Removes_Temporary_File_On_Invalid_Input()
    {
        using var data = new TemporaryBinaryDataset();
        string input = data.PathFor("broken.jsonl");
        string output = data.PathFor("candles.bin");
        File.WriteAllText(
            input,
            Json("2026-01-05T12:00:00Z", "NQH6", 100) + "\r\n" +
            """{ "hd":{"ts_event":"2026-01-05T12:01:00Z"}, "open":1 }""");

        var exception = Assert.Throws<FormatException>(
            () => JsonToBinaryConverter.ConvertJson(input, output));

        Assert.Contains("broken.jsonl", exception.Message);
        Assert.Contains("ligne 2", exception.Message);
        Assert.False(File.Exists(output));
        Assert.False(File.Exists(output + ".tmp"));
    }

    [Fact]
    public void ConvertJson_Honors_Cancellation_Without_Publishing_Partial_Output()
    {
        using var data = new TemporaryBinaryDataset();
        string input = data.PathFor("candles.jsonl");
        string output = data.PathFor("candles.bin");
        File.WriteAllText(input, Json("2026-01-05T12:00:00Z", "NQH6", 100) + "\n");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => JsonToBinaryConverter.ConvertJson(input, output, cancellation.Token));
        Assert.False(File.Exists(output));
        Assert.False(File.Exists(output + ".tmp"));
    }

    [Theory]
    [InlineData("2026-03-19T23:59:00Z", 1)]
    [InlineData("2026-03-20T00:00:00Z", 2)]
    [InlineData("2026-06-18T23:59:00Z", 2)]
    [InlineData("2026-06-19T00:00:00Z", 3)]
    [InlineData("2026-09-17T23:59:00Z", 3)]
    [InlineData("2026-09-18T00:00:00Z", 4)]
    [InlineData("2026-12-17T23:59:00Z", 4)]
    [InlineData("2026-12-18T00:00:00Z", 1)]
    public void GetQuarter_Changes_After_The_Thursday_Before_Third_Friday(
        string timestamp,
        byte expected)
    {
        Assert.Equal(expected, JsonToBinaryConverter.GetQuarter(ToNs(timestamp)));
    }

    private static string Json(string timestamp, string symbol, long open)
        => $$"""{"hd":{"ts_event":"{{timestamp}}"},"open":{{open}},"high":{{open + 10}},"low":{{open - 10}},"close":{{open + 5}},"volume":1000,"symbol":"{{symbol}}"}""";

    private static void AssertRecord(BinaryReader reader, long timestamp, long open, byte symbol)
    {
        Assert.Equal(timestamp, reader.ReadInt64());
        Assert.Equal(open, reader.ReadInt64());
        Assert.Equal(open + 10, reader.ReadInt64());
        Assert.Equal(open - 10, reader.ReadInt64());
        Assert.Equal(open + 5, reader.ReadInt64());
        Assert.Equal(1000U, reader.ReadUInt32());
        Assert.Equal(symbol, reader.ReadByte());
    }

    private static long ToNs(string value)
        => DateTimeOffset.Parse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
            .ToUnixTimeSeconds() * 1_000_000_000L;
}
