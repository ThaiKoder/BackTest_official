using System.Text;
using System.Text.Json;

namespace DatasetTool;

public sealed record TradesSourceAnalysis(
    IReadOnlyList<string> ImportableFilePaths,
    IReadOnlyList<string> IncompleteFileNames,
    IReadOnlyList<string> MissingFileNames,
    int ExpectedFileCount,
    bool UsesNqFrontContract,
    IReadOnlyList<string> Warnings)
{
    public bool IsPartial => IncompleteFileNames.Count > 0 || MissingFileNames.Count > 0;
}

/// <summary>
/// Imports a Databento <c>trades</c> download (<c>*.trades.json</c>, one file per UTC day) into a
/// local dataset: every trade is kept in a <c>*.trades.bin</c> store and the trades of the
/// selected contract build the 1-second candles of the chart, like the MBO and MBP-10 imports.
/// </summary>
public static class TradesDatasetImporter
{
    public const string SourceSchema = "trades";
    private static readonly DatabentoSourceFormat Format = DatabentoSourceFormat.Trades;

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

    public static TradesSourceAnalysis AnalyzeSource(string sourceDirectory)
    {
        DatabentoSourcePlan plan = DatabentoJsonSource.BuildPlan(sourceDirectory, Format);
        return new TradesSourceAnalysis(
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
                "The trades folder contains no complete JSON file ready to import.");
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
            var tradeFileNames = new List<string>();
            var ranges = new List<(uint Start, uint End)>();
            long totalEventCount = 0;
            long totalCandleCount = 0;
            long? previousLastCandleTimestamp = null;
            string? primarySymbol = null;
            long totalSourceBytes = plan.ImportableFilePaths.Sum(path => new FileInfo(path).Length);
            long completedSourceBytes = 0;
            Mbp10ImportTuning tuning = Mbp10DatasetImporter.GetAutomaticTuning();
            int fileCount = plan.ImportableFilePaths.Count;

            for (int fileIndex = 0; fileIndex < fileCount; fileIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string sourceFile = plan.ImportableFilePaths[fileIndex];
                string sourceName = Path.GetFileName(sourceFile);
                string tradeFileName = $"{Path.GetFileNameWithoutExtension(sourceFile)}.bin";
                var candles = new SortedDictionary<long, ImportedCandle>();

                long eventCount;
                string sourceHash;
                using (var writer = new TradesBinaryWriter(Path.Combine(stagingDirectory, tradeFileName)))
                {
                    string? symbol = primarySymbol;
                    long completedBefore = completedSourceBytes;
                    int currentIndex = fileIndex;
                    sourceHash = DatabentoJsonSource.ReadJsonLines(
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
                                plan.UsesNqFrontContract);
                        },
                        tuning,
                        cancellationToken,
                        processedInFile => DatabentoJsonSource.ReportProgress(
                            progress,
                            sourceName,
                            currentIndex,
                            fileCount,
                            completedBefore + processedInFile,
                            totalSourceBytes));
                    primarySymbol = symbol;
                    writer.Complete();
                    eventCount = writer.Count;
                }

                DatabentoJsonSource.VerifyImportedSource(sourceFile, sourceHash, plan.Expectations);
                completedSourceBytes += new FileInfo(sourceFile).Length;
                DatabentoJsonSource.ReportProgress(
                    progress, sourceName, fileIndex, fileCount, completedSourceBytes, totalSourceBytes);
                totalEventCount += eventCount;
                tradeFileNames.Add(tradeFileName);

                if (candles.Count == 0) continue;
                if (previousLastCandleTimestamp.HasValue &&
                    candles.First().Key <= previousLastCandleTimestamp.Value)
                {
                    throw new InvalidDataException(
                        $"{sourceName} overlaps or precedes the previous trades candle range.");
                }

                uint startYmd = DatasetImportUtilities.ToYmd(candles.First().Key);
                uint endYmd = DatasetImportUtilities.ToYmd(candles.Last().Key);
                string candleFileName = $"glbx-mdp3-{startYmd}-{endYmd}.ohlcv-1s.bin";
                if (candleFileNames.Contains(candleFileName, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "Several trades files resolve to the same candle date range.");
                }

                DatasetImportUtilities.WriteCandles(Path.Combine(stagingDirectory, candleFileName), candles);
                candleFileNames.Add(candleFileName);
                ranges.Add((startYmd, endYmd));
                totalCandleCount += candles.Count;
                previousLastCandleTimestamp = candles.Last().Key;
            }

            if (ranges.Count == 0)
            {
                throw new InvalidDataException(
                    "The complete trades files contain no usable trade for the chart.");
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
                fileCount,
                ContractSelection: plan.UsesNqFrontContract
                    ? "nq-quarterly-front-contract"
                    : "first-traded-symbol",
                SourceSchema: SourceSchema,
                PrimarySymbol: plan.UsesNqFrontContract ? "NQ front contract" : primarySymbol,
                IsPartial: plan.IsPartial,
                IncompleteSourceFiles: incompleteFiles.Length > 0 ? incompleteFiles : null,
                ImportWarnings: plan.Warnings.Count > 0 ? [.. plan.Warnings] : null,
                TradesEventCount: totalEventCount,
                TradesRecordSize: TradesBinaryFormat.RecordSize);
            File.WriteAllText(
                Path.Combine(stagingDirectory, JsonDatasetImporter.ManifestFileName),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(stagingDirectory, finalDirectory);
            string[] candlePaths = candleFileNames
                .Select(name => Path.Combine(finalDirectory, name))
                .ToArray();
            return new JsonDatasetImportResult(manifest, finalDirectory, candlePaths[0])
            {
                BinaryFilePaths = candlePaths,
                TradesBinaryFilePaths = tradeFileNames
                    .Select(name => Path.Combine(finalDirectory, name))
                    .ToArray()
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

    /// <summary>Parses one JSON line; prices may be decimal (<c>pretty_px</c>) or raw nanounits.</summary>
    internal static TradesEvent ParseEvent(string line)
    {
        using JsonDocument document = JsonDocument.Parse(line);
        JsonElement root = document.RootElement;
        JsonElement header = root.GetProperty("hd");
        return new TradesEvent(
            DatabentoJsonSource.ParseTimestamp(root.GetProperty("ts_recv")),
            DatabentoJsonSource.ParseTimestamp(header.GetProperty("ts_event")),
            header.GetProperty("rtype").GetByte(),
            header.GetProperty("publisher_id").GetUInt16(),
            header.GetProperty("instrument_id").GetUInt32(),
            DatabentoJsonSource.ParseCharacter(root.GetProperty("action"), "action"),
            DatabentoJsonSource.ParseCharacter(root.GetProperty("side"), "side"),
            root.GetProperty("depth").GetByte(),
            DatabentoJsonSource.ParseFixedPointOrDecimalPrice(root.GetProperty("price")),
            root.GetProperty("size").GetUInt32(),
            root.GetProperty("flags").GetByte(),
            root.GetProperty("ts_in_delta").GetInt32(),
            root.GetProperty("sequence").GetUInt32(),
            root.GetProperty("symbol").GetString() ??
                throw new FormatException("symbol cannot be null."));
    }
}
