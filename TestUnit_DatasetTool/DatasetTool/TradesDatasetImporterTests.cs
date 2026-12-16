using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;
using MarketData.Core.Trades;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DatasetToolTest.DatasetTool;

public sealed class TradesDatasetImporterTests
{
    private const long Second = MarketDataFormat.NanosecondsPerSecond;
    private static readonly UTF8Encoding Utf8 = new(false);

    internal readonly record struct SourceTrade(
        long TsNs, char Side, string Symbol, long Price, uint Size, uint Sequence);

    [Fact]
    public void Import_Keeps_Every_Trade_Byte_For_Byte_And_Builds_One_Candle_File_Per_Day()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("trades");
        var trades = WriteDays(source, new DateOnly(2026, 11, 2), days: 3, tradesPerDay: 40);

        JsonDatasetImportResult result = TradesDatasetImporter.ImportDirectory(
            source, data.PathFor("datasets"), "NQ trades");

        LocalDatasetManifest manifest = result.Manifest;
        Assert.Equal("trades", manifest.SourceSchema);
        Assert.Equal("1s", manifest.BaseIntervalSlug);
        Assert.Equal(3, manifest.SourceFileCount);
        Assert.Equal(20261102u, manifest.StartYmd);
        Assert.Equal(20261104u, manifest.EndYmd);
        Assert.Equal(trades.Count, manifest.TradesEventCount);
        Assert.Equal(49, manifest.TradesRecordSize);
        Assert.Equal("first-traded-symbol", manifest.ContractSelection);
        Assert.Equal("NQZ6", manifest.PrimarySymbol);
        Assert.False(manifest.IsPartial);

        // Every source line is read back with all its fields, in source order, across the three stores.
        Assert.Equal(3, result.TradesBinaryFilePaths.Count);
        var read = new List<TradesEvent>();
        foreach (string path in result.TradesBinaryFilePaths)
        {
            using var reader = new TradesBinaryReader(path);
            for (long i = 0; i < reader.Count; i++) read.Add(reader.Read(i));
        }
        Assert.Equal(trades.Count, read.Count);
        for (int i = 0; i < trades.Count; i++)
        {
            SourceTrade expected = trades[i];
            TradesEvent actual = read[i];
            Assert.Equal(expected.TsNs, actual.TsEventNs);
            Assert.Equal(expected.TsNs + 7, actual.TsRecvNs);
            Assert.Equal('T', actual.Action);
            Assert.Equal(expected.Side, actual.Side);
            Assert.Equal(expected.Price, actual.Price);
            Assert.Equal(expected.Size, actual.Size);
            Assert.Equal(expected.Sequence, actual.Sequence);
            Assert.Equal(expected.Symbol, actual.Symbol);
            Assert.Equal((ushort)1, actual.PublisherId);
            Assert.Equal(261401u, actual.InstrumentId);
            Assert.Equal(1234, actual.TsInDelta);
        }

        // One candle file per day, indexed in order, whose OHLCV is recomputed from the trades.
        Assert.Equal(
            new[]
            {
                "glbx-mdp3-20261102-20261102.ohlcv-1s.bin",
                "glbx-mdp3-20261103-20261103.ohlcv-1s.bin",
                "glbx-mdp3-20261104-20261104.ohlcv-1s.bin"
            },
            result.BinaryFilePaths.Select(Path.GetFileName));
        Assert.Equal(
            new (uint, uint)[] { (20261102, 20261102), (20261103, 20261103), (20261104, 20261104) },
            ReadIndex(Path.Combine(result.DatasetDirectory, "_index.bin")));
        var candles = result.BinaryFilePaths.SelectMany(ReadCandles).ToArray();
        Assert.Equal(ExpectedCandles(trades, "NQZ6"), candles);
        Assert.Equal(manifest.CandleCount, candles.Length);

        LocalDatasetInfo listed = Assert.Single(LocalDatasetCatalog.List(data.PathFor("datasets")));
        Assert.Equal(result.TradesBinaryFilePaths, listed.TradesBinaryFilePaths);
        Assert.Empty(Directory.EnumerateDirectories(data.PathFor("datasets"), ".*"));
    }

    [Fact]
    public void Raw_Nanounit_And_Pretty_Decimal_Prices_Give_The_Same_Fixed_Point_Value()
    {
        long price = 28_587_750_000_000;
        TradesEvent raw = TradesDatasetImporter.ParseEvent(Line(new SourceTrade(1, 'B', "NQZ6", price, 1, 1)));
        TradesEvent pretty = TradesDatasetImporter.ParseEvent(
            Line(new SourceTrade(1, 'B', "NQZ6", price, 1, 1), pretty: true));

        Assert.Equal(price, raw.Price);
        Assert.Equal(raw, pretty);
        Assert.Equal(28_587.75, new TradePrint(raw.TsEventNs, raw.Price, raw.Size, TradeSide.Buy).PriceValue);
    }

    [Fact]
    public void Official_Databento_Trades_Record_Uses_The_Supported_Wire_Format()
    {
        const string officialFile =
            @"D:\main\Documents\Dev\Data\trade\Nouveau dossier\glbx-mdp3-20261102.trades.json";
        if (!File.Exists(officialFile)) return;

        using var stream = new FileStream(officialFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        for (int i = 0; i < 1_000 && reader.ReadLine() is { } line; i++)
        {
            TradesEvent value = TradesDatasetImporter.ParseEvent(line);
            Assert.Equal('T', value.Action);
            Assert.Contains(value.Side, "ABN");
            Assert.InRange(value.Price / (double)MarketDataFormat.FixedPointScale, 1_000, 100_000);
            Assert.True(value.Size > 0);
            Assert.StartsWith("NQ", value.Symbol);
        }
    }

    [Fact]
    public void Nq_Metadata_Selects_The_Front_Contract_For_Candles_But_Keeps_Every_Trade()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("nq");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "metadata.json"),
            "{\"query\":{\"schema\":\"trades\",\"symbols\":[\"NQ.FUT\"]}}", Utf8);
        long day = Timestamp(new DateOnly(2026, 11, 10));
        var trades = new[]
        {
            new SourceTrade(day + 1 * Second, 'B', "NQZ6-NQH7", 300_000_000_000, 5, 1),
            new SourceTrade(day + 2 * Second, 'A', "NQH7", 28_900_000_000_000, 2, 2),
            new SourceTrade(day + 3 * Second, 'B', "NQZ6", 28_600_000_000_000, 3, 3),
            new SourceTrade(day + 3 * Second + 5, 'A', "NQZ6", 28_601_000_000_000, 1, 4)
        };
        File.WriteAllLines(Path.Combine(source, "glbx-mdp3-20261110.trades.json"), trades.Select(t => Line(t)), Utf8);

        JsonDatasetImportResult result = TradesDatasetImporter.ImportDirectory(
            source, data.PathFor("datasets"), "NQ");

        Assert.Equal("nq-quarterly-front-contract", result.Manifest.ContractSelection);
        Assert.Equal(4, result.Manifest.TradesEventCount);
        var candle = Assert.Single(ReadCandles(result.BinaryFilePaths[0]));
        Assert.Equal((day + 3 * Second, 28_600_000_000_000L, 28_601_000_000_000L, 28_600_000_000_000L,
            28_601_000_000_000L, 4u, (byte)1), candle);
    }

    [Fact]
    public void Manifest_Verifies_Sizes_And_Hashes_And_Ignores_Incomplete_Or_Missing_Days()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("partial");
        var trades = WriteDays(source, new DateOnly(2026, 11, 2), days: 2, tradesPerDay: 5);
        string complete = Path.Combine(source, "glbx-mdp3-20261102.trades.json");
        string downloading = Path.Combine(source, "glbx-mdp3-20261103.trades.json");
        WriteManifest(source,
            Entry(complete),
            ("glbx-mdp3-20261103.trades.json", new FileInfo(downloading).Length + 10, Sha(downloading)),
            ("glbx-mdp3-20261104.trades.json", 100, new string('A', 64)),
            ("condition.json", 10, new string('B', 64)));
        File.WriteAllText(Path.Combine(source, "condition.json"),
            "[{\"date\":\"2026-11-02\",\"condition\":\"available\"}," +
            "{\"date\":\"2026-11-03\",\"condition\":\"degraded\"}]", Utf8);

        TradesSourceAnalysis analysis = TradesDatasetImporter.AnalyzeSource(source);
        Assert.Equal(3, analysis.ExpectedFileCount);
        Assert.Equal([complete], analysis.ImportableFilePaths);
        Assert.Equal(["glbx-mdp3-20261103.trades.json"], analysis.IncompleteFileNames);
        Assert.Equal(["glbx-mdp3-20261104.trades.json"], analysis.MissingFileNames);
        Assert.Contains(analysis.Warnings, w => w.Contains("2026-11-03") && w.Contains("condition.json"));

        JsonDatasetImportResult result = TradesDatasetImporter.ImportDirectory(
            source, data.PathFor("datasets"), "partial");
        Assert.True(result.Manifest.IsPartial);
        Assert.Equal(
            ["glbx-mdp3-20261103.trades.json", "glbx-mdp3-20261104.trades.json"],
            result.Manifest.IncompleteSourceFiles);
        Assert.Equal(5, result.Manifest.TradesEventCount);
        Assert.Equal(ExpectedCandles(trades.Take(5).ToList(), "NQZ6"), ReadCandles(Assert.Single(result.BinaryFilePaths)));
    }

    [Fact]
    public void A_Hash_Mismatch_Rejects_The_Import_Without_Leaving_A_Dataset()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("tampered");
        WriteDays(source, new DateOnly(2026, 11, 2), days: 2, tradesPerDay: 5);
        string first = Path.Combine(source, "glbx-mdp3-20261102.trades.json");
        string second = Path.Combine(source, "glbx-mdp3-20261103.trades.json");
        WriteManifest(source, Entry(first), (Path.GetFileName(second), new FileInfo(second).Length, new string('C', 64)));

        var error = Assert.Throws<InvalidDataException>(() =>
            TradesDatasetImporter.ImportDirectory(source, data.PathFor("datasets"), "tampered"));

        Assert.Contains("SHA-256", error.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(data.PathFor("datasets")));
    }

    [Fact]
    public void An_Invalid_Line_Reports_File_And_Line_And_Leaves_No_Dataset()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("broken");
        WriteDays(source, new DateOnly(2026, 11, 2), days: 1, tradesPerDay: 3);
        string file = Path.Combine(source, "glbx-mdp3-20261102.trades.json");
        File.AppendAllText(file, "{\"ts_recv\":\"1\",\"hd\":{}}\n", Utf8);

        var error = Assert.Throws<InvalidDataException>(() =>
            TradesDatasetImporter.ImportDirectory(source, data.PathFor("datasets"), "broken"));

        Assert.Contains("line 4", error.Message);
        Assert.Contains("glbx-mdp3-20261102.trades.json", error.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(data.PathFor("datasets")));
    }

    [Fact]
    public void Overlapping_Day_Files_Are_Rejected()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("overlap");
        Directory.CreateDirectory(source);
        long day = Timestamp(new DateOnly(2026, 11, 2));
        File.WriteAllLines(Path.Combine(source, "a.trades.json"),
            [Line(new SourceTrade(day + 10 * Second, 'B', "NQZ6", 1_000_000_000, 1, 1))], Utf8);
        File.WriteAllLines(Path.Combine(source, "b.trades.json"),
            [Line(new SourceTrade(day + 5 * Second, 'B', "NQZ6", 1_000_000_000, 1, 2))], Utf8);

        var error = Assert.Throws<InvalidDataException>(() =>
            TradesDatasetImporter.ImportDirectory(source, data.PathFor("datasets"), "overlap"));
        Assert.Contains("overlaps", error.Message);
    }

    [Fact]
    public void Metadata_Of_Another_Schema_Is_Rejected()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("wrong-schema");
        WriteDays(source, new DateOnly(2026, 11, 2), days: 1, tradesPerDay: 1);
        File.WriteAllText(Path.Combine(source, "metadata.json"), "{\"query\":{\"schema\":\"mbp-10\"}}", Utf8);

        var error = Assert.Throws<InvalidDataException>(() => TradesDatasetImporter.AnalyzeSource(source));
        Assert.Contains("trades", error.Message);
    }

    [Fact]
    public void Source_Detection_Accepts_Trades_And_Refuses_Mixed_Schemas()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("detect");
        WriteDays(source, new DateOnly(2026, 11, 2), days: 1, tradesPerDay: 1);

        Assert.True(LocalMarketDataImporter.TryDetectSource(source, out var kind, out var interval));
        Assert.Equal(MarketDataSourceKind.TradesJson, kind);
        Assert.Equal(CandleIntervalSpec.Create(1), interval);

        JsonDatasetImportResult result = LocalMarketDataImporter.ImportDirectory(
            source, data.PathFor("datasets"), "detected", CandleIntervalSpec.Create(60));
        Assert.Equal("trades", result.Manifest.SourceSchema);

        File.WriteAllText(Path.Combine(source, "x.mbp-10.json"), "{}", Utf8);
        Assert.False(LocalMarketDataImporter.TryDetectSource(source, out _, out _));
    }

    [Fact]
    public void Corrupt_Or_Truncated_Trades_Stores_Are_Refused()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("corrupt");
        WriteDays(source, new DateOnly(2026, 11, 2), days: 1, tradesPerDay: 4);
        string store = Assert.Single(TradesDatasetImporter.ImportDirectory(
            source, data.PathFor("datasets"), "corrupt").TradesBinaryFilePaths);
        byte[] original = File.ReadAllBytes(store);
        Assert.Equal(16 + 4 * 49, original.Length);

        File.WriteAllBytes(store, original[..^1]);
        Assert.Throws<InvalidDataException>(() => new TradesBinaryReader(store));

        byte[] badMagic = (byte[])original.Clone();
        badMagic[0] ^= 0xFF;
        File.WriteAllBytes(store, badMagic);
        Assert.Throws<InvalidDataException>(() => new TradesBinaryReader(store));

        File.WriteAllBytes(store, original);
        string symbols = Path.ChangeExtension(store, null) + ".symbols.json";
        File.Move(symbols, symbols + ".bak");
        Assert.Throws<InvalidDataException>(() => new TradesBinaryReader(store));
        File.Move(symbols + ".bak", symbols);

        using var reader = new TradesBinaryReader(store);
        Assert.Equal(4, reader.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Read(4));
    }

    [Fact]
    public void Trade_Tape_Reads_Each_Day_Store_And_Rebuilds_Its_Cache_When_The_Store_Changes()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("tape");
        var trades = WriteDays(source, new DateOnly(2026, 11, 2), days: 2, tradesPerDay: 6);
        string dataset = TradesDatasetImporter.ImportDirectory(source, data.PathFor("datasets"), "tape").DatasetDirectory;

        Assert.True(TradeTapeCache.IsSupported("trades"));
        var files = TradeTapeCache.SourceFiles(dataset, "trades");
        Assert.Equal(2, files.Count);
        Assert.Equal(new DateOnly(2026, 11, 2), TradeTapeCache.SourceDate(files[0]));
        Assert.Equal(new DateOnly(2026, 11, 3), TradeTapeCache.SourceDate(files[1]));

        var tapes = files.Select(path => TradeTapeCache.Load(path, "trades")).ToArray();
        TradeTape all = TradeTape.Concat(tapes);
        Assert.Equal(trades.Count, all.Count);
        for (int i = 0; i < trades.Count; i++)
        {
            Assert.Equal(trades[i].TsNs, all.Timestamps[i]);
            Assert.Equal(trades[i].Price, all.Prices[i]);
            Assert.Equal(trades[i].Size, all.Sizes[i]);
            Assert.Equal(TradePrint.SideFromDatabento(trades[i].Side), all.Sides[i]);
            Assert.Equal(trades[i].Symbol, all.Symbols[all.SymbolIndexes[i]]);
        }
        Assert.All(files, path => Assert.True(TradeTapeCache.IsCached(path)));
        // The cache is a separate folder: it is never taken for a source store.
        Assert.Equal(files, TradeTapeCache.SourceFiles(dataset, "trades"));

        // Replacing a day store invalidates its cache: the new content is read, not the stale cache.
        string replacementSource = data.PathFor("replacement");
        var replacement = WriteDays(replacementSource, new DateOnly(2026, 11, 2), days: 1, tradesPerDay: 2);
        string newStore = Assert.Single(TradesDatasetImporter.ImportDirectory(
            replacementSource, data.PathFor("datasets"), "replacement").TradesBinaryFilePaths);
        File.Copy(newStore, files[0], overwrite: true);
        File.Copy(Path.ChangeExtension(newStore, null) + ".symbols.json",
            Path.ChangeExtension(files[0], null) + ".symbols.json", overwrite: true);
        File.SetLastWriteTimeUtc(files[0], DateTime.UtcNow.AddMinutes(1));

        Assert.False(TradeTapeCache.IsCached(files[0]));
        TradeTape reloaded = TradeTapeCache.Load(files[0], "trades");
        Assert.Equal(replacement.Select(t => t.TsNs), reloaded.Timestamps);
        Assert.Equal(6, TradeTapeCache.Load(files[1], "trades").Count);
    }

    // ----- Helpers ------------------------------------------------------------------------------

    /// <summary>
    /// Writes one <c>glbx-mdp3-YYYYMMDD.trades.json</c> file per day; trades are one per second
    /// (sometimes two in the same second) with varied prices, sides and a second contract.
    /// </summary>
    internal static List<SourceTrade> WriteDays(string directory, DateOnly firstDay, int days, int tradesPerDay)
    {
        Directory.CreateDirectory(directory);
        var all = new List<SourceTrade>();
        uint sequence = 1;
        for (int d = 0; d < days; d++)
        {
            DateOnly day = firstDay.AddDays(d);
            long start = Timestamp(day) + 3_600 * Second;
            var lines = new List<string>(tradesPerDay);
            for (int i = 0; i < tradesPerDay; i++)
            {
                // Every fifth trade shares the second of the previous one, to exercise aggregation.
                long ts = start + (i - (i + 1) / 5) * Second + (i % 5 == 4 ? 500_000_000 : 0) + d;
                string symbol = i % 7 == 6 ? "NQH7" : "NQZ6";
                long price = (28_000_000 + (long)((i * 37 + d * 11) % 400) * 250) * 1_000_000;
                char side = (i % 3) switch { 0 => 'B', 1 => 'A', _ => 'N' };
                var trade = new SourceTrade(ts, side, symbol, price, (uint)(1 + i % 9), sequence++);
                all.Add(trade);
                lines.Add(Line(trade, pretty: i % 2 == 0));
            }
            File.WriteAllLines(
                Path.Combine(directory, $"glbx-mdp3-{day:yyyyMMdd}.trades.json"), lines, Utf8);
        }
        return all;
    }

    internal static string Line(SourceTrade trade, bool pretty = false)
    {
        string price = pretty
            ? (trade.Price / 1_000_000_000m).ToString("0.000000000", CultureInfo.InvariantCulture)
            : trade.Price.ToString(CultureInfo.InvariantCulture);
        return $"{{\"ts_recv\":\"{trade.TsNs + 7}\",\"hd\":{{\"ts_event\":\"{trade.TsNs}\",\"rtype\":0," +
               "\"publisher_id\":1,\"instrument_id\":261401}," +
               $"\"action\":\"T\",\"side\":\"{trade.Side}\",\"depth\":0,\"price\":\"{price}\"," +
               $"\"size\":{trade.Size},\"flags\":0,\"ts_in_delta\":1234,\"sequence\":{trade.Sequence}," +
               $"\"symbol\":\"{trade.Symbol}\"}}";
    }

    internal static long Timestamp(DateOnly day)
        => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds() * Second;

    /// <summary>1-second OHLCV of one symbol, computed independently of the importer.</summary>
    internal static (long Ts, long O, long H, long L, long C, uint V, byte Sym)[] ExpectedCandles(
        IReadOnlyList<SourceTrade> trades, string symbol)
        => trades.Where(t => t.Symbol == symbol)
            .GroupBy(t => t.TsNs / Second * Second)
            .OrderBy(g => g.Key)
            .Select(g => (g.Key, g.First().Price, g.Max(t => t.Price), g.Min(t => t.Price), g.Last().Price,
                (uint)g.Sum(t => t.Size), (byte)1))
            .ToArray();

    internal static (long Ts, long O, long H, long L, long C, uint V, byte Sym)[] ReadCandles(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert.Equal(0, bytes.Length % MarketDataFormat.CandleRecordSize);
        using var reader = new BinaryReader(new MemoryStream(bytes));
        var result = new List<(long, long, long, long, long, uint, byte)>();
        while (reader.BaseStream.Position < bytes.Length)
        {
            result.Add((reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64(),
                reader.ReadInt64(), reader.ReadUInt32(), reader.ReadByte()));
        }
        return [.. result];
    }

    private static (uint, uint)[] ReadIndex(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        var result = new List<(uint, uint)>();
        while (reader.BaseStream.Position < reader.BaseStream.Length)
            result.Add((reader.ReadUInt32(), reader.ReadUInt32()));
        return [.. result];
    }

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static (string, long, string) Entry(string path)
        => (Path.GetFileName(path), new FileInfo(path).Length, Sha(path));

    private static void WriteManifest(string directory, params (string Name, long Size, string Sha)[] entries)
        => File.WriteAllText(
            Path.Combine(directory, "manifest.json"),
            JsonSerializer.Serialize(new
            {
                files = entries.Select(e => new { filename = e.Name, size = e.Size, hash = $"sha256:{e.Sha.ToLowerInvariant()}" })
            }),
            Utf8);
}
