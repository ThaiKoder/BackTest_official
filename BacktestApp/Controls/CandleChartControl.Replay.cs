using DatasetTool;
using MarketData.Core;
using System;

namespace BacktestApp.Controls;

public sealed partial class CandleChartControl
{
    private readonly ReplayTimeline _replayTimeline = new();
    private int _replayStepSeconds = 60;
    private int _partialReplayCandleIndex = -1;
    private CandleIndex.CandleItem? _partialReplayCandle;

    public void ConfigureReplay(
        string sourceDirectory,
        string sourceTimeframeSlug,
        int stepSeconds)
    {
        if (!CandleIntervalSpec.TryParseSlug(
                sourceTimeframeSlug,
                out CandleIntervalSpec sourceInterval))
        {
            throw new ArgumentException(
                "Invalid replay source timeframe.",
                nameof(sourceTimeframeSlug));
        }
        if (stepSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepSeconds));

        _replayTimeline.Configure(
            sourceDirectory,
            sourceTimeframeSlug,
            sourceInterval.Seconds);
        _replayStepSeconds = stepSeconds;
        UpdatePartialReplayCandle();
        ConfigureBaseSource(sourceDirectory, sourceTimeframeSlug, sourceInterval.Seconds);
    }

    public bool StepReplay(int direction)
    {
        if (direction is not (-1 or 1))
            return false;

        if (_ringCount <= 0 ||
            !_replayTimeline.TryGetBounds(
                out long firstTimestampNs,
                out long lastTimestampNs))
        {
            return false;
        }

        long activeDurationNs = checked(
            (long)GetActiveCandleDurationSeconds() *
            MarketDataFormat.NanosecondsPerSecond);
        long currentCutoff;
        if (_replayState.VisibleThroughTimestampNs is long replayCutoff)
        {
            currentCutoff = replayCutoff;
        }
        else
        {
            if (direction > 0)
                return false;

            currentCutoff = checked(
                RingTsAtLogical(_ringCount - 1) + activeDurationNs - 1);
        }

        long stepNanoseconds = checked(
            (long)_replayStepSeconds * MarketDataFormat.NanosecondsPerSecond);
        long targetCutoff = direction > 0
            ? currentCutoff >= lastTimestampNs - stepNanoseconds
                ? lastTimestampNs
                : currentCutoff + stepNanoseconds
            : currentCutoff <= firstTimestampNs + stepNanoseconds
                ? firstTimestampNs
                : currentCutoff - stepNanoseconds;
        if (targetCutoff == currentCutoff)
            return false;

        EnsureReplayTargetLoaded(targetCutoff, activeDurationNs);
        SetReplayCutoff(targetCutoff);
        if (direction > 0)
            EvaluateSimulatedOrdersAfterNext(currentCutoff, targetCutoff);

        return true;
    }

    private void EnsureReplayTargetLoaded(
        long targetTimestampNs,
        long activeDurationNs)
    {
        if (_ringCount <= 0)
            return;

        long first = RingTsAtLogical(0);
        long lastEnd = checked(
            RingTsAtLogical(_ringCount - 1) + activeDurationNs - 1);
        if (targetTimestampNs >= first && targetTimestampNs <= lastEnd)
            return;

        LoadAroundTimestamp(targetTimestampNs);
    }

    private void SetReplayCutoff(long visibleThroughTimestampNs)
    {
        _replayState.Activate(visibleThroughTimestampNs);
        UpdatePartialReplayCandle();
        RebuildIndicatorsFromRing(replayOnly: true);
        InvalidateVisual();
    }

    private void UpdatePartialReplayCandle()
    {
        _partialReplayCandleIndex = -1;
        _partialReplayCandle = null;
        if (_replayState.VisibleThroughTimestampNs is not long cutoff ||
            !_replayTimeline.IsConfigured)
        {
            return;
        }

        int lastDisplayedIndex = GetLastDisplayedCandleIndex();
        if (lastDisplayedIndex < 0)
            return;

        long candleStart = RingTsAtLogical(lastDisplayedIndex);
        long candleEnd = checked(
            candleStart +
            (long)GetActiveCandleDurationSeconds() *
            MarketDataFormat.NanosecondsPerSecond -
            1);
        if (cutoff >= candleEnd)
            return;

        if (_replayTimeline.TryAggregate(
                candleStart,
                cutoff,
                out CandleIndex.CandleItem partial))
        {
            _partialReplayCandleIndex = lastDisplayedIndex;
            _partialReplayCandle = partial;
        }
    }

    private bool TryGetPartialReplayCandle(
        int logicalIndex,
        out CandleIndex.CandleItem candle)
    {
        if (logicalIndex == _partialReplayCandleIndex &&
            _partialReplayCandle is not null)
        {
            candle = _partialReplayCandle;
            return true;
        }

        candle = null!;
        return false;
    }

    private void ClearReplayState()
    {
        _replayState.Clear();
        _partialReplayCandleIndex = -1;
        _partialReplayCandle = null;
    }
}
