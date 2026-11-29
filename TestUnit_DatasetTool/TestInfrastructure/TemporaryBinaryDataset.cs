using System.Text;

namespace DatasetToolTest.TestInfrastructure;

internal sealed class TemporaryBinaryDataset : IDisposable
{
    internal readonly record struct Candle(
        long Ts,
        long Open,
        long High,
        long Low,
        long Close,
        uint Volume,
        byte Symbol);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"BackTest_official_tests_{Guid.NewGuid():N}");

    public TemporaryBinaryDataset()
    {
        Directory.CreateDirectory(_directory);
    }

    public string DirectoryPath => _directory;

    public string PathFor(string fileName) => Path.Combine(_directory, fileName);

    public string WriteIndex(params (uint StartYmd, uint EndYmd)[] records)
    {
        string path = Path.Combine(_directory, "index.bin");

        using var writer = new BinaryWriter(File.Create(path), Encoding.UTF8, leaveOpen: false);
        foreach (var record in records)
        {
            writer.Write(record.StartYmd);
            writer.Write(record.EndYmd);
        }

        return path;
    }

    public IReadOnlyList<Candle> WriteNavigationDataset(
        int fileCount,
        int candlesPerFile,
        DateOnly? firstDateOverride = null)
    {
        if (fileCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(fileCount));
        if (candlesPerFile <= 0)
            throw new ArgumentOutOfRangeException(nameof(candlesPerFile));

        var ranges = new (uint StartYmd, uint EndYmd)[fileCount];
        var allCandles = new List<Candle>(fileCount * candlesPerFile);
        DateOnly firstDate = firstDateOverride ?? new DateOnly(2024, 1, 1);
        long firstTimestamp = new DateTimeOffset(
            firstDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)).ToUnixTimeMilliseconds()
            * 1_000_000L;

        for (int fileIndex = 0; fileIndex < fileCount; fileIndex++)
        {
            DateOnly start = firstDate.AddDays(fileIndex * 7);
            DateOnly end = start.AddDays(6);
            uint startYmd = ToYmd(start);
            uint endYmd = ToYmd(end);
            ranges[fileIndex] = (startYmd, endYmd);

            var candles = new Candle[candlesPerFile];
            for (int candleIndex = 0; candleIndex < candlesPerFile; candleIndex++)
            {
                int globalIndex = fileIndex * candlesPerFile + candleIndex;
                long price = 10_000 + globalIndex;
                candles[candleIndex] = new Candle(
                    Ts: firstTimestamp + globalIndex * 60_000_000_000L,
                    Open: price,
                    High: price + 10,
                    Low: price - 10,
                    Close: price + 5,
                    Volume: (uint)(100 + globalIndex),
                    Symbol: (byte)(fileIndex % 4 + 1));
                allCandles.Add(candles[candleIndex]);
            }

            WriteCandlesTo(
                $"glbx-mdp3-{startYmd}-{endYmd}.ohlcv-1m.bin",
                candles);
        }

        WriteIndexTo("_index.bin", ranges);
        return allCandles;
    }

    public string WriteCandles(params Candle[] candles)
    {
        return WriteCandlesTo("candles.bin", candles);
    }

    public string WriteCandles(string fileName, params Candle[] candles)
    {
        return WriteCandlesTo(fileName, candles);
    }

    private string WriteCandlesTo(string fileName, IReadOnlyCollection<Candle> candles)
    {
        string path = Path.Combine(_directory, fileName);

        using var writer = new BinaryWriter(File.Create(path), Encoding.UTF8, leaveOpen: false);
        foreach (var candle in candles)
        {
            writer.Write(candle.Ts);
            writer.Write(candle.Open);
            writer.Write(candle.High);
            writer.Write(candle.Low);
            writer.Write(candle.Close);
            writer.Write(candle.Volume);
            writer.Write(candle.Symbol);
        }

        return path;
    }

    private string WriteIndexTo(
        string fileName,
        IReadOnlyCollection<(uint StartYmd, uint EndYmd)> records)
    {
        string path = Path.Combine(_directory, fileName);

        using var writer = new BinaryWriter(File.Create(path), Encoding.UTF8, leaveOpen: false);
        foreach (var record in records)
        {
            writer.Write(record.StartYmd);
            writer.Write(record.EndYmd);
        }

        return path;
    }

    private static uint ToYmd(DateOnly date)
        => checked((uint)(date.Year * 10_000 + date.Month * 100 + date.Day));

    public string WriteRaw(params byte[] bytes)
    {
        string path = Path.Combine(_directory, "invalid.bin");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}
