using System.Text;
using System.Text.Json;

namespace DatasetTool;

public sealed record LocalDatasetManifest(
    string Id,
    string Name,
    string SourceFileName,
    int BaseIntervalSeconds,
    string BaseIntervalSlug,
    string BaseIntervalDisplayName,
    uint StartYmd,
    uint EndYmd,
    long CandleCount,
    DateTimeOffset ImportedAtUtc,
    int SourceFileCount = 1,
    string TimestampEncoding = "unix-nanoseconds-int64",
    string PriceEncoding = "fixed-point-int64",
    long PriceScale = MarketData.Core.MarketDataFormat.FixedPointScale,
    string ContractSelection = "none",
    string SourceSchema = "ohlcv",
    string? PrimarySymbol = null,
    long? MboEventCount = null,
    int? MboRecordSize = null,
    long? Mbp10EventCount = null,
    int? Mbp10RecordSize = null,
    bool IsPartial = false,
    string[]? IncompleteSourceFiles = null,
    long? SourceRecordLimit = null,
    string[]? ImportWarnings = null,
    long? TradesEventCount = null,
    int? TradesRecordSize = null);

public sealed record JsonDatasetImportResult(
    LocalDatasetManifest Manifest,
    string DatasetDirectory,
    string BinaryFilePath)
{
    public IReadOnlyList<string> BinaryFilePaths { get; init; } = [BinaryFilePath];
    public IReadOnlyList<string> MboBinaryFilePaths { get; init; } = [];
    public IReadOnlyList<string> Mbp10BinaryFilePaths { get; init; } = [];
    public IReadOnlyList<string> TradesBinaryFilePaths { get; init; } = [];
}

public static class JsonDatasetImporter
{
    public const string ManifestFileName = "dataset.json";

    public static Task<JsonDatasetImportResult> ImportDirectoryAsync(
        string sourceDirectory,
        string datasetsRootDirectory,
        string datasetName,
        CandleIntervalSpec baseInterval,
        CancellationToken cancellationToken = default)
        => Task.Run(() => ImportDirectory(
            sourceDirectory, datasetsRootDirectory, datasetName, baseInterval, cancellationToken),
            cancellationToken);

    public static JsonDatasetImportResult ImportDirectory(
        string sourceDirectory,
        string datasetsRootDirectory,
        string datasetName,
        CandleIntervalSpec baseInterval,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        string directory = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException(directory);

        string[] candleFiles = EnumerateCandleFiles(directory).ToArray();
        if (candleFiles.Length == 0)
        {
            throw new InvalidDataException(
                "The selected folder contains no *.ohlcv-<interval>.json candle file.");
        }

        foreach (string candleFile in candleFiles)
        {
            if (TryGetIntervalFromFileName(candleFile, out CandleIntervalSpec interval) &&
                interval != baseInterval)
            {
                throw new InvalidDataException(
                    $"{Path.GetFileName(candleFile)} contains {interval.Slug} data, not {baseInterval.Slug}.");
            }
        }

        bool useNqFrontContract = IsNqFuturesDataset(directory);
        return ImportFiles(
            candleFiles,
            Path.GetFileName(directory),
            datasetsRootDirectory,
            datasetName,
            baseInterval,
            useNqFrontContract
                ? JsonConversionOptions.LegacyMarketData
                : JsonConversionOptions.GeneralOhlcv,
            useNqFrontContract ? "nq-quarterly-front-contract" : "none",
            cancellationToken);
    }

    public static Task<JsonDatasetImportResult> ImportAsync(
        string jsonPath,
        string datasetsRootDirectory,
        string datasetName,
        CandleIntervalSpec baseInterval,
        CancellationToken cancellationToken = default)
        => Task.Run(() => Import(
            jsonPath, datasetsRootDirectory, datasetName, baseInterval, cancellationToken),
            cancellationToken);

    public static JsonDatasetImportResult Import(
        string jsonPath,
        string datasetsRootDirectory,
        string datasetName,
        CandleIntervalSpec baseInterval,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonPath);
        string sourcePath = Path.GetFullPath(jsonPath);
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("JSON source file not found.", sourcePath);

        return ImportFiles(
            [sourcePath],
            Path.GetFileName(sourcePath),
            datasetsRootDirectory,
            datasetName,
            baseInterval,
            JsonConversionOptions.GeneralOhlcv,
            "none",
            cancellationToken);
    }

    public static bool TryDetectDirectoryInterval(
        string sourceDirectory,
        out CandleIntervalSpec interval)
    {
        interval = default;
        if (!Directory.Exists(sourceDirectory)) return false;

        CandleIntervalSpec? detected = null;
        foreach (string file in EnumerateCandleFiles(sourceDirectory))
        {
            if (!TryGetIntervalFromFileName(file, out CandleIntervalSpec current)) return false;
            if (detected.HasValue && detected.Value != current) return false;
            detected = current;
        }

        if (!detected.HasValue) return false;
        interval = detected.Value;
        return true;
    }

    private static JsonDatasetImportResult ImportFiles(
        IReadOnlyList<string> sourceFiles,
        string sourceName,
        string datasetsRootDirectory,
        string datasetName,
        CandleIntervalSpec baseInterval,
        JsonConversionOptions conversionOptions,
        string contractSelection,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetsRootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetName);
        if (sourceFiles.Count == 0)
            throw new InvalidDataException("No OHLCV JSON source file was provided.");

        string rootPath = Path.GetFullPath(datasetsRootDirectory);
        Directory.CreateDirectory(rootPath);
        string id = CreateUniqueId(rootPath, datasetName);
        string finalDirectory = Path.Combine(rootPath, id);
        string stagingDirectory = Path.Combine(rootPath, $".{id}.{Guid.NewGuid():N}.tmp");
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            var outputs = new List<string>(sourceFiles.Count);
            var ranges = new List<(uint Start, uint End)>(sourceFiles.Count);
            long candleCount = 0;
            long? previousLastTimestamp = null;

            for (int index = 0; index < sourceFiles.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string sourcePath = sourceFiles[index];
                if (new FileInfo(sourcePath).Length == 0)
                    throw new InvalidDataException($"{Path.GetFileName(sourcePath)} is empty.");

                string temporaryBinary = Path.Combine(stagingDirectory, $"candles-{index:D6}.tmp.bin");
                JsonConversionSummary summary = JsonToBinaryConverter.ConvertJsonWithSummary(
                    sourcePath, temporaryBinary, conversionOptions, cancellationToken);
                if (summary.CandleCount == 0 ||
                    !summary.FirstTimestampNs.HasValue ||
                    !summary.LastTimestampNs.HasValue)
                {
                    throw new InvalidDataException(
                        $"{Path.GetFileName(sourcePath)} did not contain any usable OHLCV candle.");
                }
                if (previousLastTimestamp.HasValue &&
                    summary.FirstTimestampNs.Value <= previousLastTimestamp.Value)
                {
                    throw new InvalidDataException(
                        $"{Path.GetFileName(sourcePath)} overlaps or precedes the previous candle file.");
                }

                uint startYmd = ToYmd(summary.FirstTimestampNs.Value);
                uint endYmd = ToYmd(summary.LastTimestampNs.Value);
                string binaryFileName =
                    $"glbx-mdp3-{startYmd}-{endYmd}.ohlcv-{baseInterval.Slug}.bin";
                string binaryPath = Path.Combine(stagingDirectory, binaryFileName);
                if (File.Exists(binaryPath))
                {
                    throw new InvalidDataException(
                        $"Several source files resolve to the same range {startYmd}-{endYmd}.");
                }

                File.Move(temporaryBinary, binaryPath);
                outputs.Add(binaryFileName);
                ranges.Add((startYmd, endYmd));
                candleCount += summary.CandleCount;
                previousLastTimestamp = summary.LastTimestampNs.Value;
            }

            using (var writer = new BinaryWriter(
                       File.Create(Path.Combine(stagingDirectory, "_index.bin")),
                       Encoding.UTF8,
                       leaveOpen: false))
            {
                foreach ((uint start, uint end) in ranges)
                {
                    writer.Write(start);
                    writer.Write(end);
                }
            }

            var manifest = new LocalDatasetManifest(
                id,
                datasetName.Trim(),
                sourceName,
                baseInterval.Seconds,
                baseInterval.Slug,
                baseInterval.DisplayName,
                ranges[0].Start,
                ranges[^1].End,
                candleCount,
                DateTimeOffset.UtcNow,
                sourceFiles.Count,
                ContractSelection: contractSelection);
            File.WriteAllText(
                Path.Combine(stagingDirectory, ManifestFileName),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(stagingDirectory, finalDirectory);
            string[] finalPaths = outputs
                .Select(fileName => Path.Combine(finalDirectory, fileName))
                .ToArray();
            return new JsonDatasetImportResult(manifest, finalDirectory, finalPaths[0])
            {
                BinaryFilePaths = finalPaths
            };
        }
        catch
        {
            if (Directory.Exists(stagingDirectory))
                Directory.Delete(stagingDirectory, recursive: true);
            throw;
        }
    }

    private static IEnumerable<string> EnumerateCandleFiles(string sourceDirectory)
        => Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.TopDirectoryOnly)
            .Where(file =>
                Path.GetFileName(file).Contains(".ohlcv-", StringComparison.OrdinalIgnoreCase) &&
                Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => Path.GetFileName(file), StringComparer.OrdinalIgnoreCase);

    private static bool IsNqFuturesDataset(string sourceDirectory)
    {
        string metadataPath = Path.Combine(sourceDirectory, "metadata.json");
        if (!File.Exists(metadataPath)) return false;

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(metadataPath));
            return document.RootElement.TryGetProperty("query", out JsonElement query) &&
                   query.TryGetProperty("symbols", out JsonElement symbols) &&
                   symbols.ValueKind == JsonValueKind.Array &&
                   symbols.EnumerateArray().Any(symbol =>
                       symbol.ValueKind == JsonValueKind.String &&
                       string.Equals(
                           symbol.GetString(),
                           "NQ.FUT",
                           StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryGetIntervalFromFileName(string path, out CandleIntervalSpec interval)
    {
        interval = default;
        string fileName = Path.GetFileName(path);
        int marker = fileName.LastIndexOf(".ohlcv-", StringComparison.OrdinalIgnoreCase);
        int extension = fileName.LastIndexOf(".json", StringComparison.OrdinalIgnoreCase);
        return marker >= 0 && extension > marker + 7 &&
               CandleIntervalSpec.TryParseSlug(fileName[(marker + 7)..extension], out interval);
    }

    private static string CreateUniqueId(string rootDirectory, string datasetName)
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

    private static uint ToYmd(long timestampNs)
    {
        long seconds = Math.DivRem(
            timestampNs,
            MarketData.Core.MarketDataFormat.NanosecondsPerSecond,
            out _);
        DateTimeOffset timestamp = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return checked((uint)(timestamp.Year * 10_000 + timestamp.Month * 100 + timestamp.Day));
    }
}

public sealed record LocalDatasetInfo(LocalDatasetManifest Manifest, string DirectoryPath)
{
    public IReadOnlyList<string> MboBinaryFilePaths => Directory.Exists(DirectoryPath)
        ? Directory.EnumerateFiles(
                DirectoryPath,
                "*.mbo.bin",
                SearchOption.TopDirectoryOnly)
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToArray()
        : [];

    public IReadOnlyList<string> Mbp10BinaryFilePaths => Directory.Exists(DirectoryPath)
        ? Directory.EnumerateFiles(
                DirectoryPath,
                "*.mbp-10.bin",
                SearchOption.TopDirectoryOnly)
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToArray()
        : [];

    public IReadOnlyList<string> TradesBinaryFilePaths => Directory.Exists(DirectoryPath)
        ? Directory.EnumerateFiles(
                DirectoryPath,
                "*.trades.bin",
                SearchOption.TopDirectoryOnly)
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToArray()
        : [];
}

public static class LocalDatasetCatalog
{
    public static bool Delete(string datasetsRootDirectory, string datasetDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetsRootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetDirectory);

        string rootPath = Path.GetFullPath(datasetsRootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string datasetPath = Path.GetFullPath(datasetDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string relativePath = Path.GetRelativePath(rootPath, datasetPath);
        if (relativePath is "." or ".." ||
            relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
            relativePath.Contains(Path.DirectorySeparatorChar) ||
            relativePath.Contains(Path.AltDirectorySeparatorChar))
        {
            throw new ArgumentException(
                "Only a direct child of the local datasets directory can be deleted.",
                nameof(datasetDirectory));
        }

        if (!Directory.Exists(datasetPath))
            return false;
        if (!File.Exists(Path.Combine(datasetPath, JsonDatasetImporter.ManifestFileName)))
        {
            throw new InvalidDataException(
                "The selected directory is not a managed local dataset.");
        }

        Directory.Delete(datasetPath, recursive: true);
        return true;
    }

    public static IReadOnlyList<LocalDatasetInfo> List(string datasetsRootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetsRootDirectory);
        string rootPath = Path.GetFullPath(datasetsRootDirectory);
        if (!Directory.Exists(rootPath)) return Array.Empty<LocalDatasetInfo>();

        var datasets = new List<LocalDatasetInfo>();
        foreach (string directory in Directory.EnumerateDirectories(rootPath))
        {
            string manifestPath = Path.Combine(directory, JsonDatasetImporter.ManifestFileName);
            if (!File.Exists(manifestPath)) continue;
            try
            {
                LocalDatasetManifest? manifest = JsonSerializer.Deserialize<LocalDatasetManifest>(
                    File.ReadAllText(manifestPath));
                if (manifest is not null &&
                    File.Exists(Path.Combine(directory, "_index.bin")) &&
                    Directory.EnumerateFiles(
                        directory,
                        $"*.ohlcv-{manifest.BaseIntervalSlug}.bin",
                        SearchOption.TopDirectoryOnly).Any())
                {
                    datasets.Add(new LocalDatasetInfo(manifest, directory));
                }
            }
            catch (JsonException)
            {
            }
        }

        return datasets
            .OrderBy(dataset => dataset.Manifest.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
