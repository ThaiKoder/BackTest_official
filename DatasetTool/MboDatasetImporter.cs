using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DatasetTool;

public enum MarketDataSourceKind
{
    OhlcvJson,
    MboJson,
    Mbp10Json
}

public sealed record MarketDataImportProgress(
    int Percent,
    string FileName,
    int FileNumber,
    int FileCount,
    long ProcessedBytes,
    long TotalBytes);

public static class LocalMarketDataImporter
{
    public static bool TryDetectSource(
        string sourceDirectory,
        out MarketDataSourceKind kind,
        out CandleIntervalSpec interval)
    {
        kind = default;
        interval = default;
        if (!Directory.Exists(sourceDirectory)) return false;

        bool hasMbo = MboDatasetImporter.EnumerateSourceFiles(sourceDirectory).Any();
        bool hasMbp10 = Mbp10DatasetImporter.EnumerateSourceFiles(sourceDirectory).Any();
        bool hasOhlcv = JsonDatasetImporter.TryDetectDirectoryInterval(
            sourceDirectory,
            out CandleIntervalSpec ohlcvInterval);
        if ((hasMbo ? 1 : 0) + (hasMbp10 ? 1 : 0) + (hasOhlcv ? 1 : 0) != 1)
            return false;

        if (hasMbo)
        {
            kind = MarketDataSourceKind.MboJson;
            interval = CandleIntervalSpec.Create(1);
        }
        else if (hasMbp10)
        {
            kind = MarketDataSourceKind.Mbp10Json;
            interval = CandleIntervalSpec.Create(1);
        }
        else
        {
            kind = MarketDataSourceKind.OhlcvJson;
            interval = ohlcvInterval;
        }
        return true;
    }

    public static Task<JsonDatasetImportResult> ImportDirectoryAsync(
        string sourceDirectory,
        string datasetsRootDirectory,
        string datasetName,
        CandleIntervalSpec ohlcvInterval,
        CancellationToken cancellationToken = default,
        IProgress<MarketDataImportProgress>? progress = null)
        => Task.Run(
            () => ImportDirectory(
                sourceDirectory,
                datasetsRootDirectory,
                datasetName,
                ohlcvInterval,
                cancellationToken,
                progress),
            cancellationToken);

    public static JsonDatasetImportResult ImportDirectory(
        string sourceDirectory,
        string datasetsRootDirectory,
        string datasetName,
        CandleIntervalSpec ohlcvInterval,
        CancellationToken cancellationToken = default,
        IProgress<MarketDataImportProgress>? progress = null)
    {
        if (!TryDetectSource(sourceDirectory, out MarketDataSourceKind kind, out _))
        {
            throw new InvalidDataException(
                "The folder must contain exactly one supported source type: " +
                "OHLCV JSON, MBO JSON, or MBP-10 JSON.");
        }

        return kind switch
        {
            MarketDataSourceKind.MboJson => MboDatasetImporter.ImportDirectory(
                sourceDirectory,
                datasetsRootDirectory,
                datasetName,
                cancellationToken),
            MarketDataSourceKind.Mbp10Json => Mbp10DatasetImporter.ImportDirectory(
                sourceDirectory,
                datasetsRootDirectory,
                datasetName,
                cancellationToken,
                progress),
            _ => JsonDatasetImporter.ImportDirectory(
                sourceDirectory,
                datasetsRootDirectory,
                datasetName,
                ohlcvInterval,
                cancellationToken)
        };
    }
}

public static class MboDatasetImporter
{
    private const long NanosecondsPerSecond = MarketData.Core.MarketDataFormat.NanosecondsPerSecond;
    public static Task<JsonDatasetImportResult> ImportDirectoryAsync(
        string sourceDirectory,
        string datasetsRootDirectory,
        string datasetName,
        CancellationToken cancellationToken = default)
        => Task.Run(
            () => ImportDirectory(
                sourceDirectory,
                datasetsRootDirectory,
                datasetName,
                cancellationToken),
            cancellationToken);

    public static JsonDatasetImportResult ImportDirectory(
        string sourceDirectory,
        string datasetsRootDirectory,
        string datasetName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetsRootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(datasetName);
        string sourcePath = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(sourcePath))
            throw new DirectoryNotFoundException(sourcePath);

        string[] sourceFiles = EnumerateSourceFiles(sourcePath).ToArray();
        if (sourceFiles.Length == 0)
            throw new InvalidDataException(
                "The selected folder contains no *.mbo.json file.");

        string rootPath = Path.GetFullPath(datasetsRootDirectory);
        Directory.CreateDirectory(rootPath);
        string id = CreateUniqueId(rootPath, datasetName);
        string finalDirectory = Path.Combine(rootPath, id);
        string stagingDirectory = Path.Combine(rootPath, $".{id}.{Guid.NewGuid():N}.tmp");
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            var candleFileNames = new List<string>(sourceFiles.Length);
            var mboFileNames = new List<string>(sourceFiles.Length);
            var ranges = new List<(uint Start, uint End)>(sourceFiles.Length);
            var sourceHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            long totalEventCount = 0;
            long totalCandleCount = 0;
            string? primarySymbol = null;
            long? previousLastCandleTimestamp = null;
            bool useNqFrontContract = IsNqFuturesDataset(sourcePath);

            for (int fileIndex = 0; fileIndex < sourceFiles.Length; fileIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string sourceFile = sourceFiles[fileIndex];
                string sourceStem = Path.GetFileNameWithoutExtension(sourceFile);
                string mboFileName = $"{sourceStem}.bin";
                string mboPath = Path.Combine(stagingDirectory, mboFileName);
                var candles = new SortedDictionary<long, CandleAccumulator>();

                using (var eventWriter = new MboBinaryWriter(mboPath))
                {
                    string sourceHash = ParseJson(
                        sourceFile,
                        eventWriter,
                        candles,
                        ref primarySymbol,
                        useNqFrontContract,
                        cancellationToken);
                    sourceHashes[Path.GetFileName(sourceFile)] = sourceHash;
                    eventWriter.Complete();
                    totalEventCount += eventWriter.Count;
                }

                mboFileNames.Add(mboFileName);
                if (candles.Count == 0) continue;

                uint startYmd = ToYmd(candles.First().Key);
                uint endYmd = ToYmd(candles.Last().Key);
                if (previousLastCandleTimestamp.HasValue &&
                    candles.First().Key <= previousLastCandleTimestamp.Value)
                {
                    throw new InvalidDataException(
                        $"{Path.GetFileName(sourceFile)} overlaps or precedes the previous MBO file.");
                }
                string candleFileName =
                    $"glbx-mdp3-{startYmd}-{endYmd}.ohlcv-1s.bin";
                if (candleFileNames.Contains(candleFileName, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "Several MBO files resolve to the same candle date range. " +
                        "Split or merge the source files before importing.");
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
                    "The MBO source contains no usable trade event for the chart.");
            }

            using (var indexWriter = new BinaryWriter(
                       File.Create(Path.Combine(stagingDirectory, "_index.bin")),
                       Encoding.UTF8,
                       leaveOpen: false))
            {
                foreach ((uint start, uint end) in ranges)
                {
                    indexWriter.Write(start);
                    indexWriter.Write(end);
                }
            }

            MboSourceVerification verification = VerifySourceCompleteness(
                sourcePath,
                sourceFiles,
                totalEventCount,
                sourceHashes);

            var manifest = new LocalDatasetManifest(
                id,
                datasetName.Trim(),
                Path.GetFileName(sourcePath),
                1,
                "1s",
                "1 second",
                ranges[0].Start,
                ranges[^1].End,
                totalCandleCount,
                DateTimeOffset.UtcNow,
                sourceFiles.Length,
                ContractSelection: useNqFrontContract
                    ? "nq-quarterly-front-contract"
                    : "first-traded-symbol",
                SourceSchema: "mbo",
                PrimarySymbol: useNqFrontContract ? "NQ front contract" : primarySymbol,
                MboEventCount: totalEventCount,
                MboRecordSize: MboBinaryFormat.RecordSize,
                IsPartial: verification.IncompleteFiles.Length > 0,
                IncompleteSourceFiles: verification.IncompleteFiles.Length > 0
                    ? verification.IncompleteFiles
                    : null,
                SourceRecordLimit: verification.RecordLimit,
                ImportWarnings: verification.Warnings.Length > 0
                    ? verification.Warnings
                    : null);
            File.WriteAllText(
                Path.Combine(stagingDirectory, JsonDatasetImporter.ManifestFileName),
                JsonSerializer.Serialize(
                    manifest,
                    new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(stagingDirectory, finalDirectory);
            string[] finalCandlePaths = candleFileNames
                .Select(fileName => Path.Combine(finalDirectory, fileName))
                .ToArray();
            string[] finalMboPaths = mboFileNames
                .Select(fileName => Path.Combine(finalDirectory, fileName))
                .ToArray();
            return new JsonDatasetImportResult(
                manifest,
                finalDirectory,
                finalCandlePaths[0])
            {
                BinaryFilePaths = finalCandlePaths,
                MboBinaryFilePaths = finalMboPaths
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
        => Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.TopDirectoryOnly)
            .Where(path => Path.GetFileName(path).EndsWith(
                ".mbo.json",
                StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

    private static bool IsNqFuturesDataset(string sourceDirectory)
    {
        string metadataPath = Path.Combine(sourceDirectory, "metadata.json");
        if (!File.Exists(metadataPath)) return false;
        try
        {
            using JsonDocument metadata = JsonDocument.Parse(File.ReadAllText(metadataPath));
            return metadata.RootElement.TryGetProperty("query", out JsonElement query) &&
                   query.TryGetProperty("symbols", out JsonElement symbols) &&
                   symbols.ValueKind == JsonValueKind.Array &&
                   symbols.EnumerateArray().Any(symbol =>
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

    private static MboSourceVerification VerifySourceCompleteness(
        string sourceDirectory,
        IReadOnlyList<string> sourceFiles,
        long totalEventCount,
        IReadOnlyDictionary<string, string> sourceHashes)
    {
        var incomplete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        long? recordLimit = null;

        string metadataPath = Path.Combine(sourceDirectory, "metadata.json");
        if (File.Exists(metadataPath))
        {
            try
            {
                using JsonDocument metadata = JsonDocument.Parse(File.ReadAllText(metadataPath));
                if (metadata.RootElement.TryGetProperty("query", out JsonElement query) &&
                    query.TryGetProperty("limit", out JsonElement limitElement) &&
                    TryGetPositiveInt64(limitElement, out long limit))
                {
                    recordLimit = limit;
                    if (totalEventCount >= limit)
                    {
                        foreach (string sourceFile in sourceFiles)
                            incomplete.Add(Path.GetFileName(sourceFile));
                        warnings.Add(
                            $"The source reached the metadata query limit of {limit:N0} records; " +
                            "additional MBO events may be absent.");
                    }
                }
            }
            catch (JsonException exception)
            {
                foreach (string sourceFile in sourceFiles)
                    incomplete.Add(Path.GetFileName(sourceFile));
                warnings.Add($"metadata.json could not be verified: {exception.Message}");
            }
        }

        string manifestPath = Path.Combine(sourceDirectory, "manifest.json");
        if (File.Exists(manifestPath))
        {
            try
            {
                using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
                if (manifest.RootElement.TryGetProperty("files", out JsonElement files) &&
                    files.ValueKind == JsonValueKind.Array)
                {
                    var expectedFiles = new Dictionary<string, ManifestFileExpectation>(
                        StringComparer.OrdinalIgnoreCase);
                    foreach (JsonElement file in files.EnumerateArray())
                    {
                        if (!file.TryGetProperty("filename", out JsonElement nameElement) ||
                            !file.TryGetProperty("size", out JsonElement sizeElement) ||
                            nameElement.GetString() is not { Length: > 0 } name ||
                            !sizeElement.TryGetInt64(out long size))
                        {
                            continue;
                        }
                        string? hash = file.TryGetProperty("hash", out JsonElement hashElement)
                            ? hashElement.GetString()
                            : null;
                        expectedFiles[name] = new ManifestFileExpectation(size, hash);
                    }

                    foreach (string sourceFile in sourceFiles)
                    {
                        string fileName = Path.GetFileName(sourceFile);
                        if (!expectedFiles.TryGetValue(
                                fileName,
                                out ManifestFileExpectation? expectation))
                        {
                            incomplete.Add(fileName);
                            warnings.Add(
                                $"{fileName} is not listed in manifest.json; source completeness " +
                                "cannot be verified.");
                        }
                        else
                        {
                            long actualSize = new FileInfo(sourceFile).Length;
                            if (actualSize != expectation.Size)
                            {
                                incomplete.Add(fileName);
                                warnings.Add(
                                    $"{fileName} size is {actualSize:N0} bytes, but manifest.json " +
                                    $"declares {expectation.Size:N0} bytes.");
                            }
                            else if (NormalizeSha256(expectation.Hash) is { } expectedHash &&
                                     (!sourceHashes.TryGetValue(fileName, out string? actualHash) ||
                                      !string.Equals(
                                          actualHash,
                                          expectedHash,
                                          StringComparison.OrdinalIgnoreCase)))
                            {
                                incomplete.Add(fileName);
                                warnings.Add(
                                    $"{fileName} SHA-256 does not match manifest.json; the source " +
                                    "may be incomplete or altered.");
                            }
                        }
                    }
                }
            }
            catch (JsonException exception)
            {
                foreach (string sourceFile in sourceFiles)
                    incomplete.Add(Path.GetFileName(sourceFile));
                warnings.Add($"manifest.json could not be verified: {exception.Message}");
            }
        }

        string[] orderedIncomplete = sourceFiles
            .Select(path => Path.GetFileName(path)!)
            .Where(incomplete.Contains)
            .ToArray();
        return new MboSourceVerification(orderedIncomplete, recordLimit, [.. warnings]);
    }

    private static bool TryGetPositiveInt64(JsonElement element, out long value)
    {
        bool parsed = element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetInt64(out value),
            JsonValueKind.String => long.TryParse(
                element.GetString(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out value),
            _ => AssignZero(out value)
        };
        return parsed && value > 0;
    }

    private static bool AssignZero(out long value)
    {
        value = 0;
        return false;
    }

    private static string? NormalizeSha256(string? hash)
    {
        if (string.IsNullOrWhiteSpace(hash)) return null;
        string value = hash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? hash[7..]
            : hash;
        return value.Length == 64 && value.All(Uri.IsHexDigit)
            ? value
            : null;
    }

    private static string ParseJson(
        string sourceFile,
        MboBinaryWriter writer,
        SortedDictionary<long, CandleAccumulator> candles,
        ref string? primarySymbol,
        bool useNqFrontContract,
        CancellationToken cancellationToken)
    {
        using var stream = new FileStream(
            sourceFile,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            FileOptions.SequentialScan);
        using SHA256 sha256 = SHA256.Create();
        using var hashingStream = new CryptoStream(stream, sha256, CryptoStreamMode.Read);
        using var reader = new StreamReader(
            hashingStream,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true,
            bufferSize: 1024 * 1024);

        int lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            if ((lineNumber & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            try
            {
                MboEvent mboEvent = ParseJsonEvent(line);
                writer.Write(mboEvent);
                AddTradeToCandles(
                    mboEvent,
                    candles,
                    ref primarySymbol,
                    useNqFrontContract);
            }
            catch (Exception exception) when (
                exception is JsonException or FormatException or OverflowException or
                ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                throw new InvalidDataException(
                    $"Invalid MBO JSON value at line {lineNumber} in " +
                    $"{Path.GetFileName(sourceFile)}: {exception.Message}",
                    exception);
            }
        }

        if (lineNumber == 0)
            throw new InvalidDataException($"{Path.GetFileName(sourceFile)} is empty.");
        return Convert.ToHexString(sha256.Hash ??
            throw new InvalidOperationException("The MBO SHA-256 hash was not finalized."));
    }

    private static MboEvent ParseJsonEvent(string line)
    {
        using JsonDocument document = JsonDocument.Parse(line);
        JsonElement root = document.RootElement;
        JsonElement header = root.GetProperty("hd");
        return new MboEvent(
            CvdEventNormalizer.ParseTimestamp(root.GetProperty("ts_recv")),
            CvdEventNormalizer.ParseTimestamp(header.GetProperty("ts_event")),
            header.GetProperty("rtype").GetByte(),
            header.GetProperty("publisher_id").GetUInt16(),
            header.GetProperty("instrument_id").GetUInt32(),
            ParseJsonCharacter(root.GetProperty("action"), "action"),
            ParseJsonCharacter(root.GetProperty("side"), "side"),
            ParseJsonInt64(root.GetProperty("price")),
            root.GetProperty("size").GetUInt32(),
            root.GetProperty("channel_id").GetByte(),
            ParseJsonUInt64(root.GetProperty("order_id")),
            root.GetProperty("flags").GetByte(),
            root.GetProperty("ts_in_delta").GetInt32(),
            root.GetProperty("sequence").GetUInt32(),
            root.GetProperty("symbol").GetString() ??
                throw new FormatException("symbol cannot be null."));
    }

    private static long ParseJsonInt64(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.Number => element.GetInt64(),
            JsonValueKind.String => long.Parse(
                element.GetString()!,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture),
            _ => throw new FormatException($"Expected Int64, got {element.ValueKind}.")
        };

    private static ulong ParseJsonUInt64(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.Number => element.GetUInt64(),
            JsonValueKind.String => ulong.Parse(
                element.GetString()!,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture),
            _ => throw new FormatException($"Expected UInt64, got {element.ValueKind}.")
        };

    private static char ParseJsonCharacter(JsonElement element, string property)
    {
        string? value = element.GetString();
        return value?.Length == 1
            ? value[0]
            : throw new FormatException($"{property} must contain one character.");
    }

    private static void AddTradeToCandles(
        MboEvent mboEvent,
        SortedDictionary<long, CandleAccumulator> candles,
        ref string? primarySymbol,
        bool useNqFrontContract)
    {
        if (mboEvent.Action != 'T') return;
        bool selected;
        if (useNqFrontContract)
        {
            selected = string.Equals(
                mboEvent.Symbol,
                GetNqFrontSymbol(mboEvent.TsEventNs),
                StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            primarySymbol ??= mboEvent.Symbol;
            selected = string.Equals(
                mboEvent.Symbol,
                primarySymbol,
                StringComparison.Ordinal);
        }
        if (!selected) return;

        long bucket = Math.DivRem(
            mboEvent.TsEventNs,
            NanosecondsPerSecond,
            out _) * NanosecondsPerSecond;
        if (candles.TryGetValue(bucket, out CandleAccumulator current))
            candles[bucket] = current.Add(mboEvent.Price, mboEvent.Size);
        else
            candles.Add(bucket, CandleAccumulator.Create(mboEvent.Price, mboEvent.Size));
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

    private sealed record MboSourceVerification(
        string[] IncompleteFiles,
        long? RecordLimit,
        string[] Warnings);

    private sealed record ManifestFileExpectation(long Size, string? Hash);
}
