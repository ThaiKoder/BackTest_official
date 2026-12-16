using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DatasetTool;

/// <summary>Identifies one Databento line-delimited JSON schema (file suffix, metadata schema, label).</summary>
internal sealed record DatabentoSourceFormat(string FileSuffix, string Schema, string Label)
{
    public static readonly DatabentoSourceFormat Mbp10 = new(".mbp-10.json", "mbp-10", "MBP-10");
    public static readonly DatabentoSourceFormat Trades = new(".trades.json", "trades", "trades");
}

internal sealed record DatabentoManifestExpectation(long Size, string? Sha256);

/// <summary>Files of a Databento download that are complete, still downloading or missing.</summary>
internal sealed record DatabentoSourcePlan(
    string SourceDirectory,
    IReadOnlyList<string> ImportableFilePaths,
    IReadOnlyList<string> IncompleteFileNames,
    IReadOnlyList<string> MissingFileNames,
    int ExpectedFileCount,
    bool UsesNqFrontContract,
    IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, DatabentoManifestExpectation> Expectations)
{
    public bool IsPartial => IncompleteFileNames.Count > 0 || MissingFileNames.Count > 0;

    public string[] IncompleteOrMissingFileNames() => IncompleteFileNames
        .Concat(MissingFileNames)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToArray();
}

/// <summary>
/// Source planning, integrity checks and batched parallel parsing shared by the Databento
/// line-delimited JSON importers (MBP-10 and trades). <c>manifest.json</c> gives the expected
/// size and SHA-256 of each file, <c>metadata.json</c> the schema and the requested symbols,
/// <c>condition.json</c> the days Databento flags as degraded.
/// </summary>
internal static class DatabentoJsonSource
{
    private const long PriceScale = MarketData.Core.MarketDataFormat.FixedPointScale;

    public static IEnumerable<string> EnumerateSourceFiles(
        string sourceDirectory,
        DatabentoSourceFormat format)
        => Directory.Exists(sourceDirectory)
            ? Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetFileName(path)
                    .EndsWith(format.FileSuffix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            : [];

    public static DatabentoSourcePlan BuildPlan(string sourceDirectory, DatabentoSourceFormat format)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        string sourcePath = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(sourcePath))
            throw new DirectoryNotFoundException(sourcePath);

        string[] presentFiles = EnumerateSourceFiles(sourcePath, format).ToArray();
        Dictionary<string, DatabentoManifestExpectation> expectations =
            ReadManifestExpectations(sourcePath, format);
        bool usesNq = ReadAndValidateMetadata(sourcePath, format);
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
            foreach ((string fileName, DatabentoManifestExpectation expectation) in expectations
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

            int unexpected = presentByName.Keys.Count(name => !expectations.ContainsKey(name));
            if (unexpected > 0)
            {
                warnings.Add(
                    $"{unexpected} {format.Label} file(s) absent from manifest.json were ignored.");
            }
            if (incomplete.Count > 0)
            {
                warnings.Add(
                    $"{incomplete.Count} {format.Label} file(s) are still incomplete and were ignored.");
            }
            if (missing.Count > 0)
            {
                warnings.Add(
                    $"{missing.Count} {format.Label} file(s) listed by manifest.json are not present.");
            }
        }

        if (ReadUnavailableDays(sourcePath) is { Count: > 0 } unavailable)
        {
            warnings.Add(
                $"condition.json flags {unavailable.Count} day(s) as not fully available: " +
                string.Join(", ", unavailable) + ".");
        }

        if (presentFiles.Length == 0 && expectations.Count == 0)
            throw new InvalidDataException($"The folder contains no {format.Label} source.");

        return new DatabentoSourcePlan(
            sourcePath,
            importable,
            incomplete,
            missing,
            expectations.Count > 0 ? expectations.Count : presentFiles.Length,
            usesNq,
            warnings,
            expectations);
    }

    public static void VerifyImportedSource(
        string sourceFile,
        string actualHash,
        IReadOnlyDictionary<string, DatabentoManifestExpectation> expectations)
    {
        string name = Path.GetFileName(sourceFile);
        if (!expectations.TryGetValue(name, out DatabentoManifestExpectation? expectation)) return;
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

    /// <summary>
    /// Reads a JSON-lines file in batches, parses each batch in parallel and hands the records to
    /// <paramref name="consume"/> in file order. Returns the SHA-256 of the bytes read.
    /// </summary>
    public static string ReadJsonLines<TEvent>(
        string sourceFile,
        DatabentoSourceFormat format,
        Func<string, TEvent> parse,
        Action<TEvent> consume,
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
        var values = new TEvent[tuning.BatchSize];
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
                    values[index] = parse(lines[index]!);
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
                        $"Invalid {format.Label} JSON value at line {lineNumbers[index]} in " +
                        $"{Path.GetFileName(sourceFile)}: {error.Message}",
                        error);
                }

                consume(values[index]);
                lines[index] = null;
                values[index] = default!;
                errors[index] = null;
            }
            reportProcessedBytes(stream.Position);
        }

        if (lineNumber == 0)
            throw new InvalidDataException($"{Path.GetFileName(sourceFile)} is empty.");
        return Convert.ToHexString(sha256.Hash ??
            throw new InvalidOperationException($"The {format.Label} SHA-256 hash was not finalized."));
    }

    public static void ReportProgress(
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

    public static void WriteIndex(string path, IReadOnlyList<(uint Start, uint End)> ranges)
    {
        using var writer = new BinaryWriter(File.Create(path), Encoding.UTF8, leaveOpen: false);
        foreach ((uint start, uint end) in ranges)
        {
            writer.Write(start);
            writer.Write(end);
        }
    }

    public static long ParseTimestamp(JsonElement element)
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

    /// <summary>Parses a decimal price (<c>pretty_px</c> download) to fixed-point nanounits.</summary>
    public static long ParsePrice(JsonElement element)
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

    /// <summary>
    /// Parses a price written either as a decimal (<c>pretty_px: true</c>, always with a decimal
    /// point, e.g. <c>"28587.750000000"</c>) or as the raw integer of nanounits
    /// (<c>pretty_px: false</c>, e.g. <c>"28587750000000"</c>). Both give the same fixed-point value.
    /// </summary>
    public static long ParseFixedPointOrDecimalPrice(JsonElement element)
    {
        string text = element.ValueKind == JsonValueKind.String
            ? element.GetString()!
            : element.GetRawText();
        if (text.Contains('.') || text.Contains('e') || text.Contains('E'))
            return ParsePrice(element);
        return long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }

    public static char ParseCharacter(JsonElement element, string propertyName)
    {
        string? value = element.GetString();
        return value?.Length == 1
            ? value[0]
            : throw new FormatException($"{propertyName} must contain one character.");
    }

    private static Dictionary<string, DatabentoManifestExpectation> ReadManifestExpectations(
        string sourceDirectory,
        DatabentoSourceFormat format)
    {
        var result = new Dictionary<string, DatabentoManifestExpectation>(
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
                    !name.EndsWith(format.FileSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                long size = file.GetProperty("size").GetInt64();
                if (size <= 0)
                    throw new InvalidDataException($"Invalid size for {name} in manifest.json.");
                string? hash = file.TryGetProperty("hash", out JsonElement hashElement)
                    ? NormalizeSha256Strict(hashElement.GetString())
                    : null;
                result.Add(name, new DatabentoManifestExpectation(size, hash));
            }
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("manifest.json is invalid.", exception);
        }
        return result;
    }

    private static bool ReadAndValidateMetadata(string sourceDirectory, DatabentoSourceFormat format)
    {
        string path = Path.Combine(sourceDirectory, "metadata.json");
        if (!File.Exists(path)) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("query", out JsonElement query))
                throw new InvalidDataException("metadata.json has no query object.");
            if (query.TryGetProperty("schema", out JsonElement schema) &&
                !string.Equals(schema.GetString(), format.Schema, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"metadata.json does not describe {format.Label} data.");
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

    /// <summary>Days that <c>condition.json</c> does not mark as <c>available</c>, if the file exists.</summary>
    private static IReadOnlyList<string> ReadUnavailableDays(string sourceDirectory)
    {
        string path = Path.Combine(sourceDirectory, "condition.json");
        if (!File.Exists(path)) return [];
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("condition.json must contain an array.");
            return document.RootElement.EnumerateArray()
                .Where(day =>
                    day.TryGetProperty("condition", out JsonElement condition) &&
                    !string.Equals(condition.GetString(), "available", StringComparison.OrdinalIgnoreCase))
                .Select(day => day.TryGetProperty("date", out JsonElement date)
                    ? date.GetString() ?? "?"
                    : "?")
                .OrderBy(day => day, StringComparer.Ordinal)
                .ToArray();
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("condition.json is invalid.", exception);
        }
    }

    private static string? NormalizeSha256Strict(string? hash)
    {
        if (string.IsNullOrWhiteSpace(hash)) return null;
        string? value = DatasetImportUtilities.NormalizeSha256(hash);
        if (value is null)
            throw new InvalidDataException("manifest.json contains an invalid SHA-256 hash.");
        return value;
    }
}
