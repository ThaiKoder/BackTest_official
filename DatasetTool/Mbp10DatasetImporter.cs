using System.Text;
using System.Text.Json;

namespace DatasetTool;

public sealed record Mbp10SourceAnalysis(
    IReadOnlyList<string> ImportableFilePaths,
    IReadOnlyList<string> IncompleteFileNames,
    IReadOnlyList<string> MissingFileNames,
    int ExpectedFileCount,
    bool UsesNqFrontContract,
    IReadOnlyList<string> Warnings)
{
    public int PresentFileCount => ImportableFilePaths.Count + IncompleteFileNames.Count;
    public bool IsPartial => IncompleteFileNames.Count > 0 || MissingFileNames.Count > 0;
}

internal readonly record struct Mbp10ImportTuning(
    int MaxDegreeOfParallelism,
    int BatchSize);

public static class Mbp10DatasetImporter
{
    private static readonly DatabentoSourceFormat Format = DatabentoSourceFormat.Mbp10;

    public static Task<JsonDatasetImportResult> ImportDirectoryAsync(
        string sourceDirectory,
        string datasetsRootDirectory,
        string datasetName,
        CancellationToken cancellationToken = default,
        IProgress<MarketDataImportProgress>? progress = null)
        => Task.Run(
            () => ImportDirectory(
                sourceDirectory,
                datasetsRootDirectory,
                datasetName,
                cancellationToken,
                progress),
            cancellationToken);

    public static Mbp10SourceAnalysis AnalyzeSource(string sourceDirectory)
    {
        DatabentoSourcePlan plan = DatabentoJsonSource.BuildPlan(sourceDirectory, Format);
        return new Mbp10SourceAnalysis(
            plan.ImportableFilePaths,
            plan.IncompleteFileNames,
            plan.MissingFileNames,
            plan.ExpectedFileCount,
            plan.UsesNqFrontContract,
            plan.Warnings);
    }

    public static JsonDatasetImportResult ImportDirectory(
        string sourceDirectory,
        string datasetsRootDirectory,
        string datasetName,
        CancellationToken cancellationToken = default,
        IProgress<MarketDataImportProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetsRootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetName);
        DatabentoSourcePlan plan = DatabentoJsonSource.BuildPlan(sourceDirectory, Format);
        if (plan.ImportableFilePaths.Count == 0)
        {
            throw new InvalidDataException(
                "The MBP-10 folder contains no complete JSON file ready to import.");
        }

        string rootPath = Path.GetFullPath(datasetsRootDirectory);
        Directory.CreateDirectory(rootPath);
        string id = DatasetImportUtilities.CreateUniqueId(rootPath, datasetName);
        string finalDirectory = Path.Combine(rootPath, id);
        string stagingDirectory = Path.Combine(rootPath, $".{id}.{Guid.NewGuid():N}.tmp");
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            var candleFileNames = new List<string>();
            var mbpFileNames = new List<string>();
            var ranges = new List<(uint Start, uint End)>();
            long totalEventCount = 0;
            long totalCandleCount = 0;
            long? previousLastCandleTimestamp = null;
            string? primarySymbol = null;
            long totalSourceBytes = plan.ImportableFilePaths
                .Sum(path => new FileInfo(path).Length);
            long completedSourceBytes = 0;
            Mbp10ImportTuning tuning = GetAutomaticTuning();

            for (int fileIndex = 0;
                 fileIndex < plan.ImportableFilePaths.Count;
                 fileIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string sourceFile = plan.ImportableFilePaths[fileIndex];
                string sourceName = Path.GetFileName(sourceFile);
                string mbpFileName = $"{Path.GetFileNameWithoutExtension(sourceFile)}.bin";
                string mbpPath = Path.Combine(stagingDirectory, mbpFileName);
                var candles = new SortedDictionary<long, ImportedCandle>();

                long eventCount;
                string sourceHash;
                using (var writer = new Mbp10BinaryWriter(mbpPath))
                {
                    sourceHash = ParseJsonLines(
                        sourceFile,
                        writer,
                        candles,
                        ref primarySymbol,
                        plan.UsesNqFrontContract,
                        tuning,
                        cancellationToken,
                        processedInFile => DatabentoJsonSource.ReportProgress(
                            progress,
                            sourceName,
                            fileIndex,
                            plan.ImportableFilePaths.Count,
                            completedSourceBytes + processedInFile,
                            totalSourceBytes));
                    writer.Complete();
                    eventCount = writer.Count;
                }

                DatabentoJsonSource.VerifyImportedSource(sourceFile, sourceHash, plan.Expectations);
                completedSourceBytes += new FileInfo(sourceFile).Length;
                DatabentoJsonSource.ReportProgress(
                    progress,
                    sourceName,
                    fileIndex,
                    plan.ImportableFilePaths.Count,
                    completedSourceBytes,
                    totalSourceBytes);
                totalEventCount += eventCount;
                mbpFileNames.Add(mbpFileName);

                if (candles.Count == 0) continue;
                if (previousLastCandleTimestamp.HasValue &&
                    candles.First().Key <= previousLastCandleTimestamp.Value)
                {
                    throw new InvalidDataException(
                        $"{sourceName} overlaps or precedes the previous MBP-10 candle range.");
                }

                uint startYmd = DatasetImportUtilities.ToYmd(candles.First().Key);
                uint endYmd = DatasetImportUtilities.ToYmd(candles.Last().Key);
                string candleFileName =
                    $"glbx-mdp3-{startYmd}-{endYmd}.ohlcv-1s.bin";
                if (candleFileNames.Contains(candleFileName, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "Several MBP-10 files resolve to the same candle date range.");
                }

                DatasetImportUtilities.WriteCandles(
                    Path.Combine(stagingDirectory, candleFileName), candles);
                candleFileNames.Add(candleFileName);
                ranges.Add((startYmd, endYmd));
                totalCandleCount += candles.Count;
                previousLastCandleTimestamp = candles.Last().Key;
            }

            if (ranges.Count == 0)
            {
                throw new InvalidDataException(
                    "The complete MBP-10 files contain no usable trade for the chart.");
            }

            DatabentoJsonSource.WriteIndex(Path.Combine(stagingDirectory, "_index.bin"), ranges);
            string[] incompleteFiles = plan.IncompleteOrMissingFileNames();
            var manifest = new LocalDatasetManifest(
                id,
                datasetName.Trim(),
                Path.GetFileName(plan.SourceDirectory),
                1,
                "1s",
                "1 second",
                ranges[0].Start,
                ranges[^1].End,
                totalCandleCount,
                DateTimeOffset.UtcNow,
                plan.ImportableFilePaths.Count,
                ContractSelection: plan.UsesNqFrontContract
                    ? "nq-quarterly-front-contract"
                    : "first-traded-symbol",
                SourceSchema: "mbp-10",
                PrimarySymbol: plan.UsesNqFrontContract
                    ? "NQ front contract"
                    : primarySymbol,
                Mbp10EventCount: totalEventCount,
                Mbp10RecordSize: Mbp10BinaryFormat.RecordSize,
                IsPartial: plan.IsPartial,
                IncompleteSourceFiles: incompleteFiles.Length > 0
                    ? incompleteFiles
                    : null,
                ImportWarnings: plan.Warnings.Count > 0
                    ? [.. plan.Warnings]
                    : null);
            File.WriteAllText(
                Path.Combine(stagingDirectory, JsonDatasetImporter.ManifestFileName),
                JsonSerializer.Serialize(
                    manifest,
                    new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(stagingDirectory, finalDirectory);
            string[] candlePaths = candleFileNames
                .Select(name => Path.Combine(finalDirectory, name))
                .ToArray();
            string[] mbpPaths = mbpFileNames
                .Select(name => Path.Combine(finalDirectory, name))
                .ToArray();
            return new JsonDatasetImportResult(manifest, finalDirectory, candlePaths[0])
            {
                BinaryFilePaths = candlePaths,
                Mbp10BinaryFilePaths = mbpPaths
            };
        }
        catch
        {
            if (Directory.Exists(stagingDirectory))
                Directory.Delete(stagingDirectory, recursive: true);
            throw;
        }
    }

    internal static IEnumerable<string> EnumerateSourceFiles(string sourceDirectory)
        => DatabentoJsonSource.EnumerateSourceFiles(sourceDirectory, Format);

    internal static Mbp10ImportTuning GetAutomaticTuning(
        int? processorCount = null,
        long? availableMemoryBytes = null)
    {
        int logicalProcessors = Math.Max(1, processorCount ?? Environment.ProcessorCount);
        long availableMemory = availableMemoryBytes ??
                               GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (availableMemory <= 0)
            availableMemory = 2L * 1024 * 1024 * 1024;

        int cpuWorkers = Math.Max(1, logicalProcessors - 1);
        int memoryWorkers = Math.Max(
            1,
            (int)Math.Min(int.MaxValue, availableMemory / (128L * 1024 * 1024)));
        int workers = Math.Min(16, Math.Min(cpuWorkers, memoryWorkers));
        int batchSize = Math.Clamp(workers * 1024, 2_048, 32_768);
        return new Mbp10ImportTuning(workers, batchSize);
    }

    private static string ParseJsonLines(
        string sourceFile,
        Mbp10BinaryWriter writer,
        SortedDictionary<long, ImportedCandle> candles,
        ref string? primarySymbol,
        bool useNqFrontContract,
        Mbp10ImportTuning tuning,
        CancellationToken cancellationToken,
        Action<long> reportProcessedBytes)
    {
        string? symbol = primarySymbol;
        string hash = DatabentoJsonSource.ReadJsonLines(
            sourceFile,
            Format,
            ParseEvent,
            value =>
            {
                writer.Write(value);
                DatasetImportUtilities.AddTradeToCandles(
                    value.Action,
                    value.Symbol,
                    value.TsEventNs,
                    value.Price,
                    value.Size,
                    candles,
                    ref symbol,
                    useNqFrontContract);
            },
            tuning,
            cancellationToken,
            reportProcessedBytes);
        primarySymbol = symbol;
        return hash;
    }

    internal static Mbp10Event ParseEvent(string line)
    {
        using JsonDocument document = JsonDocument.Parse(line);
        JsonElement root = document.RootElement;
        JsonElement header = root.GetProperty("hd");
        JsonElement levelsElement = root.GetProperty("levels");
        if (levelsElement.ValueKind != JsonValueKind.Array ||
            levelsElement.GetArrayLength() != Mbp10BinaryFormat.LevelCount)
        {
            throw new FormatException("levels must contain exactly ten entries.");
        }

        var levels = new Mbp10Level[Mbp10BinaryFormat.LevelCount];
        int index = 0;
        foreach (JsonElement level in levelsElement.EnumerateArray())
        {
            levels[index++] = new Mbp10Level(
                ParseNullablePrice(level.GetProperty("bid_px")),
                ParseNullablePrice(level.GetProperty("ask_px")),
                level.GetProperty("bid_sz").GetUInt32(),
                level.GetProperty("ask_sz").GetUInt32(),
                level.GetProperty("bid_ct").GetUInt32(),
                level.GetProperty("ask_ct").GetUInt32());
        }

        return new Mbp10Event(
            DatabentoJsonSource.ParseTimestamp(root.GetProperty("ts_recv")),
            DatabentoJsonSource.ParseTimestamp(header.GetProperty("ts_event")),
            header.GetProperty("rtype").GetByte(),
            header.GetProperty("publisher_id").GetUInt16(),
            header.GetProperty("instrument_id").GetUInt32(),
            DatabentoJsonSource.ParseCharacter(root.GetProperty("action"), "action"),
            DatabentoJsonSource.ParseCharacter(root.GetProperty("side"), "side"),
            root.GetProperty("depth").GetByte(),
            DatabentoJsonSource.ParsePrice(root.GetProperty("price")),
            root.GetProperty("size").GetUInt32(),
            root.GetProperty("flags").GetByte(),
            root.GetProperty("ts_in_delta").GetInt32(),
            root.GetProperty("sequence").GetUInt32(),
            root.GetProperty("symbol").GetString() ??
                throw new FormatException("symbol cannot be null."),
            levels);
    }

    private static long? ParseNullablePrice(JsonElement element)
        => element.ValueKind == JsonValueKind.Null ? null : DatabentoJsonSource.ParsePrice(element);
}
