using System.Text;

namespace DatasetTool;

public readonly record struct TimeframeSpec(int Minutes, string Slug, string DisplayName)
{
    public const int MinimumMinutes = 1;
    public const int MaximumMinutes = 10_080;

    public static TimeframeSpec Create(int minutes)
    {
        if (minutes < MinimumMinutes || minutes > MaximumMinutes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(minutes),
                minutes,
                $"Timeframe must be between {MinimumMinutes} and {MaximumMinutes} minutes.");
        }

        CandleIntervalSpec interval = CandleIntervalSpec.Create(checked(minutes * 60));
        return new TimeframeSpec(minutes, interval.Slug, interval.DisplayName);
    }

    public static bool TryParseSlug(string? slug, out TimeframeSpec timeframe)
    {
        timeframe = default;
        if (string.IsNullOrWhiteSpace(slug) || slug.Length < 2)
            return false;

        int multiplier = slug[^1] switch
        {
            'm' => 1,
            'h' => 60,
            'd' => 1_440,
            _ => 0
        };
        if (multiplier == 0 ||
            !int.TryParse(slug[..^1], out int value) ||
            value <= 0)
        {
            return false;
        }

        try
        {
            timeframe = Create(checked(value * multiplier));
            return string.Equals(timeframe.Slug, slug, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (
            exception is ArgumentOutOfRangeException or OverflowException)
        {
            return false;
        }
    }
}

public sealed record TimeframeConversionProgress(
    int ProcessedFiles,
    int TotalFiles,
    string CurrentFile,
    int Percent);

public sealed record TimeframeConversionResult(
    TimeframeSpec Timeframe,
    string OutputDirectory,
    long CandleCount);

public static class BinaryTimeframeConverter
{
    private const long NanosecondsPerMinute = MarketData.Core.MarketDataFormat.NanosecondsPerMinute;

    public static IReadOnlyList<TimeframeSpec> SuggestedTimeframes { get; } =
    [
        TimeframeSpec.Create(3),
        TimeframeSpec.Create(5),
        TimeframeSpec.Create(10),
        TimeframeSpec.Create(15),
        TimeframeSpec.Create(30),
        TimeframeSpec.Create(60),
        TimeframeSpec.Create(120),
        TimeframeSpec.Create(240),
        TimeframeSpec.Create(1_440)
    ];

    public static Task<IReadOnlyList<TimeframeConversionResult>> ConvertAsync(
        string sourceDirectory,
        string outputRootDirectory,
        IEnumerable<int> timeframeMinutes,
        IProgress<TimeframeConversionProgress>? progress = null,
        CancellationToken cancellationToken = default)
        => Task.Run(
            () => Convert(
                sourceDirectory,
                outputRootDirectory,
                timeframeMinutes,
                progress,
                cancellationToken),
            cancellationToken);

    public static Task<IReadOnlyList<TimeframeConversionResult>> ConvertFromSourceAsync(
        string sourceDirectory,
        string outputRootDirectory,
        CandleIntervalSpec sourceInterval,
        IEnumerable<int> timeframeMinutes,
        IProgress<TimeframeConversionProgress>? progress = null,
        CancellationToken cancellationToken = default)
        => Task.Run(
            () => ConvertFromSource(
                sourceDirectory,
                outputRootDirectory,
                sourceInterval,
                timeframeMinutes,
                progress,
                cancellationToken),
            cancellationToken);

    public static IReadOnlyList<TimeframeConversionResult> Convert(
        string sourceDirectory,
        string outputRootDirectory,
        IEnumerable<int> timeframeMinutes,
        IProgress<TimeframeConversionProgress>? progress = null,
        CancellationToken cancellationToken = default)
        => ConvertFromSource(
            sourceDirectory,
            outputRootDirectory,
            CandleIntervalSpec.Create(60),
            timeframeMinutes,
            progress,
            cancellationToken);

    public static IReadOnlyList<TimeframeConversionResult> ConvertFromSource(
        string sourceDirectory,
        string outputRootDirectory,
        CandleIntervalSpec sourceInterval,
        IEnumerable<int> timeframeMinutes,
        IProgress<TimeframeConversionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRootDirectory);
        ArgumentNullException.ThrowIfNull(timeframeMinutes);

        string sourcePath = Path.GetFullPath(sourceDirectory);
        string outputRootPath = Path.GetFullPath(outputRootDirectory);
        if (!Directory.Exists(sourcePath))
            throw new DirectoryNotFoundException(sourcePath);

        string indexPath = Path.Combine(sourcePath, "_index.bin");
        if (!File.Exists(indexPath))
            throw new FileNotFoundException("The source candle index is missing.", indexPath);

        TimeframeSpec[] selected = timeframeMinutes
            .Distinct()
            .Select(TimeframeSpec.Create)
            .OrderBy(spec => spec.Minutes)
            .ToArray();

        if (selected.Length == 0)
            throw new ArgumentException("At least one timeframe must be selected.", nameof(timeframeMinutes));

        foreach (TimeframeSpec timeframe in selected)
        {
            int targetSeconds = checked(timeframe.Minutes * 60);
            if (targetSeconds <= sourceInterval.Seconds ||
                targetSeconds % sourceInterval.Seconds != 0)
            {
                throw new ArgumentException(
                    $"{timeframe.DisplayName} must be greater than and divisible by the source interval {sourceInterval.DisplayName}.",
                    nameof(timeframeMinutes));
            }
        }

        string sourceSuffix = $".ohlcv-{sourceInterval.Slug}.bin";

        string[] sourceFiles = Directory
            .EnumerateFiles(sourcePath, $"*{sourceSuffix}", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (sourceFiles.Length == 0)
            throw new InvalidOperationException(
                $"No {sourceInterval.DisplayName} binary candle file was found.");

        var targets = selected
            .Select(spec => new ConversionTarget(
                spec,
                outputRootPath,
                sourceFiles,
                sourceSuffix))
            .ToArray();

        long? lastTimestamp = null;

        try
        {
            foreach (ConversionTarget target in targets)
                target.Prepare();

            for (int fileIndex = 0; fileIndex < sourceFiles.Length; fileIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string sourceFile = sourceFiles[fileIndex];

                using var binary = new Binary(sourceFile);
                for (long candleIndex = 0; candleIndex < binary.CandleCount; candleIndex++)
                {
                    if ((candleIndex & 0xFFF) == 0)
                        cancellationToken.ThrowIfCancellationRequested();

                    binary.GetCandle(
                        candleIndex,
                        out long timestamp,
                        out long open,
                        out long high,
                        out long low,
                        out long close,
                        out uint volume,
                        out byte symbol);

                    if (lastTimestamp.HasValue)
                    {
                        if (timestamp < lastTimestamp.Value)
                        {
                            throw new InvalidDataException(
                                $"Candle timestamps are not ordered in {Path.GetFileName(sourceFile)}.");
                        }

                        if (timestamp == lastTimestamp.Value)
                            continue;
                    }

                    lastTimestamp = timestamp;
                    foreach (ConversionTarget target in targets)
                    {
                        target.Add(
                            fileIndex,
                            timestamp,
                            open,
                            high,
                            low,
                            close,
                            volume,
                            symbol);
                    }
                }

                int processed = fileIndex + 1;
                progress?.Report(new TimeframeConversionProgress(
                    processed,
                    sourceFiles.Length,
                    Path.GetFileName(sourceFile),
                    (int)((long)processed * 100 / sourceFiles.Length)));
            }

            foreach (ConversionTarget target in targets)
                target.Complete(indexPath);

            return targets
                .Select(target => new TimeframeConversionResult(
                    target.Spec,
                    target.OutputDirectory,
                    target.CandleCount))
                .ToArray();
        }
        catch
        {
            foreach (ConversionTarget target in targets)
                target.Abort();
            throw;
        }
        finally
        {
            foreach (ConversionTarget target in targets)
                target.Dispose();
        }
    }

    private sealed class ConversionTarget : IDisposable
    {
        private readonly long _intervalNs;
        private readonly OutputFile[] _outputs;
        private readonly long[] _fileCandleCounts;
        private BinaryWriter? _writer;
        private int _writerFileIndex = -1;

        private bool _hasBucket;
        private int _bucketFileIndex;
        private long _bucketTimestamp;
        private long _open;
        private long _high;
        private long _low;
        private long _close;
        private ulong _volume;
        private byte _symbol;

        public ConversionTarget(
            TimeframeSpec spec,
            string outputRootDirectory,
            IReadOnlyList<string> sourceFiles,
            string sourceSuffix)
        {
            Spec = spec;
            _intervalNs = checked(spec.Minutes * NanosecondsPerMinute);
            OutputDirectory = Path.Combine(outputRootDirectory, spec.Slug);
            _outputs = sourceFiles
                .Select(sourceFile =>
                {
                    string sourceName = Path.GetFileName(sourceFile);
                    string stem = sourceName[..^sourceSuffix.Length];
                    string finalPath = Path.Combine(
                        OutputDirectory,
                        $"{stem}.ohlcv-{spec.Slug}.bin");
                    return new OutputFile(finalPath, finalPath + ".tmp");
                })
                .ToArray();
            _fileCandleCounts = new long[_outputs.Length];
        }

        public TimeframeSpec Spec { get; }
        public string OutputDirectory { get; }
        public long CandleCount { get; private set; }

        public void Prepare()
        {
            Directory.CreateDirectory(OutputDirectory);
            foreach (OutputFile output in _outputs)
            {
                if (File.Exists(output.TemporaryPath))
                    File.Delete(output.TemporaryPath);
            }
        }

        public void Add(
            int sourceFileIndex,
            long timestamp,
            long open,
            long high,
            long low,
            long close,
            uint volume,
            byte symbol)
        {
            long alignedTimestamp = timestamp - timestamp % _intervalNs;
            if (!_hasBucket)
            {
                StartBucket(
                    sourceFileIndex,
                    alignedTimestamp,
                    open,
                    high,
                    low,
                    close,
                    volume,
                    symbol);
                return;
            }

            if (alignedTimestamp != _bucketTimestamp)
            {
                FlushBucket();
                StartBucket(
                    sourceFileIndex,
                    alignedTimestamp,
                    open,
                    high,
                    low,
                    close,
                    volume,
                    symbol);
                return;
            }

            _high = Math.Max(_high, high);
            _low = Math.Min(_low, low);
            _close = close;
            _volume = checked(_volume + volume);
            _symbol = symbol;
        }

        public void Complete(string sourceIndexPath)
        {
            FlushBucket();
            CloseWriter();

            string indexTemporaryPath = Path.Combine(OutputDirectory, "_index.bin.tmp");
            var (starts, ends) = JsonToBinaryIndex.LoadAll(sourceIndexPath);
            if (starts.Length != _outputs.Length)
            {
                throw new InvalidDataException(
                    "The source index does not match the number of 1-minute candle files.");
            }

            using (var indexWriter = new BinaryWriter(
                       File.Create(indexTemporaryPath),
                       Encoding.UTF8,
                       leaveOpen: false))
            {
                for (int index = 0; index < _outputs.Length; index++)
                {
                    if (_fileCandleCounts[index] == 0)
                        continue;

                    indexWriter.Write(starts[index]);
                    indexWriter.Write(ends[index]);
                }
            }

            for (int index = 0; index < _outputs.Length; index++)
            {
                OutputFile output = _outputs[index];
                if (_fileCandleCounts[index] > 0)
                    File.Move(output.TemporaryPath, output.FinalPath, overwrite: true);
            }

            File.Move(
                indexTemporaryPath,
                Path.Combine(OutputDirectory, "_index.bin"),
                overwrite: true);

            for (int index = 0; index < _outputs.Length; index++)
            {
                if (_fileCandleCounts[index] == 0)
                    TryDelete(_outputs[index].FinalPath);
            }
        }

        public void Abort()
        {
            CloseWriter();
            foreach (OutputFile output in _outputs)
            {
                TryDelete(output.TemporaryPath);
            }

            TryDelete(Path.Combine(OutputDirectory, "_index.bin.tmp"));
        }

        private void StartBucket(
            int sourceFileIndex,
            long timestamp,
            long open,
            long high,
            long low,
            long close,
            uint volume,
            byte symbol)
        {
            _hasBucket = true;
            _bucketFileIndex = sourceFileIndex;
            _bucketTimestamp = timestamp;
            _open = open;
            _high = high;
            _low = low;
            _close = close;
            _volume = volume;
            _symbol = symbol;
        }

        private void FlushBucket()
        {
            if (!_hasBucket)
                return;

            if (_volume > uint.MaxValue)
                throw new InvalidDataException(
                    $"Aggregated volume exceeds UInt32 for {Spec.DisplayName} at {_bucketTimestamp}.");

            EnsureWriter(_bucketFileIndex);
            _writer!.Write(_bucketTimestamp);
            _writer.Write(_open);
            _writer.Write(_high);
            _writer.Write(_low);
            _writer.Write(_close);
            _writer.Write((uint)_volume);
            _writer.Write(_symbol);
            _fileCandleCounts[_bucketFileIndex]++;
            CandleCount++;
            _hasBucket = false;
        }

        private void EnsureWriter(int fileIndex)
        {
            if (_writerFileIndex == fileIndex)
                return;

            CloseWriter();
            OutputFile output = _outputs[fileIndex];
            var stream = new FileStream(
                output.TemporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1 << 20,
                useAsync: false);
            _writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: false);
            _writerFileIndex = fileIndex;
        }

        private void CloseWriter()
        {
            _writer?.Dispose();
            _writer = null;
            _writerFileIndex = -1;
        }

        public void Dispose() => CloseWriter();

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
            }
        }

        private sealed record OutputFile(string FinalPath, string TemporaryPath);
    }
}
