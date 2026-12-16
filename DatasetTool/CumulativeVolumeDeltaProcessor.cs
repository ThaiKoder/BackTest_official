using MarketData.Core;

namespace DatasetTool;

/// <summary>
/// Incrementally filters Databento trades, computes CVD transaction by
/// transaction, and emits timeframe candles without retaining source events.
/// </summary>
public sealed class CumulativeVolumeDeltaProcessor
{
    public const int MaxRetainedDataQualityIssues = 4_096;

    private readonly CvdOptions _options;
    private readonly Action<CvdCandle>? _candleSink;
    private readonly List<CvdCandle>? _bufferedCandles;
    private readonly Dictionary<CvdInstrumentKey, InstrumentState> _states = new();
    private readonly HashSet<TradeFingerprint> _recentFingerprints = new();
    private readonly Queue<(long TimestampNs, TradeFingerprint Fingerprint)> _fingerprints = new();
    private readonly List<CvdDataQualityIssue> _issues = new();

    public CumulativeVolumeDeltaProcessor(
        CvdOptions options,
        Action<CvdCandle>? candleSink = null)
    {
        options.Validate();
        _options = options;
        _candleSink = candleSink;
        _bufferedCandles = candleSink is null ? [] : null;
    }

    public IReadOnlyList<CvdDataQualityIssue> DataQualityIssues => _issues;
    public long DataQualityIssueCount { get; private set; }
    public long DuplicateCount { get; private set; }
    public int ActiveInstrumentCount => _states.Count;
    public int RecentFingerprintCount => _recentFingerprints.Count;

    public void Process(CvdMarketEvent value)
    {
        if (value.SourceSchema != _options.SourceSchema)
        {
            throw new InvalidOperationException(
                $"The processor source is {_options.SourceSchema}, not {value.SourceSchema}.");
        }

        CvdInstrumentKey physicalInstrument = value.Instrument;
        CvdInstrumentKey logicalInstrument = ResolveInstrument(physicalInstrument);
        InstrumentState state = GetState(logicalInstrument);
        if (state.LastPhysicalInstrument is CvdInstrumentKey previous &&
            previous != physicalInstrument)
        {
            state.HasSequence = false;
            if (_options.RolloverPolicy == CvdRolloverPolicy.ResetOnContractChange)
            {
                if (state.Current is not null)
                {
                    Emit(state.Instrument, state.Current.Value.ToCandle(
                        state.Instrument,
                        _options.SourceSchema));
                    state.Current = null;
                }
                state.Cumulative = 0;
                state.PeriodStartNs = long.MinValue;
            }
        }
        state.LastPhysicalInstrument = physicalInstrument;
        value = value with { Instrument = logicalInstrument };
        InspectQuality(value, state);
        if (!CvdTradeFilter.IsTrade(value))
            return;
        // A native trades record is one fill: identical records in one packet are distinct fills
        // of several resting orders, not replays, so only order-book sources are deduplicated.
        if (value.SourceSchema != CvdSourceSchema.Trades &&
            IsDuplicate(value with { Instrument = physicalInstrument }))
            return;

        long periodStart = GetPeriodStartNs(value.TsEventNs);
        long bucketStart = GetBucketStart(value.TsEventNs, periodStart);
        if (state.Current is not null && bucketStart < state.Current.Value.TimestampNs)
        {
            AddIssue(
                CvdDataQualityIssueKind.LateEvent,
                value,
                "The event belongs to an already emitted CVD interval.");
            MarkIncomplete(state);
            return;
        }

        if (state.Current is null)
        {
            if (state.PeriodStartNs != periodStart)
                state.Cumulative = 0;
            state.PeriodStartNs = periodStart;
            state.Current = CandleAccumulator.Create(
                bucketStart,
                state.Cumulative,
                state.IsPotentiallyIncomplete);
        }
        else if (state.PeriodStartNs != periodStart)
        {
            long nextPeriodStart = GetNextPeriodStartNs(state.PeriodStartNs);
            EmitCurrentAndGaps(state, nextPeriodStart, state.Cumulative);
            state.Cumulative = 0;
            while (nextPeriodStart < periodStart)
            {
                long followingPeriodStart = GetNextPeriodStartNs(nextPeriodStart);
                EmitFlatPeriod(
                    state.Instrument,
                    nextPeriodStart,
                    Math.Min(followingPeriodStart, periodStart),
                    state.IsPotentiallyIncomplete);
                nextPeriodStart = followingPeriodStart;
            }
            state.PeriodStartNs = periodStart;
            EmitLeadingResetGaps(state, periodStart, bucketStart);
            state.Current = CandleAccumulator.Create(
                bucketStart,
                state.Cumulative,
                state.IsPotentiallyIncomplete);
        }
        else if (bucketStart > state.Current.Value.TimestampNs)
        {
            EmitCurrentAndGaps(state, bucketStart, state.Cumulative);
            state.Current = CandleAccumulator.Create(
                bucketStart,
                state.Cumulative,
                state.IsPotentiallyIncomplete);
        }

        long delta = CvdDeltaCalculator.GetDelta(value.Side, value.Size);
        state.Cumulative = checked(state.Cumulative + delta);
        state.Current = state.Current!.Value.Add(value.Side, value.Size, state.Cumulative);
    }

    public IReadOnlyList<CvdCandle> Complete()
    {
        foreach (InstrumentState state in _states.Values)
        {
            if (state.Current is not null)
            {
                Emit(state.Instrument, state.Current.Value.ToCandle(
                    state.Instrument,
                    _options.SourceSchema));
                state.Current = null;
            }
        }

        if (_bufferedCandles is null)
            return Array.Empty<CvdCandle>();
        CvdCandle[] completed = _bufferedCandles.ToArray();
        _bufferedCandles.Clear();
        return completed;
    }

    private InstrumentState GetState(CvdInstrumentKey instrument)
    {
        if (_states.TryGetValue(instrument, out InstrumentState? state))
            return state;
        state = new InstrumentState(instrument);
        _states.Add(instrument, state);
        return state;
    }

    private CvdInstrumentKey ResolveInstrument(CvdInstrumentKey physical) =>
        _options.RolloverPolicy == CvdRolloverPolicy.SeparateContracts
            ? physical
            : new CvdInstrumentKey(
                physical.PublisherId,
                0,
                _options.ContinuousSeriesSymbol!);

    private void InspectQuality(CvdMarketEvent value, InstrumentState state)
    {
        if (state.HasSequence && value.Sequence > state.LastSequence &&
            value.Sequence - state.LastSequence > 1)
        {
            AddSequenceGapIssue(value, state.LastSequence);
            MarkIncomplete(state);
        }
        state.LastSequence = value.Sequence;
        state.HasSequence = true;

        if ((value.Flags & DatabentoFlags.MaybeBadBook) != 0)
        {
            AddIssue(CvdDataQualityIssueKind.MaybeBadBook, value,
                "Databento reported an unrecoverable channel gap.");
            MarkIncomplete(state);
        }
        if ((value.Flags & DatabentoFlags.BadTsRecv) != 0)
            AddIssue(CvdDataQualityIssueKind.BadReceiveTimestamp, value,
                "Databento marked ts_recv as inaccurate.");
        if ((value.Flags & DatabentoFlags.PublisherSpecific) != 0)
            AddIssue(CvdDataQualityIssueKind.PublisherSpecific, value,
                "The publisher-specific flag requires the dataset supplement.");
    }

    private bool IsDuplicate(CvdMarketEvent value)
    {
        long cutoff = value.TsEventNs - _options.DeduplicationWindowNanoseconds;
        while (_fingerprints.TryPeek(out var oldest) && oldest.TimestampNs < cutoff)
        {
            _fingerprints.Dequeue();
            _recentFingerprints.Remove(oldest.Fingerprint);
        }

        var fingerprint = new TradeFingerprint(
            value.TsEventNs,
            value.Instrument,
            value.Side,
            value.Size,
            value.Sequence);
        if (!_recentFingerprints.Add(fingerprint))
        {
            DuplicateCount++;
            return true;
        }
        _fingerprints.Enqueue((value.TsEventNs, fingerprint));
        while (_fingerprints.Count > _options.MaxDeduplicationEntries)
        {
            var removed = _fingerprints.Dequeue();
            _recentFingerprints.Remove(removed.Fingerprint);
        }
        return false;
    }

    private static void MarkIncomplete(InstrumentState state)
    {
        state.IsPotentiallyIncomplete = true;
        if (state.Current is CandleAccumulator current)
            state.Current = current with { IsPotentiallyIncomplete = true };
    }

    private long GetPeriodStartNs(long timestampNs)
    {
        if (_options.ResetMode == CvdResetMode.None)
            return 0;

        long seconds = Math.DivRem(
            timestampNs,
            MarketDataFormat.NanosecondsPerSecond,
            out _);
        DateTimeOffset utc = DateTimeOffset.FromUnixTimeSeconds(seconds);
        DateTimeOffset local = TimeZoneInfo.ConvertTime(utc, _options.TimeZone);
        DateOnly date = DateOnly.FromDateTime(local.DateTime);
        TimeOnly resetTime = _options.ResetMode switch
        {
            CvdResetMode.Rth => new TimeOnly(8, 30),
            CvdResetMode.Eth => new TimeOnly(17, 0),
            CvdResetMode.Custom => _options.CustomResetTime!.Value,
            _ => TimeOnly.MinValue
        };

        if (_options.ResetMode == CvdResetMode.Weekly)
        {
            int offset = ((int)date.DayOfWeek - (int)_options.WeeklyStart + 7) % 7;
            date = date.AddDays(-offset);
        }
        else if ((_options.ResetMode is CvdResetMode.Rth or CvdResetMode.Eth or
                  CvdResetMode.Custom) &&
                 TimeOnly.FromDateTime(local.DateTime) < resetTime)
        {
            date = date.AddDays(-1);
        }

        DateTime localBoundary = date.ToDateTime(resetTime, DateTimeKind.Unspecified);
        DateTime utcBoundary = ConvertLocalBoundaryToUtc(localBoundary);
        return checked(new DateTimeOffset(utcBoundary).ToUnixTimeSeconds() *
            MarketDataFormat.NanosecondsPerSecond);
    }

    private long GetBucketStart(long timestampNs, long periodStartNs)
    {
        long anchor = _options.ResetMode == CvdResetMode.None ? 0 : periodStartNs;
        long elapsed = checked(timestampNs - anchor);
        long intervals = Math.DivRem(elapsed, _options.TimeframeNanoseconds, out _);
        return checked(anchor + intervals * _options.TimeframeNanoseconds);
    }

    private long GetNextPeriodStartNs(long periodStartNs)
    {
        if (_options.ResetMode == CvdResetMode.None)
            return long.MaxValue;

        long seconds = Math.DivRem(
            periodStartNs,
            MarketDataFormat.NanosecondsPerSecond,
            out _);
        DateTimeOffset local = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeSeconds(seconds),
            _options.TimeZone);
        DateOnly nextDate = DateOnly.FromDateTime(local.DateTime).AddDays(
            _options.ResetMode == CvdResetMode.Weekly ? 7 : 1);
        TimeOnly resetTime = TimeOnly.FromDateTime(local.DateTime);
        DateTime localBoundary = nextDate.ToDateTime(
            resetTime,
            DateTimeKind.Unspecified);
        DateTime utcBoundary = ConvertLocalBoundaryToUtc(localBoundary);
        return checked(new DateTimeOffset(utcBoundary).ToUnixTimeSeconds() *
            MarketDataFormat.NanosecondsPerSecond);
    }

    private DateTime ConvertLocalBoundaryToUtc(DateTime localBoundary)
    {
        while (_options.TimeZone.IsInvalidTime(localBoundary))
            localBoundary = localBoundary.AddMinutes(1);
        return TimeZoneInfo.ConvertTimeToUtc(localBoundary, _options.TimeZone);
    }

    private void EmitCurrentAndGaps(
        InstrumentState state,
        long exclusiveEnd,
        long flatValue)
    {
        if (state.Current is null)
            return;
        Emit(state.Instrument, state.Current.Value.ToCandle(
            state.Instrument,
            _options.SourceSchema));
        long next = checked(state.Current.Value.TimestampNs +
            _options.TimeframeNanoseconds);
        while (next < exclusiveEnd)
        {
            Emit(state.Instrument, CandleAccumulator.Create(
                next,
                flatValue,
                state.IsPotentiallyIncomplete).ToCandle(
                    state.Instrument,
                    _options.SourceSchema));
            next = checked(next + _options.TimeframeNanoseconds);
        }
        state.Current = null;
    }

    private void EmitLeadingResetGaps(
        InstrumentState state,
        long periodStart,
        long eventBucketStart)
    {
        long next = periodStart;
        while (next < eventBucketStart)
        {
            Emit(state.Instrument, CandleAccumulator.Create(
                next,
                0,
                state.IsPotentiallyIncomplete).ToCandle(
                    state.Instrument,
                    _options.SourceSchema));
            next = checked(next + _options.TimeframeNanoseconds);
        }
    }

    private void EmitFlatPeriod(
        CvdInstrumentKey instrument,
        long periodStart,
        long exclusiveEnd,
        bool incomplete)
    {
        long next = periodStart;
        while (next < exclusiveEnd)
        {
            Emit(instrument, CandleAccumulator.Create(
                next,
                0,
                incomplete).ToCandle(instrument, _options.SourceSchema));
            next = checked(next + _options.TimeframeNanoseconds);
        }
    }

    private void Emit(CvdInstrumentKey instrument, CvdCandle candle)
    {
        candle.Validate();
        _candleSink?.Invoke(candle);
        _bufferedCandles?.Add(candle);
    }

    private void AddIssue(
        CvdDataQualityIssueKind kind,
        CvdMarketEvent value,
        string message)
    {
        DataQualityIssueCount = checked(DataQualityIssueCount + 1);
        if (_issues.Count >= MaxRetainedDataQualityIssues)
            return;
        _issues.Add(new CvdDataQualityIssue(
            kind,
            value.Instrument,
            value.TsEventNs,
            value.Sequence,
            message));
    }

    private void AddSequenceGapIssue(CvdMarketEvent value, uint previousSequence)
    {
        DataQualityIssueCount = checked(DataQualityIssueCount + 1);
        if (_issues.Count >= MaxRetainedDataQualityIssues)
            return;
        _issues.Add(new CvdDataQualityIssue(
            CvdDataQualityIssueKind.SequenceGap,
            value.Instrument,
            value.TsEventNs,
            value.Sequence,
            $"Sequence jumped from {previousSequence} to {value.Sequence}."));
    }

    private sealed class InstrumentState(CvdInstrumentKey instrument)
    {
        internal CvdInstrumentKey Instrument { get; } = instrument;
        internal long Cumulative { get; set; }
        internal long PeriodStartNs { get; set; } = long.MinValue;
        internal CandleAccumulator? Current { get; set; }
        internal uint LastSequence { get; set; }
        internal bool HasSequence { get; set; }
        internal bool IsPotentiallyIncomplete { get; set; }
        internal CvdInstrumentKey? LastPhysicalInstrument { get; set; }
    }

    private readonly record struct TradeFingerprint(
        long TimestampNs,
        CvdInstrumentKey Instrument,
        char Side,
        uint Size,
        uint Sequence);

    private readonly record struct CandleAccumulator(
        long TimestampNs,
        long Open,
        long High,
        long Low,
        long Close,
        ulong BuyVolume,
        ulong SellVolume,
        ulong UnknownVolume,
        ulong TradeCount,
        bool IsPotentiallyIncomplete)
    {
        internal static CandleAccumulator Create(
            long timestampNs,
            long open,
            bool incomplete) =>
            new(timestampNs, open, open, open, open, 0, 0, 0, 0, incomplete);

        internal CandleAccumulator Add(char side, uint size, long close)
        {
            ulong buy = BuyVolume;
            ulong sell = SellVolume;
            ulong unknown = UnknownVolume;
            switch (side)
            {
                case 'B': buy = checked(buy + size); break;
                case 'A': sell = checked(sell + size); break;
                default: unknown = checked(unknown + size); break;
            }
            return this with
            {
                High = Math.Max(High, close),
                Low = Math.Min(Low, close),
                Close = close,
                BuyVolume = buy,
                SellVolume = sell,
                UnknownVolume = unknown,
                TradeCount = checked(TradeCount + 1)
            };
        }

        internal CvdCandle ToCandle(
            CvdInstrumentKey instrument,
            CvdSourceSchema schema)
        {
            long delta = checked((long)BuyVolume - (long)SellVolume);
            return new CvdCandle(
                TimestampNs,
                instrument,
                schema,
                Open,
                High,
                Low,
                Close,
                BuyVolume,
                SellVolume,
                UnknownVolume,
                delta,
                checked(BuyVolume + SellVolume + UnknownVolume),
                TradeCount,
                IsPotentiallyIncomplete);
        }
    }
}

public static class CvdTradeFilter
{
    public static bool IsTrade(CvdMarketEvent value) => value.Action == 'T';
}

public static class CvdDeltaCalculator
{
    public static long GetDelta(char side, uint size) => side switch
    {
        'B' => size,
        'A' => -checked((long)size),
        'N' => 0,
        _ => throw new InvalidDataException(
            $"Unsupported Databento trade side '{side}'.")
    };
}
