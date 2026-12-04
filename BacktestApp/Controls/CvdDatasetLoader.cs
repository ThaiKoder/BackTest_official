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
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceSchema);
        if (timeframeSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeframeSeconds));

        CvdSourceSchema schema;
        string pattern;
        Action<string, CumulativeVolumeDeltaProcessor, CancellationToken> read;
        if (sourceSchema.Equals("mbo", StringComparison.OrdinalIgnoreCase))
        {
            schema = CvdSourceSchema.Mbo;
            pattern = "*.mbo.bin";
            read = CvdSourceReader.ProcessMboBinary;
        }
        else if (sourceSchema.Equals("mbp-10", StringComparison.OrdinalIgnoreCase))
        {
            schema = CvdSourceSchema.Mbp10;
            pattern = "*.mbp-10.bin";
            read = CvdSourceReader.ProcessMbp10Binary;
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

        var processor = new CumulativeVolumeDeltaProcessor(new CvdOptions(
            checked((long)timeframeSeconds * MarketDataFormat.NanosecondsPerSecond),
            schema,
            CvdResetMode.None,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Candles));
        foreach (string path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            read(path, processor, cancellationToken);
        }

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
