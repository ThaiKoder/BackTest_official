using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DatasetToolTest.DatasetTool;

public sealed class MboJsonDatasetImporterTests
{
    [Fact]
    public void SourceDetection_Rejects_Legacy_Mbo_Csv()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("legacy-mbo-csv");
        Directory.CreateDirectory(source);
        File.WriteAllText(
            Path.Combine(source, "legacy.mbo.csv"),
            "ts_recv,ts_event,rtype,publisher_id,instrument_id,action,side,price,size,channel_id,order_id,flags,ts_in_delta,sequence,symbol");

        Assert.False(LocalMarketDataImporter.TryDetectSource(
            source,
            out _,
            out _));
        Assert.Throws<InvalidDataException>(() => MboDatasetImporter.ImportDirectory(
            source,
            data.PathFor("datasets"),
            "Legacy CSV"));
    }

    [Fact]
    public void ImportDirectory_Json_Marks_A_Reached_Limit_And_Hash_Mismatch_Partial()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("partial-mbo-json");
        Directory.CreateDirectory(source);
        string sourceFile = Path.Combine(source, "glbx-mdp3-20261129.mbo.json");
        File.WriteAllText(
            sourceFile,
            Line(1_795_956_002_100_000_000, 1_795_956_002_100_000_000, 'T', 'A', 30_001_000_000_000, 2, 8, 0, 0, 10, 3, "NQZ6"));
        File.WriteAllText(
            Path.Combine(source, "metadata.json"),
            "{\"query\":{\"schema\":\"mbo\",\"symbols\":[\"NQ.FUT\"],\"limit\":1,\"encoding\":\"json\"}}");
        File.WriteAllText(
            Path.Combine(source, "manifest.json"),
            $"{{\"files\":[{{\"filename\":\"{Path.GetFileName(sourceFile)}\"," +
            $"\"size\":{new FileInfo(sourceFile).Length},\"hash\":\"sha256:{new string('0', 64)}\"}}]}}");

        JsonDatasetImportResult result = MboDatasetImporter.ImportDirectory(
            source,
            data.PathFor("datasets"),
            "Partial JSON");

        Assert.True(result.Manifest.IsPartial);
        Assert.Equal(1, result.Manifest.SourceRecordLimit);
        Assert.Equal([Path.GetFileName(sourceFile)], result.Manifest.IncompleteSourceFiles);
        Assert.Contains(
            result.Manifest.ImportWarnings!,
            warning => warning.Contains("limit", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            result.Manifest.ImportWarnings!,
            warning => warning.Contains("SHA-256", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ImportDirectory_Json_Rejects_A_Malformed_Line_Atomically()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("broken-mbo-json");
        string datasets = data.PathFor("datasets");
        Directory.CreateDirectory(source);
        File.WriteAllLines(
            Path.Combine(source, "glbx-mdp3-20261129.mbo.json"),
        [
            Line(1_795_956_002_100_000_000, 1_795_956_002_100_000_000, 'T', 'A', 30_001_000_000_000, 2, 8, 0, 0, 10, 3, "NQZ6"),
            "{not-json}"
        ]);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() =>
            MboDatasetImporter.ImportDirectory(source, datasets, "Broken JSON"));

        Assert.Contains("line 2", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.EnumerateDirectories(datasets));
    }

    [Fact]
    public void ImportDirectory_Json_Rejects_OutOfOrder_Files_Atomically()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("unordered-mbo-json");
        string datasets = data.PathFor("datasets");
        Directory.CreateDirectory(source);
        File.WriteAllText(
            Path.Combine(source, "a-later.mbo.json"),
            Line(1_795_956_002_100_000_000, 1_795_956_002_100_000_000, 'T', 'A', 30_001_000_000_000, 2, 8, 0, 0, 10, 3, "NQZ6"));
        File.WriteAllText(
            Path.Combine(source, "b-earlier.mbo.json"),
            Line(1_795_824_002_100_000_000, 1_795_824_002_100_000_000, 'T', 'A', 29_001_000_000_000, 2, 8, 0, 0, 10, 2, "NQZ6"));

        Assert.Throws<InvalidDataException>(() =>
            MboDatasetImporter.ImportDirectory(source, datasets, "Unordered JSON"));
        Assert.Empty(Directory.EnumerateDirectories(datasets));
    }

    [Fact]
    public void ImportDirectory_Json_Preserves_All_Events_And_Selects_The_Nq_Front_Contract()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("mbo-json");
        Directory.CreateDirectory(source);
        File.WriteAllLines(
            Path.Combine(source, "glbx-mdp3-20261129.mbo.json"),
        [
            Line(1_795_956_000_000_000_000, 1_795_956_000_000_000_000, 'R', 'N', long.MaxValue, 0, 8, 0, 168, 0, 1, "NQZ6"),
            Line(1_795_956_001_000_000_000, 1_795_956_001_000_000_000, 'A', 'A', 30_000_000_000_000, 3, 8, 42, 40, 5, 2, "NQZ6"),
            Line(1_795_956_002_100_000_000, 1_795_956_002_100_000_000, 'T', 'A', 30_001_000_000_000, 2, 8, 0, 0, 10, 3, "NQZ6"),
            Line(1_795_956_002_200_000_000, 1_795_956_002_200_000_000, 'T', 'A', 31_000_000_000_000, 50, 8, 0, 0, 11, 4, "NQH7")
        ], new UTF8Encoding(false));
        File.WriteAllText(
            Path.Combine(source, "metadata.json"),
            "{\"query\":{\"schema\":\"mbo\",\"symbols\":[\"NQ.FUT\"],\"limit\":null,\"encoding\":\"json\"}}");

        JsonDatasetImportResult result = MboDatasetImporter.ImportDirectory(
            source,
            data.PathFor("datasets"),
            "NQ MBO JSON");

        Assert.Equal(4, result.Manifest.MboEventCount);
        Assert.Equal("nq-quarterly-front-contract", result.Manifest.ContractSelection);
        Assert.Equal("NQ front contract", result.Manifest.PrimarySymbol);
        Assert.False(result.Manifest.IsPartial);
        using var reader = new MboBinaryReader(Assert.Single(result.MboBinaryFilePaths));
        Assert.Equal(4, reader.Count);
        Assert.Equal(long.MaxValue, reader.Read(0).Price);
        Assert.Equal(42UL, reader.Read(1).OrderId);
        Assert.Equal("NQH7", reader.Read(3).Symbol);

        using var candles = new BinaryReader(File.OpenRead(result.BinaryFilePath));
        Assert.Equal(1_795_956_002_000_000_000, candles.ReadInt64());
        Assert.Equal(30_001_000_000_000, candles.ReadInt64());
        candles.BaseStream.Position += 3 * sizeof(long);
        Assert.Equal(2U, candles.ReadUInt32());
        Assert.Equal(candles.BaseStream.Length, candles.BaseStream.Position + 1);
    }

    [Fact]
    public void ImportDirectory_Json_Preserves_An_EventOnly_File_Without_Creating_Fake_Candles()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("event-only-day");
        Directory.CreateDirectory(source);
        File.WriteAllLines(
            Path.Combine(source, "glbx-mdp3-20261128.mbo.json"),
        [
            Line(1_795_824_000_000_000_000, 1_795_824_000_000_000_000, 'R', 'N', long.MaxValue, 0, 8, 0, 168, 0, 1, "NQZ6"),
            Line(1_795_824_000_100_000_000, 1_795_824_000_100_000_000, 'A', 'B', 29_900_000_000_000, 1, 8, 1, 40, 0, 2, "NQZ6")
        ]);
        File.WriteAllText(
            Path.Combine(source, "glbx-mdp3-20261129.mbo.json"),
            Line(1_795_956_002_100_000_000, 1_795_956_002_100_000_000, 'T', 'A', 30_001_000_000_000, 2, 8, 0, 0, 10, 3, "NQZ6"));
        File.WriteAllText(
            Path.Combine(source, "metadata.json"),
            "{\"query\":{\"schema\":\"mbo\",\"symbols\":[\"NQ.FUT\"],\"limit\":null,\"encoding\":\"json\"}}");

        JsonDatasetImportResult result = MboDatasetImporter.ImportDirectory(
            source,
            data.PathFor("datasets"),
            "Event-only day");

        Assert.Equal(3, result.Manifest.MboEventCount);
        Assert.Equal(2, result.MboBinaryFilePaths.Count);
        Assert.Single(result.BinaryFilePaths);
        Assert.Equal(8, new FileInfo(Path.Combine(result.DatasetDirectory, "_index.bin")).Length);
        using var firstReader = new MboBinaryReader(result.MboBinaryFilePaths[0]);
        Assert.Equal(2, firstReader.Count);
    }

    [Fact]
    public void Project_Mbo_Json_Folder_Matches_Manifest_And_RoundTrips_Every_Event()
    {
        string source = GetProjectMboJsonFolder();
        Assert.True(Directory.Exists(source), $"Missing project MBO JSON folder: {source}");
        string manifestPath = Path.Combine(source, "manifest.json");
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        JsonElement[] entries = manifest.RootElement.GetProperty("files")
            .EnumerateArray()
            .Where(entry => entry.GetProperty("filename").GetString()!
                .EndsWith(".mbo.json", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.Equal(2, entries.Length);
        foreach (JsonElement entry in entries)
        {
            string fileName = entry.GetProperty("filename").GetString()!;
            string path = Path.Combine(source, fileName);
            Assert.Equal(entry.GetProperty("size").GetInt64(), new FileInfo(path).Length);
            string expectedHash = entry.GetProperty("hash").GetString()![7..];
            using var stream = File.OpenRead(path);
            Assert.Equal(
                expectedHash,
                Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant());
        }

        using var data = new TemporaryBinaryDataset();
        JsonDatasetImportResult result = MboDatasetImporter.ImportDirectory(
            source,
            data.PathFor("datasets"),
            "Project MBO JSON");

        Assert.Equal(907_213, result.Manifest.MboEventCount);
        Assert.False(result.Manifest.IsPartial);
        Assert.Equal(2, result.MboBinaryFilePaths.Count);
        long compared = 0;
        for (int fileIndex = 0; fileIndex < entries.Length; fileIndex++)
        {
            string sourcePath = Path.Combine(
                source,
                entries[fileIndex].GetProperty("filename").GetString()!);
            using var sourceReader = new StreamReader(sourcePath, Encoding.UTF8);
            using var binaryReader = new MboBinaryReader(result.MboBinaryFilePaths[fileIndex]);
            long eventIndex = 0;
            while (sourceReader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                MboEvent expected = ParseLine(line);
                MboEvent actual = binaryReader.Read(eventIndex);
                if (expected != actual)
                    Assert.Fail($"MBO integrity mismatch in {Path.GetFileName(sourcePath)} at event {eventIndex}.");
                eventIndex++;
            }
            Assert.Equal(binaryReader.Count, eventIndex);
            compared += eventIndex;
        }
        Assert.Equal(907_213, compared);
    }

    private static string GetProjectMboJsonFolder()
    {
        string projectDirectory = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            ".."));
        return Path.Combine(projectDirectory, "bin", "Debug", "net8.0", "data", "mbo");
    }

    private static string Line(
        long tsRecv,
        long tsEvent,
        char action,
        char side,
        long price,
        uint size,
        byte channelId,
        ulong orderId,
        byte flags,
        int tsInDelta,
        uint sequence,
        string symbol)
        => $"{{\"ts_recv\":\"{tsRecv}\",\"hd\":{{\"ts_event\":\"{tsEvent}\",\"rtype\":160," +
           $"\"publisher_id\":1,\"instrument_id\":261401}},\"action\":\"{action}\",\"side\":\"{side}\"," +
           $"\"price\":\"{price}\",\"size\":{size},\"channel_id\":{channelId},\"order_id\":\"{orderId}\"," +
           $"\"flags\":{flags},\"ts_in_delta\":{tsInDelta},\"sequence\":{sequence},\"symbol\":\"{symbol}\"}}";

    private static MboEvent ParseLine(string line)
    {
        using JsonDocument document = JsonDocument.Parse(line);
        JsonElement root = document.RootElement;
        JsonElement header = root.GetProperty("hd");
        return new MboEvent(
            ParseInt64(root.GetProperty("ts_recv")),
            ParseInt64(header.GetProperty("ts_event")),
            header.GetProperty("rtype").GetByte(),
            header.GetProperty("publisher_id").GetUInt16(),
            header.GetProperty("instrument_id").GetUInt32(),
            root.GetProperty("action").GetString()![0],
            root.GetProperty("side").GetString()![0],
            ParseInt64(root.GetProperty("price")),
            root.GetProperty("size").GetUInt32(),
            root.GetProperty("channel_id").GetByte(),
            ParseUInt64(root.GetProperty("order_id")),
            root.GetProperty("flags").GetByte(),
            root.GetProperty("ts_in_delta").GetInt32(),
            root.GetProperty("sequence").GetUInt32(),
            root.GetProperty("symbol").GetString()!);
    }

    private static long ParseInt64(JsonElement element)
        => element.ValueKind == JsonValueKind.String
            ? long.Parse(element.GetString()!, CultureInfo.InvariantCulture)
            : element.GetInt64();

    private static ulong ParseUInt64(JsonElement element)
        => element.ValueKind == JsonValueKind.String
            ? ulong.Parse(element.GetString()!, CultureInfo.InvariantCulture)
            : element.GetUInt64();
}
