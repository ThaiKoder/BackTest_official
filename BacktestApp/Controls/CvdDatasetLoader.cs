using DatasetTool;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace BacktestApp.Controls;

internal static class CvdDatasetLoader
{
    internal static IReadOnlyList<CvdCandle> Load(
        string directory,
        string sourceSchema,
        int timeframeSeconds,
        string? primarySymbol,
        CancellationToken cancellationToken = default,
        Action<int>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceSchema);
        if (timeframeSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeframeSeconds));

        CvdSourceSchema schema;
        string pattern;
        Action<string, CumulativeVolumeDeltaProcessor, CancellationToken,
            Action<long, long>?> read;
        Func<string, long> getCount;
        if (sourceSchema.Equals("mbo", StringComparison.OrdinalIgnoreCase))
        {
            schema = CvdSourceSchema.Mbo;
            pattern = "*.mbo.bin";
            read = CvdSourceReader.ProcessMboBinary;
            getCount = path =>
            {
                using var reader = new MboBinaryReader(path);
                return reader.Count;
            };
        }
        else if (sourceSchema.Equals("mbp-10", StringComparison.OrdinalIgnoreCase))
        {
            schema = CvdSourceSchema.Mbp10;
            pattern = "*.mbp-10.bin";
            read = CvdSourceReader.ProcessMbp10Binary;
            getCount = path =>
            {
                using var reader = new Mbp10BinaryReader(path);
                return reader.Count;
            };
        }
        else if (sourceSchema.Equals(TradesDatasetImporter.SourceSchema, StringComparison.OrdinalIgnoreCase))
        {
            schema = CvdSourceSchema.Trades;
            pattern = "*.trades.bin";
            read = CvdSourceReader.ProcessTradesBinary;
            getCount = path =>
            {
                using var reader = new TradesBinaryReader(path);
                return reader.Count;
            };
        }
        else
        {
            return Array.Empty<CvdCandle>();
        }

        string[] paths = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : [];
        if (paths.Length == 0)
            return Array.Empty<CvdCandle>();

        long[] recordCounts = paths.Select(getCount).ToArray();
        long totalRecordCount = recordCounts.Sum();
        long completedRecordCount = 0;
        int lastPercent = -1;

        var processor = new CumulativeVolumeDeltaProcessor(new CvdOptions(
            checked((long)timeframeSeconds * MarketDataFormat.NanosecondsPerSecond),
            schema,
            CvdResetMode.None,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Candles));
        for (int pathIndex = 0; pathIndex < paths.Length; pathIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long completedBeforeFile = completedRecordCount;
            read(
                paths[pathIndex],
                processor,
                cancellationToken,
                (processed, _) =>
                {
                    int percent = totalRecordCount == 0
                        ? 100
                        : (int)Math.Clamp(
                            (completedBeforeFile + processed) * 100 / totalRecordCount,
                            0,
                            100);
                    if (percent == lastPercent)
                        return;
                    lastPercent = percent;
                    progress?.Invoke(percent);
                });
            completedRecordCount += recordCounts[pathIndex];
        }
        if (lastPercent != 100)
            progress?.Invoke(100);

        IReadOnlyList<CvdCandle> all = processor.Complete();
        bool useFirstPhysicalInstrument = string.IsNullOrWhiteSpace(primarySymbol) ||
            primarySymbol.Contains("front contract", StringComparison.OrdinalIgnoreCase);
        string? selectedSymbol = useFirstPhysicalInstrument
            ? all.FirstOrDefault().Instrument.Symbol
            : primarySymbol!.Trim();
        if (string.IsNullOrWhiteSpace(selectedSymbol))
            return Array.Empty<CvdCandle>();

        return all
            .Where(candle => string.Equals(
                candle.Instrument.Symbol,
                selectedSymbol,
                StringComparison.OrdinalIgnoreCase))
            .OrderBy(candle => candle.TimestampNs)
            .ToArray();
    }
}
