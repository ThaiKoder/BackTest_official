using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using MarketData.Core.Trades;

namespace DatasetTool;

/// <summary>
/// Executed trades of one source, in time order, stored as parallel arrays (about 23 bytes per trade).
/// Symbols are kept in a table; <see cref="TradePrint.SymbolIndex"/> refers to it.
/// </summary>
public sealed class TradeTape
{
    public static readonly TradeTape Empty = new([], [], [], [], [], []);

    public TradeTape(string[] symbols, long[] timestamps, long[] prices, uint[] sizes, TradeSide[] sides, ushort[] symbolIndexes)
    {
        int count = timestamps.Length;
        if (prices.Length != count || sizes.Length != count || sides.Length != count || symbolIndexes.Length != count)
            throw new ArgumentException("Trade columns must have the same length.");
        Symbols = symbols;
        Timestamps = timestamps;
        Prices = prices;
        Sizes = sizes;
        Sides = sides;
        SymbolIndexes = symbolIndexes;
    }

    public string[] Symbols { get; }
    public long[] Timestamps { get; }
    public long[] Prices { get; }
    public uint[] Sizes { get; }
    public TradeSide[] Sides { get; }
    public ushort[] SymbolIndexes { get; }
    public int Count => Timestamps.Length;

    public TradePrint this[int index] =>
        new(Timestamps[index], Prices[index], Sizes[index], Sides[index], SymbolIndexes[index]);

    /// <summary>First index whose timestamp is at or after <paramref name="timestampNs"/>.</summary>
    public int LowerBound(long timestampNs)
    {
        int low = 0, high = Count;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (Timestamps[middle] < timestampNs) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    /// <summary>Traded volume per symbol, largest first.</summary>
    public IReadOnlyList<(string Symbol, ulong Volume)> SymbolVolumes()
    {
        var volumes = new ulong[Symbols.Length];
        for (int i = 0; i < Count; i++) volumes[SymbolIndexes[i]] += Sizes[i];
        return Symbols.Select((symbol, index) => (symbol, volumes[index]))
            .Where(item => item.Item2 > 0)
            .OrderByDescending(item => item.Item2)
            .ToArray();
    }

    /// <summary>The outright (non-spread) symbol with the largest volume, if any.</summary>
    public string? MostTradedOutright() =>
        SymbolVolumes().Select(item => item.Symbol).FirstOrDefault(symbol => !symbol.Contains('-'));

    /// <summary>Trades of one symbol in [<paramref name="fromNs"/>, <paramref name="toNs"/>), as a new tape.</summary>
    public TradeTape Select(string symbol, long fromNs = long.MinValue, long toNs = long.MaxValue)
    {
        int symbolIndex = Array.FindIndex(Symbols, s => string.Equals(s, symbol, StringComparison.OrdinalIgnoreCase));
        if (symbolIndex < 0) return new([symbol], [], [], [], [], []);
        int start = LowerBound(fromNs);
        int end = toNs == long.MaxValue ? Count : LowerBound(toNs);
        int selected = 0;
        for (int i = start; i < end; i++)
            if (SymbolIndexes[i] == symbolIndex) selected++;
        var result = new TradeTape([Symbols[symbolIndex]], new long[selected], new long[selected], new uint[selected],
            new TradeSide[selected], new ushort[selected]);
        int target = 0;
        for (int i = start; i < end; i++)
        {
            if (SymbolIndexes[i] != symbolIndex) continue;
            result.Timestamps[target] = Timestamps[i];
            result.Prices[target] = Prices[i];
            result.Sizes[target] = Sizes[i];
            result.Sides[target] = Sides[i];
            target++;
        }
        return result;
    }

    /// <summary>Concatenates tapes and keeps the time order; symbol tables are merged by name.</summary>
    public static TradeTape Concat(IEnumerable<TradeTape> tapes)
    {
        var parts = tapes.Where(t => t.Count > 0).ToArray();
        if (parts.Length == 0) return Empty;
        if (parts.Length == 1) return parts[0];
        var symbols = new List<string>();
        int count = parts.Sum(p => p.Count);
        var builder = new Builder(count);
        foreach (var part in parts)
        {
            var map = part.Symbols.Select(symbol =>
            {
                int index = symbols.FindIndex(s => string.Equals(s, symbol, StringComparison.Ordinal));
                if (index < 0)
                {
                    symbols.Add(symbol);
                    index = symbols.Count - 1;
                }
                return (ushort)index;
            }).ToArray();
            for (int i = 0; i < part.Count; i++)
                builder.Add(part.Timestamps[i], part.Prices[i], part.Sizes[i], part.Sides[i], map[part.SymbolIndexes[i]]);
        }
        return builder.Build([.. symbols]);
    }

    /// <summary>Growable columns; <see cref="Build"/> sorts by timestamp (stable) when needed.</summary>
    public sealed class Builder(int capacity = 1024)
    {
        private long[] _timestamps = new long[Math.Max(16, capacity)];
        private long[] _prices = new long[Math.Max(16, capacity)];
        private uint[] _sizes = new uint[Math.Max(16, capacity)];
        private TradeSide[] _sides = new TradeSide[Math.Max(16, capacity)];
        private ushort[] _symbols = new ushort[Math.Max(16, capacity)];
        private bool _sorted = true;

        public int Count { get; private set; }

        public void Add(long timestampNs, long price, uint size, TradeSide side, ushort symbolIndex)
        {
            if (Count == _timestamps.Length)
            {
                int next = checked(_timestamps.Length * 2);
                Array.Resize(ref _timestamps, next);
                Array.Resize(ref _prices, next);
                Array.Resize(ref _sizes, next);
                Array.Resize(ref _sides, next);
                Array.Resize(ref _symbols, next);
            }
            if (Count > 0 && timestampNs < _timestamps[Count - 1]) _sorted = false;
            _timestamps[Count] = timestampNs;
            _prices[Count] = price;
            _sizes[Count] = size;
            _sides[Count] = side;
            _symbols[Count] = symbolIndex;
            Count++;
        }

        public TradeTape Build(string[] symbols)
        {
            int count = Count;
            var order = Enumerable.Range(0, count).ToArray();
            if (!_sorted)
            {
                // Stable: equal timestamps keep their source order.
                var keys = _timestamps[..count];
                order = order.OrderBy(i => keys[i]).ThenBy(i => i).ToArray();
            }
            var tape = new TradeTape(symbols, new long[count], new long[count], new uint[count], new TradeSide[count], new ushort[count]);
            for (int i = 0; i < count; i++)
            {
                int source = order[i];
                tape.Timestamps[i] = _timestamps[source];
                tape.Prices[i] = _prices[source];
                tape.Sizes[i] = _sizes[source];
                tape.Sides[i] = _sides[source];
                tape.SymbolIndexes[i] = _symbols[source];
            }
            return tape;
        }
    }
}

/// <summary>
/// Extracts the executed trades (action <c>T</c>) of native trades, MBO or MBP-10 binary stores into a
/// compact cache (<c>trades/&lt;source&gt;.trades.bin</c> in the dataset directory). The cache is rebuilt
/// when its source changes. A dataset imported from the Databento <c>trades</c> schema is the direct
/// TRADE source; MBO and MBP-10 stores remain supported. For MBO and MBP-10, duplicates are removed with
/// the rule of the CVD processor (same event fingerprint within a window); native trades records are all
/// kept, since identical records in one packet are distinct fills of several resting orders.
/// </summary>
public static class TradeTapeCache
{
    public const string DirectoryName = "trades";
    private const uint Magic = 0x31445254; // TRD1
    private const ushort Version = 1;
    private const int RecordSize = 23;
    private const long DeduplicationWindowNs = 60_000_000_000;

    public static string NqFrontSymbol(long timestampNs) => DatasetImportUtilities.GetNqFrontSymbol(timestampNs);

    public static bool IsSupported(string? sourceSchema) =>
        string.Equals(sourceSchema, "mbo", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(sourceSchema, "mbp-10", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(sourceSchema, TradesDatasetImporter.SourceSchema, StringComparison.OrdinalIgnoreCase);

    private static string SourcePattern(string sourceSchema) => sourceSchema.ToLowerInvariant() switch
    {
        "mbo" => "*.mbo.bin",
        "mbp-10" => "*.mbp-10.bin",
        _ => "*.trades.bin"
    };

    /// <summary>Source stores of a dataset, sorted by name (one file per UTC day for Databento downloads).</summary>
    public static IReadOnlyList<string> SourceFiles(string datasetDirectory, string sourceSchema)
    {
        if (!IsSupported(sourceSchema) || !Directory.Exists(datasetDirectory)) return [];
        return Directory.EnumerateFiles(datasetDirectory, SourcePattern(sourceSchema), SearchOption.TopDirectoryOnly)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>UTC date written in a Databento file name (<c>glbx-mdp3-20261102.mbp-10.bin</c>), if any.</summary>
    public static DateOnly? SourceDate(string path)
    {
        foreach (string part in Path.GetFileName(path).Split('-', '.'))
        {
            if (part.Length == 8 && DateOnly.TryParseExact(part, "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
                return date;
        }
        return null;
    }

    public static string CachePath(string sourcePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(sourcePath))!, DirectoryName,
            Path.GetFileName(sourcePath) + ".trades.bin");

    /// <summary>Loads the cached trades of a source, extracting them first when the cache is missing or stale.</summary>
    public static TradeTape Load(string sourcePath, string sourceSchema, CancellationToken cancellationToken = default,
        Action<int>? progress = null)
    {
        var source = new FileInfo(sourcePath);
        string cache = CachePath(sourcePath);
        if (TryRead(cache, source.Length, source.LastWriteTimeUtc.Ticks) is { } cached)
        {
            progress?.Invoke(100);
            return cached;
        }
        var tape = Extract(sourcePath, sourceSchema, cancellationToken, progress);
        Write(cache, tape, source.Length, source.LastWriteTimeUtc.Ticks);
        return tape;
    }

    public static bool IsCached(string sourcePath)
    {
        var source = new FileInfo(sourcePath);
        string cache = CachePath(sourcePath);
        if (!File.Exists(cache) || !source.Exists) return false;
        using var stream = File.OpenRead(cache);
        using var reader = new BinaryReader(stream);
        return stream.Length >= 32 && reader.ReadUInt32() == Magic && reader.ReadUInt16() == Version &&
               reader.ReadUInt16() == 0 && reader.ReadInt64() >= 0 && reader.ReadInt64() == source.Length &&
               reader.ReadInt64() == source.LastWriteTimeUtc.Ticks;
    }

    /// <summary>Reads the trades of a trades, MBO or MBP-10 binary store without writing a cache.</summary>
    public static TradeTape Extract(string sourcePath, string sourceSchema, CancellationToken cancellationToken = default,
        Action<int>? progress = null)
    {
        if (!IsSupported(sourceSchema))
            throw new ArgumentException("Trades are available from trades, MBO or MBP-10 stores only.", nameof(sourceSchema));
        bool mbo = sourceSchema.Equals("mbo", StringComparison.OrdinalIgnoreCase);
        bool mbp10 = sourceSchema.Equals("mbp-10", StringComparison.OrdinalIgnoreCase);
        int recordSize = mbo ? MboBinaryFormat.RecordSize
            : mbp10 ? Mbp10BinaryFormat.RecordSize : TradesBinaryFormat.RecordSize;
        int headerSize = mbo ? MboBinaryFormat.HeaderSize
            : mbp10 ? Mbp10BinaryFormat.HeaderSize : TradesBinaryFormat.HeaderSize;
        // Field offsets of the packed records written by MboBinaryWriter, Mbp10BinaryWriter and
        // TradesBinaryWriter (a trades record is the first 49 bytes of an MBP-10 record).
        int priceOffset = mbo ? 25 : 26;
        int sizeOffset = mbo ? 33 : 34;
        int sequenceOffset = mbo ? 51 : 43;
        int symbolOffset = mbo ? 55 : 47;
        string[] symbols;
        long count;
        // The readers validate the header, the record count against the file length and the symbol table.
        if (mbo)
        {
            using var reader = new MboBinaryReader(sourcePath);
            count = reader.Count;
        }
        else if (mbp10)
        {
            using var reader = new Mbp10BinaryReader(sourcePath);
            count = reader.Count;
        }
        else
        {
            using var reader = new TradesBinaryReader(sourcePath);
            count = reader.Count;
        }
        string fullPath = Path.GetFullPath(sourcePath);
        string symbolsPath = mbo ? MboBinaryFormat.GetSymbolsPath(fullPath)
            : mbp10 ? Mbp10BinaryFormat.GetSymbolsPath(fullPath) : TradesBinaryFormat.GetSymbolsPath(fullPath);
        symbols = JsonSerializer.Deserialize<string[]>(File.ReadAllText(symbolsPath)) ?? [];

        var builder = new TradeTape.Builder();
        var recent = new HashSet<(long, ushort, uint, byte, uint, uint, long)>();
        var window = new Queue<(long Timestamp, (long, ushort, uint, byte, uint, uint, long) Key)>();
        const int recordsPerChunk = 8192;
        var buffer = new byte[recordsPerChunk * recordSize];
        using var stream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20,
            FileOptions.SequentialScan);
        stream.Position = headerSize;
        long processed = 0;
        int lastPercent = -1;
        while (processed < count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int records = (int)Math.Min(recordsPerChunk, count - processed);
            stream.ReadExactly(buffer, 0, records * recordSize);
            for (int r = 0; r < records; r++)
            {
                var record = buffer.AsSpan(r * recordSize, recordSize);
                if (record[23] != (byte)'T') continue;
                long timestamp = BinaryPrimitives.ReadInt64LittleEndian(record[8..]);
                ushort publisher = BinaryPrimitives.ReadUInt16LittleEndian(record[17..]);
                uint instrument = BinaryPrimitives.ReadUInt32LittleEndian(record[19..]);
                byte side = record[24];
                long price = BinaryPrimitives.ReadInt64LittleEndian(record[priceOffset..]);
                uint size = BinaryPrimitives.ReadUInt32LittleEndian(record[sizeOffset..]);
                uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(record[sequenceOffset..]);
                ushort symbol = BinaryPrimitives.ReadUInt16LittleEndian(record[symbolOffset..]);
                if (symbol >= symbols.Length)
                    throw new InvalidDataException("A trade references an unknown symbol.");

                if (mbo || mbp10)
                {
                    long cutoff = timestamp - DeduplicationWindowNs;
                    while (window.TryPeek(out var oldest) && oldest.Timestamp < cutoff)
                        recent.Remove(window.Dequeue().Key);
                    var key = (timestamp, publisher, instrument, side, size, sequence, price);
                    if (!recent.Add(key)) continue;
                    window.Enqueue((timestamp, key));
                }

                builder.Add(timestamp, price, size, TradePrint.SideFromDatabento((char)side), symbol);
            }
            processed += records;
            int percent = count == 0 ? 100 : (int)(processed * 100 / count);
            if (percent != lastPercent)
            {
                lastPercent = percent;
                progress?.Invoke(percent);
            }
        }
        if (lastPercent != 100) progress?.Invoke(100);
        return builder.Build(symbols);
    }

    internal static void Write(string path, TradeTape tape, long sourceLength, long sourceTicks)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Magic);
                writer.Write(Version);
                writer.Write((ushort)0);
                writer.Write((long)tape.Count);
                writer.Write(sourceLength);
                writer.Write(sourceTicks);
                writer.Write(tape.Symbols.Length);
                foreach (string symbol in tape.Symbols) writer.Write(symbol);
                for (int i = 0; i < tape.Count; i++)
                {
                    writer.Write(tape.Timestamps[i]);
                    writer.Write(tape.Prices[i]);
                    writer.Write(tape.Sizes[i]);
                    writer.Write((byte)tape.Sides[i]);
                    writer.Write(tape.SymbolIndexes[i]);
                }
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static TradeTape? TryRead(string path, long sourceLength, long sourceTicks)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != Magic || reader.ReadUInt16() != Version || reader.ReadUInt16() != 0) return null;
            long count = reader.ReadInt64();
            if (reader.ReadInt64() != sourceLength || reader.ReadInt64() != sourceTicks) return null;
            int symbolCount = reader.ReadInt32();
            if (count < 0 || count > int.MaxValue || symbolCount < 0 || symbolCount > ushort.MaxValue) return null;
            var symbols = new string[symbolCount];
            for (int i = 0; i < symbolCount; i++) symbols[i] = reader.ReadString();
            if (stream.Length - stream.Position != count * RecordSize) return null;
            int n = (int)count;
            var tape = new TradeTape(symbols, new long[n], new long[n], new uint[n], new TradeSide[n], new ushort[n]);
            var buffer = new byte[RecordSize * 8192];
            int index = 0;
            while (index < n)
            {
                int records = Math.Min(8192, n - index);
                stream.ReadExactly(buffer, 0, records * RecordSize);
                for (int r = 0; r < records; r++, index++)
                {
                    var record = buffer.AsSpan(r * RecordSize, RecordSize);
                    tape.Timestamps[index] = BinaryPrimitives.ReadInt64LittleEndian(record);
                    tape.Prices[index] = BinaryPrimitives.ReadInt64LittleEndian(record[8..]);
                    tape.Sizes[index] = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);
                    tape.Sides[index] = (TradeSide)record[20];
                    tape.SymbolIndexes[index] = BinaryPrimitives.ReadUInt16LittleEndian(record[21..]);
                }
            }
            return tape;
        }
        catch (Exception exception) when (exception is IOException or EndOfStreamException)
        {
            return null;
        }
    }
}
