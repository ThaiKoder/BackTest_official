using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using System.Globalization;

namespace DatasetToolTest.DatasetTool;

public sealed class ContinuityCheckerTests
{
    [Fact]
    public void Run_Preserves_Daily_Continuity_Across_File_Boundaries()
    {
        using var data = new TemporaryBinaryDataset();
        string first = data.WriteCandles(
            "first.bin",
            Candle("2026-01-05T10:00:00Z", 1),
            Candle("2026-01-05T10:01:00Z", 1),
            Candle("2026-01-06T10:00:00Z", 1));
        string second = data.WriteCandles(
            "second.bin",
            Candle("2026-01-06T10:01:00Z", 1),
            Candle("2026-01-06T10:02:00Z", 1),
            Candle("2026-01-07T10:00:00Z", 2));

        var report = ContinuityChecker.Run([first, second]);

        Assert.Equal(2, report.FilesProcessed);
        Assert.Equal(6, report.CandlesProcessed);
        Assert.Equal(new SymbolContinuityResult(3, 2, 0), report.Symbols[1]);
        Assert.Equal(new SymbolContinuityResult(0, 1, 0), report.Symbols[2]);
        Assert.Equal(new SymbolContinuityResult(0, 0, 0), report.Symbols[3]);
        Assert.Equal(new SymbolContinuityResult(0, 0, 0), report.Symbols[4]);
    }

    [Fact]
    public void Run_Respects_File_And_Candle_Limits()
    {
        using var data = new TemporaryBinaryDataset();
        string first = data.WriteCandles(
            "first.bin",
            Candle("2026-01-05T10:00:00Z", 1),
            Candle("2026-01-05T10:01:00Z", 1));
        string second = data.WriteCandles(
            "second.bin",
            Candle("2026-01-06T10:00:00Z", 1),
            Candle("2026-01-06T10:01:00Z", 1));

        var report = ContinuityChecker.Run(
            [first, second],
            limitFiles: 1,
            limitCandles: 1);

        Assert.Equal(1, report.FilesProcessed);
        Assert.Equal(1, report.CandlesProcessed);
        Assert.Equal(new SymbolContinuityResult(0, 1, 0), report.Symbols[1]);
    }

    [Fact]
    public void Run_Rejects_Invalid_Arguments()
    {
        Assert.Throws<ArgumentNullException>(() => ContinuityChecker.Run(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ContinuityChecker.Run([], limitFiles: -2));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ContinuityChecker.Run([], limitCandles: -2));
    }

    private static TemporaryBinaryDataset.Candle Candle(string timestamp, byte symbol)
    {
        long ts = DateTimeOffset.Parse(
                timestamp,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
            .ToUnixTimeSeconds() * 1_000_000_000L;

        return new TemporaryBinaryDataset.Candle(
            ts,
            Open: 100,
            High: 110,
            Low: 90,
            Close: 105,
            Volume: 1,
            Symbol: symbol);
    }
}
