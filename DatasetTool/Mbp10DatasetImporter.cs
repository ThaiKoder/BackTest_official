using System.Globalization;
using System.Security.Cryptography;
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
    private const long NanosecondsPerSecond = MarketData.Core.MarketDataFormat.NanosecondsPerSecond;
    private const long PriceScale = MarketData.Core.MarketDataFormat.FixedPointScale;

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
        => BuildSourcePlan(sourceDirectory).Analysis;

    public static JsonDatasetImportResult ImportDirectory(
        string sourceDirectory,
        string datasetsRootDirectory,
        string datasetName,
        CancellationToken cancellationToken = default,
        IProgress<MarketDataImportProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetsRootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetName);
        SourcePlan plan = BuildSourcePlan(sourceDirectory);
        if (plan.Analysis.ImportableFilePaths.Count == 0)
        {
            throw new InvalidDataException(
                "The MBP-10 folder contains no complete JSON file ready to import.");
        }

        string rootPath = Path.GetFullPath(datasetsRootDirectory);
        Directory.CreateDirectory(rootPath);
        string id = CreateUniqueId(rootPath, datasetName);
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
            long totalSourceBytes = plan.Analysis.ImportableFilePaths
                .Sum(path => new FileInfo(path).Length);
            long completedSourceBytes = 0;
            Mbp10ImportTuning tuning = GetAutomaticTuning();

            for (int fileIndex = 0;
                 fileIndex < plan.Analysis.ImportableFilePaths.Count;
                 fileIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string sourceFile = plan.Analysis.ImportableFilePaths[fileIndex];
                string sourceName = Path.GetFileName(sourceFile);
                string mbpFileName = $"{Path.GetFileNameWithoutExtension(sourceFile)}.bin";
                string mbpPath = Path.Combine(stagingDirectory, mbpFileName);
                var candles = new SortedDictionary<long, CandleAccumulator>();

                long eventCount;
                string sourceHash;
                using (var writer = new Mbp10BinaryWriter(mbpPath))
                {
                    sourceHash = ParseJsonLines(
                        sourceFile,
                        writer,
                        candles,
                        ref primarySymbol,
                        plan.Analysis.UsesNqFrontContract,
                        tuning,
                        cancellationToken,
                        processedInFile => ReportProgress(
                            progress,
                            sourceName,
                            fileIndex,
                            plan.Analysis.ImportableFilePaths.Count,
                            completedSourceBytes + processedInFile,
                            totalSourceBytes));
                    writer.Complete();
                    eventCount = writer.Count;
                }

                VerifyImportedSource(sourceFile, sourceHash, plan.Expectations);
                completedSourceBytes += new FileInfo(sourceFile).Length;
                ReportProgress(
                    progress,
                    sourceName,
                    fileIndex,
                    plan.Analysis.ImportableFilePaths.Count,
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

                uint startYmd = ToYmd(candles.First().Key);
                uint endYmd = ToYmd(candles.Last().Key);
                string candleFileName =
                    $"glbx-mdp3-{startYmd}-{endYmd}.ohlcv-1s.bin";
                if (candleFileNames.Contains(candleFileName, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "Several MBP-10 files resolve to the same candle date range.");
                }

                WriteCandles(Path.Combine(stagingDirectory, candleFileName), candles);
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

            WriteIndex(Path.Combine(stagingDirectory, "_index.bin"), ranges);
            string[] incompleteFiles = plan.Analysis.IncompleteFileNames
                .Concat(plan.Analysis.MissingFileNames)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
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
                plan.Analysis.ImportableFilePaths.Count,
                ContractSelection: plan.Analysis.UsesNqFrontContract
                    ? "nq-quarterly-front-contract"
                    : "first-traded-symbol",
                SourceSchema: "mbp-10",
                PrimarySymbol: plan.Analysis.UsesNqFrontContract
                    ? "NQ front contract"
                    : primarySymbol,
                Mbp10EventCount: totalEventCount,
                Mbp10RecordSize: Mbp10BinaryFormat.RecordSize,
                IsPartial: plan.Analysis.IsPartial,
                IncompleteSourceFiles: incompleteFiles.Length > 0
                    ? incompleteFiles
                    : null,
                ImportWarnings: plan.Analysis.Warnings.Count > 0
                    ? [.. plan.Analysis.Warnings]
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
        => Directory.Exists(sourceDirectory)
            ? Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetFileName(path)
                    .EndsWith(".mbp-10.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            : [];

    private static SourcePlan BuildSourcePlan(string sourceDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        string sourcePath = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(sourcePath))
            throw new DirectoryNotFoundException(sourcePath);

        string[] presentFiles = EnumerateSourceFiles(sourcePath).ToArray();
        Dictionary<string, ManifestExpectation> expectations =
            ReadManifestExpectations(sourcePath);
        bool usesNq = ReadAndValidateMetadata(sourcePath);
        var importable = new List<string>();
        var incomplete = new List<string>();
        var missing = new List<string>();
        var warnings = new List<string>();

        if (expectations.Count == 0)
        {
            importable.AddRange(presentFiles);
            if (presentFiles.Length > 0)
            {
                warnings.Add(
                    "manifest.json is absent; source size and SHA-256 cannot be verified.");
            }
        }
        else
        {
            var presentByName = presentFiles.ToDictionary(
                path => Path.GetFileName(path)!,
                StringComparer.OrdinalIgnoreCase);
            foreach ((string fileName, ManifestExpectation expectation) in expectations
                         .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!presentByName.TryGetValue(fileName, out string? path))
                {
                    missing.Add(fileName);
                    continue;
                }

                long length = new FileInfo(path).Length;
                if (length == expectation.Size)
                    importable.Add(path);
                else
                    incomplete.Add(fileName);
            }

            string[] unexpected = presentByName.Keys
                .Where(name => !expectations.ContainsKey(name))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (unexpected.Length > 0)
            {
                warnings.Add(
                    $"{unexpected.Length} MBP-10 file(s) absent from manifest.json were ignored.");
            }
            if (incomplete.Count > 0)
            {
                warnings.Add(
                    $"{incomplete.Count} MBP-10 file(s) are still incomplete and were ignored.");
            }
            if (missing.Count > 0)
            {
                warnings.Add(
                    $"{missing.Count} MBP-10 file(s) listed by manifest.json are not present.");
            }
        }

        if (presentFiles.Length == 0 && expectations.Count == 0)
            throw new InvalidDataException("The folder contains no MBP-10 source.");

        var analysis = new Mbp10SourceAnalysis(
            importable,
            incomplete,
            missing,
            expectations.Count > 0 ? expectations.Count : presentFiles.Length,
            usesNq,
            warnings);
        return new SourcePlan(sourcePath, analysis, expectations);
    }

    private static Dictionary<string, ManifestExpectation> ReadManifestExpectations(
        string sourceDirectory)
    {
        var result = new Dictionary<string, ManifestExpectation>(
            StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(sourceDirectory, "manifest.json");
        if (!File.Exists(path)) return result;

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("files", out JsonElement files) ||
                files.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("manifest.json has no files array.");
            }

            foreach (JsonElement file in files.EnumerateArray())
            {
                string? name = file.GetProperty("filename").GetString();
                if (name is null ||
                    !name.EndsWith(".mbp-10.json", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                long size = file.GetProperty("size").GetInt64();
                if (size <= 0)
                    throw new InvalidDataException($"Invalid size for {name} in manifest.json.");
                string? hash = file.TryGetProperty("hash", out JsonElement hashElement)
                    ? NormalizeSha256(hashElement.GetString())
                    : null;
                result.Add(name, new ManifestExpectation(size, hash));
            }
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("manifest.json is invalid.", exception);
        }
        return result;
    }

    private static bool ReadAndValidateMetadata(string sourceDirectory)
    {
        string path = Path.Combine(sourceDirectory, "metadata.json");
        if (!File.Exists(path)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("query", out JsonElement query))
                throw new InvalidDataException("metadata.json has no query object.");
            if (query.TryGetProperty("schema", out JsonElement schema) &&
                !string.Equals(
                    schema.GetString(),
                    "mbp-10",
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("metadata.json does not describe MBP-10 data.");
            }
            return query.TryGetProperty("symbols", out JsonElement symbols) &&
                   symbols.ValueKind == JsonValueKind.Array &&
                   symbols.EnumerateArray().Any(symbol =>
                       string.Equals(
                           symbol.GetString(),
                           "NQ.FUT",
                           StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("metadata.json is invalid.", exception);
        }
    }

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

    private static void ReportProgress(
        IProgress<MarketDataImportProgress>? progress,
        string fileName,
        int zeroBasedFileIndex,
        int fileCount,
        long processedBytes,
        long totalBytes)
    {
        if (progress is null) return;
        long boundedBytes = Math.Clamp(processedBytes, 0, totalBytes);
        int percent = totalBytes > 0
            ? (int)Math.Clamp(boundedBytes * 100 / totalBytes, 0, 100)
            : 0;
        progress.Report(new MarketDataImportProgress(
            percent,
            fileName,
            zeroBasedFileIndex + 1,
            fileCount,
            boundedBytes,
            totalBytes));
    }

    private static string ParseJsonLines(
        string sourceFile,
        Mbp10BinaryWriter writer,
        SortedDictionary<long, CandleAccumulator> candles,
        ref string? primarySymbol,
        bool useNqFrontContract,
        Mbp10ImportTuning tuning,
        CancellationToken cancellationToken,
        Action<long> reportProcessedBytes)
    {
        const int InputBufferSize = 4 * 1024 * 1024;
        using var stream = new FileStream(
            sourceFile,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            InputBufferSize,
            FileOptions.SequentialScan);
        using SHA256 sha256 = SHA256.Create();
        using var hashingStream = new CryptoStream(stream, sha256, CryptoStreamMode.Read);
        using var reader = new StreamReader(
            hashingStream,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true,
            bufferSize: InputBufferSize);

        var lines = new string?[tuning.BatchSize];
        var lineNumbers = new int[tuning.BatchSize];
        var values = new Mbp10Event[tuning.BatchSize];
        var errors = new Exception?[tuning.BatchSize];
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = tuning.MaxDegreeOfParallelism,
            CancellationToken = cancellationToken
        };
        int lineNumber = 0;
        bool endOfFile = false;
        while (!endOfFile)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = 0;
            while (count < lines.Length)
            {
                string? line = reader.ReadLine();
                if (line is null)
                {
                    endOfFile = true;
                    break;
                }

                lineNumber++;
                if (string.IsNullOrWhiteSpace(line)) continue;
                lines[count] = line;
                lineNumbers[count] = lineNumber;
                count++;
            }

            if (count == 0) continue;

            Parallel.For(0, count, parallelOptions, index =>
            {
                try
                {
                    values[index] = ParseEvent(lines[index]!);
                }
                catch (Exception exception) when (
                    exception is JsonException or FormatException or OverflowException or
                    ArgumentException or InvalidOperationException or KeyNotFoundException)
                {
                    errors[index] = exception;
                }
            });

            for (int index = 0; index < count; index++)
            {
                if (errors[index] is { } error)
                {
                    throw new InvalidDataException(
                        $"Invalid MBP-10 JSON value at line {lineNumbers[index]} in " +
                        $"{Path.GetFileName(sourceFile)}: {error.Message}",
                        error);
                }

                Mbp10Event value = values[index];
                writer.Write(value);
                AddTradeToCandles(
                    value,
                    candles,
                    ref primarySymbol,
                    useNqFrontContract);
                lines[index] = null;
                values[index] = default;
                errors[index] = null;
            }
            reportProcessedBytes(stream.Position);
        }

        if (lineNumber == 0)
            throw new InvalidDataException($"{Path.GetFileName(sourceFile)} is empty.");
        return Convert.ToHexString(sha256.Hash ??
            throw new InvalidOperationException("The MBP-10 SHA-256 hash was not finalized."));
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
            ParseTimestamp(root.GetProperty("ts_recv")),
            ParseTimestamp(header.GetProperty("ts_event")),
            header.GetProperty("rtype").GetByte(),
            header.GetProperty("publisher_id").GetUInt16(),
            header.GetProperty("instrument_id").GetUInt32(),
            ParseCharacter(root.GetProperty("action"), "action"),
            ParseCharacter(root.GetProperty("side"), "side"),
            root.GetProperty("depth").GetByte(),
            ParsePrice(root.GetProperty("price")),
            root.GetProperty("size").GetUInt32(),
            root.GetProperty("flags").GetByte(),
            root.GetProperty("ts_in_delta").GetInt32(),
            root.GetProperty("sequence").GetUInt32(),
            root.GetProperty("symbol").GetString() ??
                throw new FormatException("symbol cannot be null."),
            levels);
    }

    private static long ParseTimestamp(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.Number => element.GetInt64(),
            JsonValueKind.String when long.TryParse(
                element.GetString(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out long value) => value,
            JsonValueKind.String => JsonToBinaryConverter.ParseIsoToEpochNs(
                element.GetString()!),
            _ => throw new FormatException("Timestamp must be Unix nanoseconds or ISO-8601.")
        };

    private static long? ParseNullablePrice(JsonElement element)
        => element.ValueKind == JsonValueKind.Null ? null : ParsePrice(element);

    private static long ParsePrice(JsonElement element)
    {
        string text = element.ValueKind == JsonValueKind.String
            ? element.GetString()!
            : element.GetRawText();
        decimal scaled = decimal.Parse(
            text,
            NumberStyles.Number,
            CultureInfo.InvariantCulture) * PriceScale;
        if (decimal.Truncate(scaled) != scaled)
            throw new FormatException($"Price {text} exceeds nanounit precision.");
        return checked((long)scaled);
    }

    private static char ParseCharacter(JsonElement element, string propertyName)
    {
        string? value = element.GetString();
        return value?.Length == 1
            ? value[0]
            : throw new FormatException($"{propertyName} must contain one character.");
    }

    private static void AddTradeToCandles(
        Mbp10Event value,
        SortedDictionary<long, CandleAccumulator> candles,
        ref string? primarySymbol,
        bool useNqFrontContract)
    {
        if (value.Action != 'T') return;
        bool selected;
        if (useNqFrontContract)
        {
            selected = string.Equals(
                value.Symbol,
                GetNqFrontSymbol(value.TsEventNs),
                StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            primarySymbol ??= value.Symbol;
            selected = string.Equals(value.Symbol, primarySymbol, StringComparison.Ordinal);
        }
        if (!selected) return;

        long bucket = Math.DivRem(value.TsEventNs, NanosecondsPerSecond, out _) *
                      NanosecondsPerSecond;
        if (candles.TryGetValue(bucket, out CandleAccumulator current))
            candles[bucket] = current.Add(value.Price, value.Size);
        else
            candles.Add(bucket, CandleAccumulator.Create(value.Price, value.Size));
    }

    private static string GetNqFrontSymbol(long timestampNs)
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

    private static void VerifyImportedSource(
        string sourceFile,
        string actualHash,
        IReadOnlyDictionary<string, ManifestExpectation> expectations)
    {
        string name = Path.GetFileName(sourceFile);
        if (!expectations.TryGetValue(name, out ManifestExpectation? expectation)) return;
        long actualSize = new FileInfo(sourceFile).Length;
        if (actualSize != expectation.Size)
        {
            throw new InvalidDataException(
                $"{name} changed size during import; wait for the download to finish.");
        }
        if (expectation.Sha256 is not null &&
            !string.Equals(actualHash, expectation.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{name} does not match its manifest SHA-256.");
        }
    }

    private static string? NormalizeSha256(string? hash)
    {
        if (string.IsNullOrWhiteSpace(hash)) return null;
        string value = hash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? hash[7..]
            : hash;
        if (value.Length != 64 || !value.All(Uri.IsHexDigit))
            throw new InvalidDataException("manifest.json contains an invalid SHA-256 hash.");
        return value.ToUpperInvariant();
    }

    private static void WriteCandles(
        string path,
        IReadOnlyDictionary<long, CandleAccumulator> candles)
    {
        using var writer = new BinaryWriter(File.Create(path), Encoding.UTF8, leaveOpen: false);
        foreach ((long timestamp, CandleAccumulator candle) in candles)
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

    private static void WriteIndex(
        string path,
        IReadOnlyList<(uint Start, uint End)> ranges)
    {
        using var writer = new BinaryWriter(File.Create(path), Encoding.UTF8, leaveOpen: false);
        foreach ((uint start, uint end) in ranges)
        {
            writer.Write(start);
            writer.Write(end);
        }
    }

    private static uint ToYmd(long timestampNs)
    {
        long seconds = Math.DivRem(timestampNs, NanosecondsPerSecond, out _);
        DateTimeOffset timestamp = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return checked((uint)(timestamp.Year * 10_000 + timestamp.Month * 100 + timestamp.Day));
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

    private readonly record struct CandleAccumulator(
        long Open,
        long High,
        long Low,
        long Close,
        uint Volume)
    {
        public static CandleAccumulator Create(long price, uint size)
            => new(price, price, price, price, size);

        public CandleAccumulator Add(long price, uint size)
        {
            ulong volume = (ulong)Volume + size;
            if (volume > uint.MaxValue)
                throw new OverflowException("Aggregated trade volume exceeds UInt32.");
            return new CandleAccumulator(
                Open,
                Math.Max(High, price),
                Math.Min(Low, price),
                price,
                (uint)volume);
        }
    }

    private sealed record ManifestExpectation(long Size, string? Sha256);

    private sealed record SourcePlan(
        string SourceDirectory,
        Mbp10SourceAnalysis Analysis,
        IReadOnlyDictionary<string, ManifestExpectation> Expectations);
}
