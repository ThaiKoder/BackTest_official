using DatasetTool;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.DatasetTool;

public sealed class JsonValidatorTests
{
    [Fact]
    public async Task ValidateJsonlAsync_Counts_Valid_Invalid_And_Blank_Lines()
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.PathFor("mixed.jsonl");
        await File.WriteAllTextAsync(
            path,
            ValidJson("2026-01-05T12:00:00.123456789Z") + "\r\n" +
            "\r\n" +
            """{"hd":{"ts_event":"bad"},"open":1,"high":2,"low":0,"close":1,"volume":1}""" + "\n" +
            ValidJson("2026-01-05T12:01:00Z"));

        var result = await JsonValidator.ValidateJsonlAsync(path);

        Assert.Equal(4, result.Lines);
        Assert.Equal(2, result.ValidCandles);
        Assert.Equal(1, result.InvalidLines);
        Assert.Equal(3, result.FirstErrorLine);
        Assert.False(string.IsNullOrEmpty(result.FirstError));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("4294967296")]
    [InlineData("true")]
    public async Task ValidateJsonlAsync_Rejects_Invalid_UInt32_Volumes(string volume)
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.PathFor("invalid-volume.jsonl");
        await File.WriteAllTextAsync(
            path,
            $$"""{"hd":{"ts_event":"2026-01-05T12:00:00Z"},"open":1,"high":2,"low":0,"close":1,"volume":{{volume}}}""");

        var result = await JsonValidator.ValidateJsonlAsync(path);

        Assert.Equal(0, result.ValidCandles);
        Assert.Equal(1, result.InvalidLines);
        Assert.Equal(1, result.FirstErrorLine);
    }

    [Fact]
    public async Task ValidateJsonlAsync_Honors_Cancellation()
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.PathFor("valid.jsonl");
        await File.WriteAllTextAsync(path, ValidJson("2026-01-05T12:00:00Z"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            JsonValidator.ValidateJsonlAsync(path, cancellation.Token));
    }

    private static string ValidJson(string timestamp)
        => $$"""{"hd":{"ts_event":"{{timestamp}}"},"open":1,"high":2,"low":0,"close":1,"volume":1}""";
}
