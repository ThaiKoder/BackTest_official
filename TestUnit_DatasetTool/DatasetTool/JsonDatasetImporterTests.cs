using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using System.Text;

namespace DatasetToolTest.DatasetTool;

public sealed class JsonDatasetImporterTests
{
    [Fact]
    public void ImportDirectory_Reuses_ProgramFrontContract_Filter_For_NqFutures()
    {
        using var data = new TemporaryBinaryDataset();
        string sourceDirectory = data.PathFor("nq-folder");
        Directory.CreateDirectory(sourceDirectory);
        File.WriteAllText(
            Path.Combine(sourceDirectory, "metadata.json"),
            "{\"query\":{\"symbols\":[\"NQ.FUT\"]}}");
        string candleFile = Path.Combine(
            sourceDirectory,
            "glbx-mdp3-20261029.ohlcv-1m.json");
        File.WriteAllText(candleFile, string.Join('\n',
            Json("1793232000000000000", 10_000_000_000_000L, "NQH7"),
            Json("1793232000000000000", 29_675_000_000_000L, "NQZ6"),
            Json("1793232060000000000", 20_000_000_000_000L, "NQZ6-NQH7"),
            Json("1793232060000000000", 29_680_000_000_000L, "NQZ6")));
        string expected = data.PathFor("program-conversion.bin");
        JsonToBinaryConverter.ConvertJson(candleFile, expected);

        JsonDatasetImportResult imported = JsonDatasetImporter.ImportDirectory(
            sourceDirectory,
            data.PathFor("datasets"),
            "NQ front contract",
            CandleIntervalSpec.Create(60));

        Assert.Equal("nq-quarterly-front-contract", imported.Manifest.ContractSelection);
        Assert.Equal(2, imported.Manifest.CandleCount);
        Assert.Equal(
            File.ReadAllBytes(expected),
            File.ReadAllBytes(imported.BinaryFilePath));
        using var reader = new BinaryReader(File.OpenRead(imported.BinaryFilePath));
        reader.BaseStream.Position = 8;
        Assert.Equal(29_675_000_000_000L, reader.ReadInt64());
    }

    [Fact]
    public void Delete_Removes_The_Complete_Managed_Dataset_But_Preserves_The_Json_Source()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("source.json");
        string root = data.PathFor("datasets");
        File.WriteAllText(source, Json("2024-02-03T10:00:00Z", 100));
        JsonDatasetImportResult imported = JsonDatasetImporter.Import(
            source, root, "Disposable", CandleIntervalSpec.Create(60));
        string cacheDirectory = Path.Combine(imported.DatasetDirectory, "timeframes", "5m");
        Directory.CreateDirectory(cacheDirectory);
        File.WriteAllBytes(Path.Combine(cacheDirectory, "cache.bin"), [1, 2, 3]);

        bool deleted = LocalDatasetCatalog.Delete(root, imported.DatasetDirectory);

        Assert.True(deleted);
        Assert.False(Directory.Exists(imported.DatasetDirectory));
        Assert.True(File.Exists(source));
        Assert.Empty(LocalDatasetCatalog.List(root));
    }

    [Fact]
    public void Delete_Refuses_Anything_Outside_The_Managed_Datasets_Root()
    {
        using var data = new TemporaryBinaryDataset();
        string root = data.PathFor("datasets");
        Directory.CreateDirectory(root);

        Assert.Throws<ArgumentException>(() =>
            LocalDatasetCatalog.Delete(root, data.DirectoryPath));
    }

    [Fact]
    public void ImportDirectory_Converts_Daily_Candles_And_Ignores_Ancillary_Json_Files()
    {
        using var data = new TemporaryBinaryDataset();
        string sourceDirectory = data.PathFor("source-folder");
        Directory.CreateDirectory(sourceDirectory);
        File.WriteAllText(Path.Combine(sourceDirectory, "condition.json"), "{\"condition\":{}}");
        File.WriteAllText(Path.Combine(sourceDirectory, "manifest.json"), "{\"files\":[]}");
        File.WriteAllText(Path.Combine(sourceDirectory, "metadata.json"), "{\"query\":{}}");
        File.WriteAllText(
            Path.Combine(sourceDirectory, "glbx-mdp3-20261029.ohlcv-1m.json"),
            Json("1793232000000000000", 29_675_000_000_000L));
        File.WriteAllText(
            Path.Combine(sourceDirectory, "glbx-mdp3-20261030.ohlcv-1m.json"),
            Json("1793318400000000000", 29_700_000_000_000L));

        Assert.True(JsonDatasetImporter.TryDetectDirectoryInterval(
            sourceDirectory, out CandleIntervalSpec detected));
        JsonDatasetImportResult result = JsonDatasetImporter.ImportDirectory(
            sourceDirectory,
            data.PathFor("datasets"),
            "October data",
            detected);

        Assert.Equal("1m", detected.Slug);
        Assert.Equal(2, result.Manifest.SourceFileCount);
        Assert.Equal(2, result.Manifest.CandleCount);
        Assert.Equal("unix-nanoseconds-int64", result.Manifest.TimestampEncoding);
        Assert.Equal("fixed-point-int64", result.Manifest.PriceEncoding);
        Assert.Equal(1_000_000_000L, result.Manifest.PriceScale);
        Assert.Equal(2, result.BinaryFilePaths.Count);
        Assert.Equal(16, new FileInfo(Path.Combine(result.DatasetDirectory, "_index.bin")).Length);

        using var reader = new BinaryReader(File.OpenRead(result.BinaryFilePaths[0]));
        Assert.Equal(1_793_232_000_000_000_000L, reader.ReadInt64());
        Assert.Equal(29_675_000_000_000L, reader.ReadInt64());
    }

    [Theory]
    [InlineData(1, "1s")]
    [InlineData(60, "1m")]
    [InlineData(300, "5m")]
    public void Import_Creates_A_Selectable_Binary_Dataset_From_Any_File_Location(
        int intervalSeconds,
        string expectedSlug)
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("my arbitrary source name.json");
        string datasetsRoot = data.PathFor("datasets");
        File.WriteAllText(source, string.Join('\n',
            Json("2024-02-03T10:00:00Z", 100),
            Json("2024-02-03T10:00:01Z", 110)), new UTF8Encoding(false));

        JsonDatasetImportResult result = JsonDatasetImporter.Import(
            source, datasetsRoot, "My imported data", CandleIntervalSpec.Create(intervalSeconds));

        Assert.Equal(expectedSlug, result.Manifest.BaseIntervalSlug);
        Assert.Equal(2, result.Manifest.CandleCount);
        Assert.Equal(20240203U, result.Manifest.StartYmd);
        Assert.True(File.Exists(result.BinaryFilePath));
        Assert.True(File.Exists(Path.Combine(result.DatasetDirectory, "_index.bin")));
        Assert.True(File.Exists(Path.Combine(result.DatasetDirectory, "dataset.json")));
        Assert.EndsWith($".ohlcv-{expectedSlug}.bin", result.BinaryFilePath);

        using var reader = new BinaryReader(File.OpenRead(result.BinaryFilePath));
        reader.BaseStream.Position = 44;
        Assert.Equal(1, reader.ReadByte());
        Assert.Single(LocalDatasetCatalog.List(datasetsRoot));
    }

    [Fact]
    public void Import_Deduplicates_Timestamps_And_Does_Not_Filter_Unknown_Symbols()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("source.jsonl");
        File.WriteAllText(source, string.Join('\n',
            Json("2024-02-03T10:00:00Z", 100, "OTHER"),
            Json("2024-02-03T10:00:00Z", 999, "OTHER"),
            Json("2024-02-03T10:00:01Z", 110, "OTHER")));

        JsonDatasetImportResult result = JsonDatasetImporter.Import(
            source, data.PathFor("datasets"), "Ticks", CandleIntervalSpec.Create(1));

        Assert.Equal(2, result.Manifest.CandleCount);
        Assert.Equal(2 * JsonToBinaryConverter.CandleRecordSize, new FileInfo(result.BinaryFilePath).Length);
    }

    [Fact]
    public void Import_Failure_Leaves_No_Partial_Dataset()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("broken.json");
        string root = data.PathFor("datasets");
        File.WriteAllText(source, "{not valid json}");

        Assert.ThrowsAny<Exception>(() => JsonDatasetImporter.Import(
            source, root, "Broken", CandleIntervalSpec.Create(60)));

        Assert.Empty(LocalDatasetCatalog.List(root));
        Assert.Empty(Directory.EnumerateDirectories(root));
    }

    [Fact]
    public void Import_Uses_A_Unique_Directory_Without_Overwriting_An_Existing_Dataset()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("source.json");
        string root = data.PathFor("datasets");
        File.WriteAllText(source, Json("2024-02-03T10:00:00Z", 100));

        JsonDatasetImportResult first = JsonDatasetImporter.Import(
            source, root, "Same name", CandleIntervalSpec.Create(60));
        JsonDatasetImportResult second = JsonDatasetImporter.Import(
            source, root, "Same name", CandleIntervalSpec.Create(60));

        Assert.NotEqual(first.DatasetDirectory, second.DatasetDirectory);
        Assert.Equal(2, LocalDatasetCatalog.List(root).Count);
    }

    [Fact]
    public void Imported_One_Second_Data_Can_Be_Aggregated_Into_Minute_Caches()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("seconds.jsonl");
        File.WriteAllLines(source, Enumerable.Range(0, 120).Select(second =>
            Json(DateTimeOffset.UnixEpoch.AddSeconds(second).ToString("O"), 100 + second)));
        JsonDatasetImportResult imported = JsonDatasetImporter.Import(
            source, data.PathFor("datasets"), "Seconds", CandleIntervalSpec.Create(1));

        IReadOnlyList<TimeframeConversionResult> converted =
            BinaryTimeframeConverter.ConvertFromSource(
                imported.DatasetDirectory,
                Path.Combine(imported.DatasetDirectory, "timeframes"),
                CandleIntervalSpec.Create(1),
                [1]);

        Assert.Equal(2, Assert.Single(converted).CandleCount);
        Assert.True(File.Exists(Path.Combine(
            imported.DatasetDirectory, "timeframes", "1m", "_index.bin")));
    }

    private static string Json(string timestamp, long open, string? symbol = null)
    {
        string symbolProperty = symbol is null ? string.Empty : $",\"symbol\":\"{symbol}\"";
        return $"{{\"hd\":{{\"ts_event\":\"{timestamp}\"}},\"open\":{open},\"high\":{open + 10},\"low\":{open - 10},\"close\":{open + 5},\"volume\":1000{symbolProperty}}}";
    }
}
