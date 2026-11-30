using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DatasetToolTest.DatasetTool;

public sealed class Mbp10DatasetImporterTests
{
    [Fact]
    public void OfficialStyleImport_Uses_Only_ManifestComplete_Files_And_Preserves_Depth()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("official-mbp");
        Directory.CreateDirectory(source);
        File.WriteAllText(
            Path.Combine(source, "metadata.json"),
            "{\"query\":{\"schema\":\"mbp-10\",\"symbols\":[\"NQ.FUT\"]}}",
            new UTF8Encoding(false));

        string completeName = "glbx-mdp3-20261029.mbp-10.json";
        string incompleteName = "glbx-mdp3-20261030.mbp-10.json";
        string missingName = "glbx-mdp3-20261101.mbp-10.json";
        string completePath = Path.Combine(source, completeName);
        File.WriteAllLines(
            completePath,
        [
            Line("2026-10-29T00:00:00.000000001Z", "A", "NQZ6", "29675.500000000", 1, 1),
            Line("2026-10-29T00:00:01.000000001Z", "T", "NQZ6", "29675.000000000", 2, 2),
            Line("2026-10-29T00:00:01.200000001Z", "T", "NQZ6", "29676.250000000", 3, 3)
        ], new UTF8Encoding(false));
        string incompletePath = Path.Combine(source, incompleteName);
        File.WriteAllText(incompletePath, "{\"download\":\"in progress\"}", new UTF8Encoding(false));
        WriteManifest(
            source,
        [
            CreateManifestEntry(completeName, completePath),
            new ManifestEntry(incompleteName, new FileInfo(incompletePath).Length + 100, Hash(incompletePath)),
            new ManifestEntry(missingName, 1_000, new string('A', 64))
        ]);

        Mbp10SourceAnalysis analysis = Mbp10DatasetImporter.AnalyzeSource(source);

        Assert.Equal(3, analysis.ExpectedFileCount);
        Assert.Equal(completePath, Assert.Single(analysis.ImportableFilePaths));
        Assert.Equal(incompleteName, Assert.Single(analysis.IncompleteFileNames));
        Assert.Equal(missingName, Assert.Single(analysis.MissingFileNames));
        Assert.True(analysis.UsesNqFrontContract);

        var progressValues = new List<MarketDataImportProgress>();
        JsonDatasetImportResult result = Mbp10DatasetImporter.ImportDirectory(
            source,
            data.PathFor("datasets"),
            "NQ official depth",
            progress: new InlineProgress<MarketDataImportProgress>(progressValues.Add));

        Assert.Equal("mbp-10", result.Manifest.SourceSchema);
        Assert.True(result.Manifest.IsPartial);
        Assert.Equal(3, result.Manifest.Mbp10EventCount);
        Assert.Equal(1, result.Manifest.CandleCount);
        Assert.Equal(2, result.Manifest.IncompleteSourceFiles!.Length);
        string binaryPath = Assert.Single(result.Mbp10BinaryFilePaths);
        using var reader = new Mbp10BinaryReader(binaryPath);
        Assert.Equal(3, reader.Count);
        Mbp10Event first = reader.Read(0);
        Assert.Equal(1_793_232_000_000_000_001L, first.TsRecvNs);
        Assert.Equal("NQZ6", first.Symbol);
        Assert.Equal(10, first.Levels.Count);
        Assert.Equal(29_672_750_000_000L, first.Levels[0].BidPrice);
        Assert.Equal(29_675_000_000_000L, first.Levels[0].AskPrice);
        Assert.Equal(1U, first.Levels[0].BidSize);
        Assert.Equal(3U, first.Levels[0].AskCount);
        Assert.Null(first.Levels[9].BidPrice);
        Assert.Null(first.Levels[9].AskPrice);
        Assert.Equal(100, progressValues[^1].Percent);
    }

    [Fact]
    public void Import_Rejects_A_Manifest_Hash_Mismatch_Atomically()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("bad-hash");
        string datasets = data.PathFor("datasets");
        Directory.CreateDirectory(source);
        string name = "glbx-mdp3-20261029.mbp-10.json";
        string path = Path.Combine(source, name);
        File.WriteAllText(
            path,
            Line("2026-10-29T00:00:01Z", "T", "NQZ6", "29675.000000000", 2, 1),
            new UTF8Encoding(false));
        WriteManifest(
            source,
            [new ManifestEntry(name, new FileInfo(path).Length, new string('0', 64))]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
            Mbp10DatasetImporter.ImportDirectory(source, datasets, "bad hash"));

        Assert.Contains("SHA-256", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.EnumerateDirectories(datasets));
    }

    [Fact]
    public void SourceDetection_Accepts_Mbp10_Without_Companion_Files()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("standalone");
        Directory.CreateDirectory(source);
        File.WriteAllText(
            Path.Combine(source, "sample.mbp-10.json"),
            Line("2026-10-29T00:00:01Z", "T", "NQZ6", "1.000000000", 1, 1));

        Assert.True(LocalMarketDataImporter.TryDetectSource(
            source,
            out MarketDataSourceKind kind,
            out CandleIntervalSpec interval));
        Assert.Equal(MarketDataSourceKind.Mbp10Json, kind);
        Assert.Equal(CandleIntervalSpec.Create(1), interval);
        Assert.Single(Mbp10DatasetImporter.AnalyzeSource(source).ImportableFilePaths);
    }

    [Fact]
    public void Official_Databento_Directory_Is_Analyzed_Without_Reading_Large_Json_Files()
    {
        const string officialDirectory = @"D:\main\Documents\Dev\Data\ftp\ftp";
        if (!Directory.Exists(officialDirectory)) return;

        Mbp10SourceAnalysis analysis = Mbp10DatasetImporter.AnalyzeSource(officialDirectory);

        Assert.Equal(27, analysis.ExpectedFileCount);
        Assert.NotEmpty(analysis.ImportableFilePaths);
        Assert.True(analysis.UsesNqFrontContract);
    }

    [Fact]
    public void Official_Databento_Record_Uses_The_Supported_Wire_Format()
    {
        const string officialFile =
            @"D:\main\Documents\Dev\Data\ftp\ftp\glbx-mdp3-20261101.mbp-10.json";
        if (!File.Exists(officialFile)) return;

        using var stream = new FileStream(
            officialFile,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        Mbp10Event value = Mbp10DatasetImporter.ParseEvent(reader.ReadLine()!);

        Assert.Equal((byte)10, value.RType);
        Assert.Equal(10, value.Levels.Count);
        Assert.NotEmpty(value.Symbol);
        Assert.Contains(
            value.Levels,
            level => level.BidPrice.HasValue || level.AskPrice.HasValue);
    }

    [Theory]
    [InlineData(1, 8_000_000_000L, 1, 2_048)]
    [InlineData(12, 8_000_000_000L, 11, 11_264)]
    [InlineData(64, 256_000_000L, 1, 2_048)]
    [InlineData(64, 8_000_000_000L, 16, 16_384)]
    public void AutomaticTuning_Adapts_To_Cpu_And_Available_Memory(
        int processors,
        long availableMemory,
        int expectedWorkers,
        int expectedBatchSize)
    {
        Mbp10ImportTuning tuning = Mbp10DatasetImporter.GetAutomaticTuning(
            processors,
            availableMemory);

        Assert.Equal(expectedWorkers, tuning.MaxDegreeOfParallelism);
        Assert.Equal(expectedBatchSize, tuning.BatchSize);
    }

    private static string Line(
        string timestamp,
        string action,
        string symbol,
        string price,
        uint size,
        uint sequence)
    {
        string[] levels = Enumerable.Range(0, 10)
            .Select(index => index == 0
                ? "{\"bid_px\":\"29672.750000000\",\"ask_px\":\"29675.000000000\",\"bid_sz\":1,\"ask_sz\":3,\"bid_ct\":1,\"ask_ct\":3}"
                : "{\"bid_px\":null,\"ask_px\":null,\"bid_sz\":0,\"ask_sz\":0,\"bid_ct\":0,\"ask_ct\":0}")
            .ToArray();
        return
            $"{{\"ts_recv\":\"{timestamp}\",\"hd\":{{\"ts_event\":\"{timestamp}\",\"rtype\":10," +
            $"\"publisher_id\":1,\"instrument_id\":261401}},\"action\":\"{action}\",\"side\":\"N\"," +
            $"\"depth\":0,\"price\":\"{price}\",\"size\":{size},\"flags\":168,\"ts_in_delta\":0," +
            $"\"sequence\":{sequence},\"levels\":[{string.Join(',', levels)}],\"symbol\":\"{symbol}\"}}";
    }

    private static ManifestEntry CreateManifestEntry(string name, string path)
        => new(name, new FileInfo(path).Length, Hash(path));

    private static string Hash(string path)
        => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void WriteManifest(string directory, IReadOnlyList<ManifestEntry> entries)
    {
        var value = new
        {
            files = entries.Select(entry => new
            {
                filename = entry.Name,
                size = entry.Size,
                hash = $"sha256:{entry.Sha256.ToLowerInvariant()}"
            })
        };
        File.WriteAllText(
            Path.Combine(directory, "manifest.json"),
            JsonSerializer.Serialize(value),
            new UTF8Encoding(false));
    }

    private sealed record ManifestEntry(string Name, long Size, string Sha256);

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
