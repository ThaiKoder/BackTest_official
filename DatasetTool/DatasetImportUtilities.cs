using System.Text;

namespace DatasetTool;

internal static class DatasetImportUtilities
{
    private const long NanosecondsPerSecond = MarketData.Core.MarketDataFormat.NanosecondsPerSecond;

    public static void AddTradeToCandles(
        char action,
        string symbol,
        long timestampNs,
        long price,
        uint size,
        SortedDictionary<long, ImportedCandle> candles,
        ref string? primarySymbol,
        bool useNqFrontContract)
    {
        if (action != 'T') return;

        bool selected;
        if (useNqFrontContract)
        {
            selected = string.Equals(
                symbol,
                GetNqFrontSymbol(timestampNs),
                StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            primarySymbol ??= symbol;
            selected = string.Equals(symbol, primarySymbol, StringComparison.Ordinal);
        }
        if (!selected) return;

        long bucket = Math.DivRem(timestampNs, NanosecondsPerSecond, out _) *
                      NanosecondsPerSecond;
        if (candles.TryGetValue(bucket, out ImportedCandle current))
            candles[bucket] = current.Add(price, size);
        else
            candles.Add(bucket, ImportedCandle.Create(price, size));
    }

    public static void WriteCandles(
        string path,
        IReadOnlyDictionary<long, ImportedCandle> candles)
    {
        using var writer = new BinaryWriter(File.Create(path), Encoding.UTF8, leaveOpen: false);
        foreach ((long timestamp, ImportedCandle candle) in candles)
        {
            writer.Write(timestamp);
            writer.Write(candle.Open);
            writer.Write(candle.High);
            writer.Write(candle.Low);
            writer.Write(candle.Close);
            writer.Write(candle.Volume);
            writer.Write((byte)1);
        }
    }

    public static uint ToYmd(long timestampNs)
    {
        long seconds = Math.DivRem(timestampNs, NanosecondsPerSecond, out _);
        DateTimeOffset timestamp = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return checked((uint)(timestamp.Year * 10_000 + timestamp.Month * 100 + timestamp.Day));
    }

    public static string CreateUniqueId(string rootDirectory, string datasetName)
    {
        string stem = new string(datasetName.Trim().ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : '-')
            .ToArray());
        stem = string.Join('-', stem.Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(stem)) stem = "dataset";
        if (stem.Length > 48) stem = stem[..48].TrimEnd('-');

        string candidate = stem;
        int suffix = 2;
        while (Directory.Exists(Path.Combine(rootDirectory, candidate)))
            candidate = $"{stem}-{suffix++}";
        return candidate;
    }

    public static string? NormalizeSha256(string? hash)
    {
        if (string.IsNullOrWhiteSpace(hash)) return null;
        string value = hash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? hash[7..]
            : hash;
        return value.Length == 64 && value.All(Uri.IsHexDigit)
            ? value.ToUpperInvariant()
            : null;
    }

    internal static string GetNqFrontSymbol(long timestampNs)
    {
        long seconds = Math.DivRem(timestampNs, NanosecondsPerSecond, out _);
        DateTimeOffset timestamp = DateTimeOffset.FromUnixTimeSeconds(seconds);
        byte quarter = JsonToBinaryConverter.GetQuarter(timestampNs);
        char monthCode = quarter switch
        {
            1 => 'H',
            2 => 'M',
            3 => 'U',
            4 => 'Z',
            _ => throw new InvalidOperationException("Unsupported futures quarter.")
        };
        int contractYear = quarter == 1 && timestamp.Month == 12
            ? timestamp.Year + 1
            : timestamp.Year;
        return $"NQ{monthCode}{contractYear % 10}";
    }
}

internal readonly record struct ImportedCandle(
    long Open,
    long High,
    long Low,
    long Close,
    uint Volume)
{
    public static ImportedCandle Create(long price, uint size)
        => new(price, price, price, price, size);

    public ImportedCandle Add(long price, uint size)
    {
        ulong volume = (ulong)Volume + size;
        if (volume > uint.MaxValue)
            throw new OverflowException("Aggregated trade volume exceeds UInt32.");
        return new ImportedCandle(
            Open,
            Math.Max(High, price),
            Math.Min(Low, price),
            price,
            (uint)volume);
    }
}
