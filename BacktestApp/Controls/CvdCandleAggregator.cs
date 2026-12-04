using DatasetTool;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace BacktestApp.Controls;

internal static class CvdCandleAggregator
{
    internal static IReadOnlyList<CvdCandle> Aggregate(
        IReadOnlyList<CvdCandle> source,
        int timeframeSeconds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (timeframeSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeframeSeconds));
        if (source.Count == 0)
            return Array.Empty<CvdCandle>();
        if (timeframeSeconds == 1)
            return source;

        long intervalNs = checked(
            (long)timeframeSeconds * MarketDataFormat.NanosecondsPerSecond);
        var result = new List<CvdCandle>(
            Math.Max(1, source.Count / timeframeSeconds));
        CvdCandle first = source[0];
        CvdInstrumentKey instrument = first.Instrument;
        CvdSourceSchema schema = first.SourceSchema;
        long bucket = AlignDown(first.TimestampNs, intervalNs);
        var accumulator = new Accumulator(bucket, first);

        for (int index = 1; index < source.Count; index++)
        {
            if ((index & 4095) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            CvdCandle candle = source[index];
            if (candle.Instrument != instrument || candle.SourceSchema != schema)
            {
                throw new InvalidDataException(
                    "CVD aggregation cannot mix instruments or source schemas.");
            }
            if (candle.TimestampNs < source[index - 1].TimestampNs)
                throw new InvalidDataException("CVD candles must be time ordered.");

            long candleBucket = AlignDown(candle.TimestampNs, intervalNs);
            if (candleBucket != bucket)
            {
                result.Add(accumulator.Build(instrument, schema));
                bucket = candleBucket;
                accumulator = new Accumulator(bucket, candle);
            }
            else
            {
                accumulator.Add(candle);
            }
        }

        result.Add(accumulator.Build(instrument, schema));
        return result;
    }

    private static long AlignDown(long timestampNs, long intervalNs)
    {
        long remainder = timestampNs % intervalNs;
        return remainder >= 0
            ? timestampNs - remainder
            : timestampNs - remainder - intervalNs;
    }

    private struct Accumulator
    {
        private readonly long _timestampNs;
        private readonly long _open;
        private long _high;
        private long _low;
        private long _close;
        private ulong _buyVolume;
        private ulong _sellVolume;
        private ulong _unknownVolume;
        private long _delta;
        private ulong _volume;
        private ulong _tradeCount;
        private bool _isPotentiallyIncomplete;

        internal Accumulator(long timestampNs, CvdCandle candle)
        {
            _timestampNs = timestampNs;
            _open = candle.Open;
            _high = candle.High;
            _low = candle.Low;
            _close = candle.Close;
            _buyVolume = candle.BuyVolume;
            _sellVolume = candle.SellVolume;
            _unknownVolume = candle.UnknownVolume;
            _delta = candle.Delta;
            _volume = candle.Volume;
            _tradeCount = candle.TradeCount;
            _isPotentiallyIncomplete = candle.IsPotentiallyIncomplete;
        }

        internal void Add(CvdCandle candle)
        {
            _high = Math.Max(_high, candle.High);
            _low = Math.Min(_low, candle.Low);
            _close = candle.Close;
            _buyVolume = checked(_buyVolume + candle.BuyVolume);
            _sellVolume = checked(_sellVolume + candle.SellVolume);
            _unknownVolume = checked(_unknownVolume + candle.UnknownVolume);
            _delta = checked(_delta + candle.Delta);
            _volume = checked(_volume + candle.Volume);
            _tradeCount = checked(_tradeCount + candle.TradeCount);
            _isPotentiallyIncomplete |= candle.IsPotentiallyIncomplete;
        }

        internal CvdCandle Build(
            CvdInstrumentKey instrument,
            CvdSourceSchema schema) => new(
                _timestampNs,
                instrument,
                schema,
                _open,
                _high,
                _low,
                _close,
                _buyVolume,
                _sellVolume,
                _unknownVolume,
                _delta,
                _volume,
                _tradeCount,
                _isPotentiallyIncomplete);
    }
}
