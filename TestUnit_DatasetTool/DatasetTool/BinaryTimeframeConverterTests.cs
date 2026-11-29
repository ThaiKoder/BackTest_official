using DatasetTool;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.DatasetTool;

public sealed class BinaryTimeframeConverterTests
{
    private const long MinuteNs = 60_000_000_000L;

    [Fact]
    public void Convert_Aggregates_Ohlcv_And_Preserves_Gaps()
    {
        using var data = new TemporaryBinaryDataset();
        WriteIndex(data, (20240101, 20240107));
        string source = data.WriteCandles(
            "glbx-mdp3-20240101-20240107.ohlcv-1m.bin",
            Candle(0, 100, 110, 90, 105, 10),
            Candle(1, 105, 120, 100, 115, 20),
            Candle(2, 115, 125, 95, 101, 30),
            Candle(4, 130, 140, 120, 135, 40));
        string outputRoot = data.PathFor("timeframes");

        IReadOnlyList<TimeframeConversionResult> results =
            BinaryTimeframeConverter.Convert(data.DirectoryPath, outputRoot, [3]);

        Assert.Single(results);
        Assert.Equal(2, results[0].CandleCount);
        string output = Path.Combine(
            outputRoot,
            "3m",
            Path.GetFileName(source).Replace("ohlcv-1m", "ohlcv-3m"));
        var candles = ReadAll(output);
        Assert.Equal(2, candles.Count);
        Assert.Equal(new CandleRecord(0, 100, 125, 90, 101, 60, 1), candles[0]);
        Assert.Equal(new CandleRecord(3 * MinuteNs, 130, 140, 120, 135, 40, 1), candles[1]);
    }

    [Fact]
    public void Convert_Creates_Multiple_Timeframes_In_One_Request()
    {
        using var data = new TemporaryBinaryDataset();
        WriteIndex(data, (20240101, 20240107));
        data.WriteCandles(
            "glbx-mdp3-20240101-20240107.ohlcv-1m.bin",
            Enumerable.Range(0, 10)
                .Select(i => Candle(i, 100 + i, 110 + i, 90 + i, 105 + i, 1))
                .ToArray());
        string outputRoot = data.PathFor("timeframes");

        IReadOnlyList<TimeframeConversionResult> results =
            BinaryTimeframeConverter.Convert(data.DirectoryPath, outputRoot, [5, 3, 5]);

        Assert.Equal([3, 5], results.Select(result => result.Timeframe.Minutes));
        Assert.Equal([4L, 2L], results.Select(result => result.CandleCount));
        Assert.True(File.Exists(Path.Combine(outputRoot, "3m", "_index.bin")));
        Assert.True(File.Exists(Path.Combine(outputRoot, "5m", "_index.bin")));
    }

    [Fact]
    public void Convert_Skips_Duplicate_Candles_Across_File_Boundaries()
    {
        using var data = new TemporaryBinaryDataset();
        WriteIndex(data, (20240101, 20240107), (20240108, 20240114));
        data.WriteCandles(
            "glbx-mdp3-20240101-20240107.ohlcv-1m.bin",
            Candle(0, 100, 110, 90, 101, 1),
            Candle(1, 101, 111, 91, 102, 1),
            Candle(2, 102, 112, 92, 103, 1));
        data.WriteCandles(
            "glbx-mdp3-20240108-20240114.ohlcv-1m.bin",
            Candle(2, 999, 999, 999, 999, 999),
            Candle(3, 103, 113, 93, 104, 1),
            Candle(4, 104, 114, 94, 105, 1),
            Candle(5, 105, 115, 95, 106, 1));
        string outputRoot = data.PathFor("timeframes");

        BinaryTimeframeConverter.Convert(data.DirectoryPath, outputRoot, [3]);

        string directory = Path.Combine(outputRoot, "3m");
        var candles = Directory
            .EnumerateFiles(directory, "*.ohlcv-3m.bin")
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .SelectMany(ReadAll)
            .ToArray();
        Assert.Equal(2, candles.Length);
        Assert.Equal([0L, 3 * MinuteNs], candles.Select(candle => candle.Timestamp));
        Assert.Equal(103, candles[0].Close);
        Assert.Equal(106, candles[1].Close);
        Assert.Equal(candles.Length, candles.Select(candle => candle.Timestamp).Distinct().Count());
    }

    [Fact]
    public void Convert_Rejects_Aggregated_Volume_Overflow_Without_Final_Output()
    {
        using var data = new TemporaryBinaryDataset();
        WriteIndex(data, (20240101, 20240107));
        data.WriteCandles(
            "glbx-mdp3-20240101-20240107.ohlcv-1m.bin",
            Candle(0, 100, 110, 90, 101, uint.MaxValue),
            Candle(1, 101, 111, 91, 102, 1));
        string outputRoot = data.PathFor("timeframes");

        Assert.Throws<InvalidDataException>(
            () => BinaryTimeframeConverter.Convert(data.DirectoryPath, outputRoot, [3]));

        string directory = Path.Combine(outputRoot, "3m");
        Assert.False(Directory.Exists(directory) &&
                     Directory.EnumerateFiles(directory, "*.bin").Any());
        Assert.False(Directory.Exists(directory) &&
                     Directory.EnumerateFiles(directory, "*.tmp").Any());
    }

    [Fact]
    public void Convert_Accepts_Custom_Minute_Timeframes()
    {
        using var data = new TemporaryBinaryDataset();
        WriteIndex(data, (20240101, 20240107));
        data.WriteCandles(
            "glbx-mdp3-20240101-20240107.ohlcv-1m.bin",
            Candle(0, 100, 110, 90, 101, 1));

        IReadOnlyList<TimeframeConversionResult> result =
            BinaryTimeframeConverter.Convert(
                data.DirectoryPath,
                data.PathFor("timeframes"),
                [7]);

        Assert.Equal("7m", Assert.Single(result).Timeframe.Slug);
        Assert.True(File.Exists(data.PathFor("timeframes/7m/_index.bin")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10_081)]
    public void Convert_Rejects_Timeframes_Outside_The_Allowed_Range(int minutes)
    {
        using var data = new TemporaryBinaryDataset();
        WriteIndex(data, (20240101, 20240107));
        data.WriteCandles(
            "glbx-mdp3-20240101-20240107.ohlcv-1m.bin",
            Candle(0, 100, 110, 90, 101, 1));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            BinaryTimeframeConverter.Convert(
                data.DirectoryPath,
                data.PathFor("timeframes"),
                [minutes]));
    }

    [Theory]
    [InlineData(7, "7m", "7 minutes")]
    [InlineData(90, "90m", "90 minutes")]
    [InlineData(120, "2h", "2 hours")]
    [InlineData(1_440, "1d", "1 day")]
    public void TimeframeSpec_Creates_And_Parses_Canonical_Slugs(
        int minutes,
        string slug,
        string displayName)
    {
        TimeframeSpec timeframe = TimeframeSpec.Create(minutes);

        Assert.Equal(slug, timeframe.Slug);
        Assert.Equal(displayName, timeframe.DisplayName);
        Assert.True(TimeframeSpec.TryParseSlug(slug, out TimeframeSpec parsed));
        Assert.Equal(timeframe, parsed);
    }

    private static TemporaryBinaryDataset.Candle Candle(
        int minute,
        long open,
        long high,
        long low,
        long close,
        uint volume)
        => new(minute * MinuteNs, open, high, low, close, volume, 1);

    private static void WriteIndex(
        TemporaryBinaryDataset data,
        params (uint StartYmd, uint EndYmd)[] ranges)
    {
        string index = data.WriteIndex(ranges);
        File.Move(index, data.PathFor("_index.bin"));
    }

    private static List<CandleRecord> ReadAll(string path)
    {
        using var binary = new Binary(path);
        var candles = new List<CandleRecord>();
        binary.ReadAllFast((timestamp, open, high, low, close, volume, symbol) =>
            candles.Add(new CandleRecord(timestamp, open, high, low, close, volume, symbol)));
        return candles;
    }

    private sealed record CandleRecord(
        long Timestamp,
        long Open,
        long High,
        long Low,
        long Close,
        uint Volume,
        byte Symbol);
}
