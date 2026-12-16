using DatasetTool;
using System;
using System.Collections.Generic;
using System.IO;
using MarketData.Core;

namespace BacktestApp.Controls;

public sealed partial class CandleChartControl
{
    private FileIndex? _uiFileIndex;
    private CandleIndex? _uiCandleIndex;
    private FileIndex.FileCursorStep? _uiFileStep;
    private CandleIndex.CandleCursorStep? _uiCandleStep;

    private FileIndex.FileCursorStepPrevious? _uiFileStepPrevious;
    private CandleIndex.CandleCursorStepPrevious? _uiCandleStepPrevious;

    private readonly List<int> _uiPendingFileIdxs = new();
    private int _uiPendingFilePos = -1;

    private readonly List<int> _uiPendingPreviousFileIdxs = new();
    private int _uiPendingPreviousFilePos = -1;

    private int _uiCurrentFileIdx = -1;
    private readonly Dictionary<int, int> _uiLastCandleCursorByFile = new();

    private void RememberCurrentFileCursor()
    {
        if (_uiCurrentFileIdx < 0)
            return;

        int cursor = _uiCandleStep?.CurrentIdx ??
            _uiCandleStepPrevious?.CurrentIdx ??
            -1;
        if (cursor >= 0)
            _uiLastCandleCursorByFile[_uiCurrentFileIdx] = cursor;
    }

    private void ResetNextNavigationState()
    {
        _uiFileStep = null;
        _uiCandleStep = null;
        _uiPendingFileIdxs.Clear();
        _uiPendingFilePos = -1;
    }

    private void ResetPreviousNavigationState()
    {
        _uiFileStepPrevious = null;
        _uiCandleStepPrevious = null;
        _uiPendingPreviousFileIdxs.Clear();
        _uiPendingPreviousFilePos = -1;
    }

    private int GetCurrentCursorForNext()
    {
        if (_uiCandleStepPrevious is not null)
            return _uiCandleStepPrevious.CurrentIdx;

        if (_uiCandleStep is not null)
            return _uiCandleStep.CurrentIdx;

        return (int)Math.Max(0, _windowStart);
    }

    private int GetCurrentCursorForPrevious()
    {
        if (_uiCandleStep is not null)
            return _uiCandleStep.CurrentIdx;

        if (_uiCandleStepPrevious is not null)
            return _uiCandleStepPrevious.CurrentIdx;

        return (int)Math.Max(0, _windowStart);
    }

    private void RebuildNextNavigationStateFromCurrentPosition()
    {
        if (_uiFileIndex is null || _uiCandleIndex is null || _uiCurrentFileIdx < 0)
            return;

        _uiFileStep = _uiFileIndex.FilesNext(_uiCurrentFileIdx, UiFileRange);
        _uiPendingFileIdxs.Clear();

        foreach (var file in _uiFileStep.Window)
        {
            if (file.Idx == -1)
                continue;

            if (file.Idx < _uiCurrentFileIdx)
                continue;

            _uiPendingFileIdxs.Add(file.Idx);
        }

        _uiPendingFilePos = _uiPendingFileIdxs.IndexOf(_uiCurrentFileIdx);
        if (_uiPendingFilePos < 0 && _uiPendingFileIdxs.Count > 0)
            _uiPendingFilePos = 0;

        int currentCursor = GetCurrentCursorForNext();
        _uiCandleStep = _uiCandleIndex.CandlesNext(currentCursor, UiCandleRange);
    }

    private void RebuildPreviousNavigationStateFromCurrentPosition()
    {
        if (_uiFileIndex is null || _uiCandleIndex is null || _uiCurrentFileIdx < 0)
            return;

        _uiFileStepPrevious = _uiFileIndex.FilesPrevious(_uiCurrentFileIdx, UiFileRange);

        if (_uiFileStepPrevious.CurrentIdx < 0)
            return;

        SetPendingPreviousFilesFromStep(_uiFileStepPrevious, useWindow: true, currentFileIdx: _uiCurrentFileIdx);

        int currentCursor = GetCurrentCursorForPrevious();
        _uiCandleStepPrevious = _uiCandleIndex.CandlesPrevious(currentCursor, UiCandleRange);
    }


    private int RingPhysicalIndex(int logicalIndex)
    {
        return (_ringHead + logicalIndex) % WindowCount;
    }

    private void RingClear()
    {
        _ringHead = 0;
        _ringCount = 0;
        _ringFirstGlobalIdx = 0;
    }

    private void RingPushBack(long ts, long o, long h, long l, long c, uint v, byte sym)
    {
        if (_ringCount < WindowCount)
        {
            int p = (_ringHead + _ringCount) % WindowCount;
            _ts[p] = ts;
            _o[p] = o;
            _h[p] = h;
            _l[p] = l;
            _c[p] = c;
            _v[p] = v;
            _sym[p] = sym;
            _ringCount++;
            return;
        }

        _ts[_ringHead] = ts;
        _o[_ringHead] = o;
        _h[_ringHead] = h;
        _l[_ringHead] = l;
        _c[_ringHead] = c;
        _v[_ringHead] = v;
        _sym[_ringHead] = sym;

        _ringHead = (_ringHead + 1) % WindowCount;
        _ringFirstGlobalIdx++;
    }

    private void RingPushFront(long ts, long o, long h, long l, long c, uint v, byte sym)
    {
        if (_ringCount < WindowCount)
        {
            _ringHead = (_ringHead - 1 + WindowCount) % WindowCount;

            _ts[_ringHead] = ts;
            _o[_ringHead] = o;
            _h[_ringHead] = h;
            _l[_ringHead] = l;
            _c[_ringHead] = c;
            _v[_ringHead] = v;
            _sym[_ringHead] = sym;

            _ringCount++;
            _ringFirstGlobalIdx--;
            if (_ringFirstGlobalIdx < 0)
                _ringFirstGlobalIdx = 0;

            return;
        }

        int tail = (_ringHead + _ringCount - 1) % WindowCount;

        _ringHead = (_ringHead - 1 + WindowCount) % WindowCount;

        _ts[_ringHead] = ts;
        _o[_ringHead] = o;
        _h[_ringHead] = h;
        _l[_ringHead] = l;
        _c[_ringHead] = c;
        _v[_ringHead] = v;
        _sym[_ringHead] = sym;

        _ringFirstGlobalIdx--;
        if (_ringFirstGlobalIdx < 0)
            _ringFirstGlobalIdx = 0;
    }

    private void RingPopFront(int count)
    {
        if (count <= 0 || _ringCount <= 0)
            return;

        if (count > _ringCount)
            count = _ringCount;

        _ringHead = (_ringHead + count) % WindowCount;
        _ringCount -= count;
        _ringFirstGlobalIdx += count;

        if (_ringCount == 0)
            _ringHead = 0;
    }

    private void RingPopBack(int count)
    {
        if (count <= 0 || _ringCount <= 0)
            return;

        if (count > _ringCount)
            count = _ringCount;

        _ringCount -= count;

        if (_ringCount == 0)
        {
            _ringHead = 0;
            _ringFirstGlobalIdx = 0;
        }
    }

    private long RingTsAtLogical(int logicalIndex) => _ts[RingPhysicalIndex(logicalIndex)];
    private long RingOAtLogical(int logicalIndex) => _o[RingPhysicalIndex(logicalIndex)];
    private long RingHAtLogical(int logicalIndex) => _h[RingPhysicalIndex(logicalIndex)];
    private long RingLAtLogical(int logicalIndex) => _l[RingPhysicalIndex(logicalIndex)];
    private long RingCAtLogical(int logicalIndex) => _c[RingPhysicalIndex(logicalIndex)];
    private uint RingVAtLogical(int logicalIndex) => _v[RingPhysicalIndex(logicalIndex)];
    private byte RingSymAtLogical(int logicalIndex) => _sym[RingPhysicalIndex(logicalIndex)];

    private void InitializeFilesAndCandlesMode()
    {
        if (_uiFileIndex != null)
            return;

        _uiFileIndex = new FileIndex();
        _uiFileIndex.Load(GetDataPath("_index.bin"));

        _uiFileStep = _uiFileIndex.FilesNext(0, UiFileRange);
        if (_uiFileStep.CurrentIdx < 0)
            return;

        SetPendingFilesFromStep(_uiFileStep, useWindow: true);

        if (_uiPendingFileIdxs.Count == 0)
            return;

        LoadCandlesForCurrentFileStep(resetView: true);
    }

    public bool JumpToDate(uint targetYmd, bool goToStart = false)
    {
        if (!TryParseYmd(targetYmd, out DateOnly targetDate))
            return false;

        DateTime targetUtc = targetDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        long targetTimestampNs = checked(
            new DateTimeOffset(targetUtc).ToUnixTimeSeconds() * MarketDataFormat.NanosecondsPerSecond);
        return JumpToTimestamp(targetTimestampNs);
    }

    public bool JumpToTimestamp(long targetTimestampNs)
    {
        InitializeFilesAndCandlesMode();

        if (_uiFileIndex is null || _uiFileIndex.Count == 0)
            return false;

        DateTimeOffset target;
        try
        {
            target = DateTimeOffset.FromUnixTimeSeconds(
                targetTimestampNs / MarketDataFormat.NanosecondsPerSecond);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        uint targetYmd = checked((uint)(
            target.Year * 10_000 + target.Month * 100 + target.Day));
        int fileIdx = FindUiFileIndex(targetYmd);
        if (fileIdx < 0)
            return false;

        var (startYmd, endYmd) = _uiFileIndex.Read(fileIdx);
        if (targetYmd < startYmd || targetYmd > endYmd)
            return false;

        DateTime dayStartUtc = new(
            target.Year,
            target.Month,
            target.Day,
            0,
            0,
            0,
            DateTimeKind.Utc);
        long dayEndNs = checked(
            (new DateTimeOffset(dayStartUtc).ToUnixTimeSeconds() + 86_400L) *
            MarketDataFormat.NanosecondsPerSecond);

        string targetPath = GetCandleDataPath(startYmd, endYmd);
        using var targetIndex = new CandleIndex();
        targetIndex.Load(targetPath);
        int targetCandleIdx = targetIndex.FindFirstAtOrAfterTimestamp(targetTimestampNs);
        if (targetCandleIdx < 0 || targetIndex.Read(targetCandleIdx).Ts >= dayEndNs)
            return false;

        ClearReplayState();
        ResetNextNavigationState();
        ResetPreviousNavigationState();
        _uiFileIndex.ResetCursor();
        _uiFileIndex.ResetCursorPrevious();
        _uiFileStep = _uiFileIndex.FilesNext(fileIdx, UiFileRange);
        SetPendingFilesFromStep(_uiFileStep, useWindow: true);
        _uiPendingFilePos = _uiPendingFileIdxs.IndexOf(fileIdx);
        if (_uiPendingFilePos < 0)
            return false;

        LoadCandlesForFile(fileIdx);
        _uiCandleStep = _uiCandleIndex!.CandlesNext(targetCandleIdx, UiCandleRange);
        ApplyCandleStepToWindow(_uiCandleStep, replaceWindow: true, resetView: false);
        _uiCurrentFileIdx = fileIdx;
        _currentIdx = fileIdx;
        _centerTimeSec = targetIndex.Read(targetCandleIdx).Ts /
            (double)MarketDataFormat.NanosecondsPerSecond;
        InvalidateVisual();
        return _ringCount > 0;
    }

    private bool TryJumpToPreviousCandleEnd(int hoveredLocalIndex)
    {
        if (_uiFileIndex is null ||
            _uiCandleIndex is null ||
            hoveredLocalIndex < 0 ||
            hoveredLocalIndex >= _ringCount ||
            _uiCurrentFileIdx < 0)
        {
            return false;
        }

        long hoveredFileIndex = _ringFirstGlobalIdx + hoveredLocalIndex;
        int previousFileIndex = _uiCurrentFileIdx;
        long previousCandleIndex = hoveredFileIndex - 1;
        CandleIndex.CandleItem previousCandle;

        if (previousCandleIndex >= 0)
        {
            previousCandle = _uiCandleIndex.Read(previousCandleIndex);
        }
        else
        {
            previousFileIndex--;
            if (previousFileIndex < 0)
                return false;

            var (startYmd, endYmd) = _uiFileIndex.Read(previousFileIndex);
            using var previousIndex = new CandleIndex();
            previousIndex.Load(GetCandleDataPath(startYmd, endYmd));
            if (previousIndex.Count <= 0)
                return false;

            previousCandle = previousIndex.Read(previousIndex.Count - 1);
        }

        long candleDurationNs = checked(
            (long)GetActiveCandleDurationSeconds() * MarketDataFormat.NanosecondsPerSecond);
        long previousCandleEndNs = checked(previousCandle.Ts + candleDurationNs - 1);
        if (!JumpToTimestamp(previousCandle.Ts))
            return false;

        SetReplayCutoff(previousCandleEndNs);
        _centerTimeSec = previousCandleEndNs /
            (double)MarketDataFormat.NanosecondsPerSecond;
        return true;
    }

    internal bool TryGetAvailableDateRange(
        out DateOnly firstDate,
        out DateOnly lastDate,
        out DateOnly suggestedDate,
        out TimeOnly suggestedTime)
    {
        firstDate = default;
        lastDate = default;
        suggestedDate = default;
        suggestedTime = default;
        InitializeFilesAndCandlesMode();
        if (_uiFileIndex is null || _uiFileIndex.Count == 0)
            return false;

        var (firstYmd, _) = _uiFileIndex.Read(0);
        var (_, lastYmd) = _uiFileIndex.Read(_uiFileIndex.Count - 1);
        if (!TryParseYmd(firstYmd, out firstDate) ||
            !TryParseYmd(lastYmd, out lastDate))
        {
            return false;
        }

        // Files are UTC days; the dialog shows them in the chart's display zone.
        TimeZoneInfo zone = _timeViewport.TimeZone;
        firstDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
            firstDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), zone));
        lastDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
            lastDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc), zone));

        if (!_xInited && _ringCount == 0)
        {
            suggestedDate = firstDate;
            suggestedTime = TimeOnly.MinValue;
            return true;
        }

        long suggestedTimestampNs = _xInited
            ? checked((long)(_centerTimeSec * MarketDataFormat.NanosecondsPerSecond))
            : RingTsAtLogical(_ringCount / 2);
        try
        {
            DateTime timestamp = ChartAxisValueFormatter.ToDisplayTime(
                suggestedTimestampNs / MarketDataFormat.NanosecondsPerSecond, zone);
            suggestedDate = DateOnly.FromDateTime(timestamp);
            suggestedTime = TimeOnly.FromDateTime(timestamp);
        }
        catch (ArgumentOutOfRangeException)
        {
            suggestedDate = firstDate;
            suggestedTime = TimeOnly.MinValue;
        }

        if (suggestedDate < firstDate || suggestedDate > lastDate)
        {
            suggestedDate = firstDate;
            suggestedTime = TimeOnly.MinValue;
        }
        return true;
    }

    private static bool TryParseYmd(uint ymd, out DateOnly date)
    {
        int year = (int)(ymd / 10_000);
        int month = (int)(ymd / 100 % 100);
        int day = (int)(ymd % 100);
        return DateOnly.TryParseExact(
            $"{year:D4}-{month:D2}-{day:D2}",
            "yyyy-MM-dd",
            out date);
    }

    private bool LoadAroundTimestamp(long targetTimestampNs, bool preferCurrentFile = false)
    {
        InitializeFilesAndCandlesMode();
        if (_uiFileIndex is null || _uiFileIndex.Count == 0)
            return false;

        int fileIdx;
        if (preferCurrentFile && CurrentFileCovers(targetTimestampNs))
        {
            fileIdx = _uiCurrentFileIdx;
        }
        else
        {
            DateTimeOffset target = DateTimeOffset.FromUnixTimeSeconds(
                targetTimestampNs / MarketDataFormat.NanosecondsPerSecond);
            uint targetYmd = checked((uint)(
                target.Year * 10_000 + target.Month * 100 + target.Day));
            fileIdx = FindUiFileIndex(targetYmd);
        }
        if (fileIdx < 0)
            return false;

        ResetNextNavigationState();
        ResetPreviousNavigationState();
        _uiFileIndex.ResetCursor();
        _uiFileIndex.ResetCursorPrevious();
        _uiFileStep = _uiFileIndex.FilesNext(fileIdx, UiFileRange);
        SetPendingFilesFromStep(_uiFileStep, useWindow: true);
        _uiPendingFilePos = _uiPendingFileIdxs.IndexOf(fileIdx);
        if (_uiPendingFilePos < 0)
            return false;

        LoadCandlesForFile(fileIdx);
        if (_uiCandleIndex is null || _uiCandleIndex.Count == 0)
            return false;

        int candleIdx = _uiCandleIndex.FindClosestTimestamp(targetTimestampNs);
        if (candleIdx < 0)
            return false;
        _uiCandleStep = _uiCandleIndex.CandlesNext(candleIdx, UiCandleRange);
        ApplyCandleStepToWindow(_uiCandleStep, replaceWindow: true, resetView: false);
        _uiCurrentFileIdx = fileIdx;
        _currentIdx = fileIdx;
        return _ringCount > 0;
    }

    // True when the contract file already open spans the instant: a strategy run was
    // computed on that file, so navigation must stay on it even on a roll-over day.
    private bool CurrentFileCovers(long timestampNs) =>
        _uiCurrentFileIdx >= 0 &&
        _uiCandleIndex is { Count: > 0 } index &&
        timestampNs >= index.Read(0).Ts &&
        timestampNs <= index.Read(index.Count - 1).Ts + ActiveCandleDurationNanoseconds;

    private bool JumpToFileIndex(int fileIdx, bool goToStart)
    {
        InitializeFilesAndCandlesMode();

        if (_uiFileIndex is null || fileIdx < 0 || fileIdx >= _uiFileIndex.Count)
            return false;

        ResetNextNavigationState();
        ResetPreviousNavigationState();
        _uiFileIndex.ResetCursor();
        _uiFileIndex.ResetCursorPrevious();

        _uiFileStep = _uiFileIndex.FilesNext(fileIdx, UiFileRange);
        SetPendingFilesFromStep(_uiFileStep, useWindow: true);
        _uiPendingFilePos = _uiPendingFileIdxs.IndexOf(fileIdx);
        if (_uiPendingFilePos < 0)
            return false;

        LoadCandlesForFile(fileIdx);
        if (_uiCandleIndex is null || _uiCandleIndex.Count == 0)
            return false;

        long desiredStart = goToStart
            ? 0
            : Math.Max(0, _uiCandleIndex.Count - LoadStartTail);
        int cursorIdx = (int)Math.Min(
            _uiCandleIndex.Count - 1,
            desiredStart + UiCandleRange);

        _uiCandleStep = _uiCandleIndex.CandlesNext(cursorIdx, UiCandleRange);
        ApplyCandleStepToWindow(_uiCandleStep, replaceWindow: true, resetView: true);

        _uiCurrentFileIdx = fileIdx;
        _currentIdx = fileIdx;
        return _ringCount > 0;
    }

    private int FindUiFileIndex(uint targetYmd)
    {
        if (_uiFileIndex is null || _uiFileIndex.Count == 0)
            return -1;

        int low = 0;
        int high = checked((int)_uiFileIndex.Count);
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            var (startYmd, _) = _uiFileIndex.Read(middle);

            if (startYmd <= targetYmd)
                low = middle + 1;
            else
                high = middle;
        }

        return Math.Max(0, low - 1);
    }

    private void LoadCandlesForCurrentFileStep(bool resetView)
    {
        if (_uiFileIndex == null || _uiFileStep == null)
            return;

        if (_uiPendingFilePos < 0 || _uiPendingFilePos >= _uiPendingFileIdxs.Count)
            return;

        int fileIdx = _uiPendingFileIdxs[_uiPendingFilePos];
        LoadCandlesForFile(fileIdx);

        int cursor = _uiLastCandleCursorByFile.TryGetValue(fileIdx, out int savedCursor)
            ? Math.Min(savedCursor, checked((int)_uiCandleIndex!.Count - 1))
            : 0;
        _uiCandleStep = _uiCandleIndex!.CandlesNext(cursor, UiCandleRange);
        ApplyCandleStepToWindow(_uiCandleStep, replaceWindow: true, resetView);

        _uiCurrentFileIdx = fileIdx;
    }

    private void LoadCandlesForCurrentPreviousFileStep(bool resetView)
    {
        if (_uiFileIndex == null || _uiFileStepPrevious == null)
            return;

        if (_uiPendingPreviousFilePos < 0 || _uiPendingPreviousFilePos >= _uiPendingPreviousFileIdxs.Count)
            return;

        int fileIdx = _uiPendingPreviousFileIdxs[_uiPendingPreviousFilePos];
        LoadCandlesForFile(fileIdx);

        int startCursor = _uiLastCandleCursorByFile.TryGetValue(fileIdx, out int savedCursor)
            ? Math.Min(savedCursor, checked((int)_uiCandleIndex!.Count - 1))
            : Math.Max(0, checked((int)_uiCandleIndex!.Count - 1));
        _uiCandleStepPrevious = _uiCandleIndex.CandlesPrevious(startCursor, UiCandleRange);
        ApplyPreviousCandleStepToWindow(
            _uiCandleStepPrevious,
            replaceWindow: true,
            resetView);

        _uiCurrentFileIdx = fileIdx;
    }

    private void LoadCandlesForFile(int fileIdx)
    {
        if (_uiFileIndex == null)
            return;

        var (startYmd, endYmd) = _uiFileIndex.Read(fileIdx);

        string filePath = GetCandleDataPath(startYmd, endYmd);

        _uiCandleIndex?.Dispose();
        _uiCandleIndex = new CandleIndex();
        _uiCandleIndex.Load(filePath);
        _loadedRectangleFile = fileIdx;

    }

    private void CompleteViewUpdate(bool resetView)
    {
        if (resetView)
        {
            _xInited = false;
            _yInited = false;
        }
    }

    private void RebuildIndicatorsFromRing(bool replayOnly = false)
    {
        SyncRectangles(replayOnly);
        ResetIndicators();
        if (_indicators.Count == 0) return;

        FeedFixedIndicators();
        int lastDisplayedIndex = GetLastDisplayedCandleIndex();
        for (int i = 0; i <= lastDisplayedIndex; i++)
        {
            FeedIndicators(
                RingTsAtLogical(i),
                GetO(i),
                GetH(i),
                GetL(i),
                GetC(i),
                GetV(i),
                GetSym(i));
        }
    }

    private void ApplyCandleStepToWindow(
        CandleIndex.CandleCursorStep step,
        bool replaceWindow,
        bool resetView)
    {
        if (replaceWindow || _ringCount == 0)
        {
            RingClear();

            int firstValidIdx = -1;
            int validCount = 0;
            for (int i = 0; i < step.Window.Count; i++)
            {
                if (step.Window[i].Idx != -1)
                    validCount++;
            }
            int remainingToSkip = Math.Max(0, validCount - WindowCount);

            for (int i = 0; i < step.Window.Count; i++)
            {
                var candle = step.Window[i];
                if (candle.Idx == -1)
                    continue;

                if (remainingToSkip > 0)
                {
                    remainingToSkip--;
                    continue;
                }

                if (firstValidIdx == -1)
                    firstValidIdx = candle.Idx;

                RingPushBack(
                    candle.Ts,
                    candle.O,
                    candle.H,
                    candle.L,
                    candle.C,
                    candle.V,
                    candle.Sym);
            }

            _ringFirstGlobalIdx = Math.Max(0, firstValidIdx);
            RebuildIndicatorsFromRing();
        }
        else
        {
            RingPopFront(step.Removed.Count);

            for (int i = 0; i < step.Added.Count; i++)
            {
                var candle = step.Added[i];
                if (candle.Idx == -1)
                    continue;

                RingPushBack(
                    candle.Ts,
                    candle.O,
                    candle.H,
                    candle.L,
                    candle.C,
                    candle.V,
                    candle.Sym);
            }

            RebuildIndicatorsFromRing();
        }

        _windowLoaded = _ringCount;
        _windowStart = _ringFirstGlobalIdx;
        _fileCount = _uiCandleIndex?.Count ?? 0;

        CompleteViewUpdate(resetView);

        InvalidateVisual();
    }

    private void ApplyPreviousCandleStepToWindow(
        CandleIndex.CandleCursorStepPrevious step,
        bool replaceWindow,
        bool resetView)
    {
        if (replaceWindow || _ringCount == 0)
        {
            RingClear();

            int firstValidIdx = -1;
            int validCount = 0;
            for (int i = 0; i < step.Window.Count; i++)
            {
                if (step.Window[i].Idx != -1)
                    validCount++;
            }
            int remainingToSkip = Math.Max(0, validCount - WindowCount);

            for (int i = 0; i < step.Window.Count; i++)
            {
                var candle = step.Window[i];
                if (candle.Idx == -1)
                    continue;

                if (remainingToSkip > 0)
                {
                    remainingToSkip--;
                    continue;
                }

                if (firstValidIdx == -1)
                    firstValidIdx = candle.Idx;

                RingPushBack(
                    candle.Ts,
                    candle.O,
                    candle.H,
                    candle.L,
                    candle.C,
                    candle.V,
                    candle.Sym);
            }

            _ringFirstGlobalIdx = Math.Max(0, firstValidIdx);
            RebuildIndicatorsFromRing();
        }
        else
        {
            RingPopBack(step.Removed.Count);

            for (int i = step.Added.Count - 1; i >= 0; i--)
            {
                var candle = step.Added[i];
                if (candle.Idx == -1)
                    continue;

                RingPushFront(
                    candle.Ts,
                    candle.O,
                    candle.H,
                    candle.L,
                    candle.C,
                    candle.V,
                    candle.Sym);
            }

            RebuildIndicatorsFromRing();
        }

        _windowLoaded = _ringCount;
        _windowStart = _ringFirstGlobalIdx;
        _fileCount = _uiCandleIndex?.Count ?? 0;

        CompleteViewUpdate(resetView);

        InvalidateVisual();
    }

    private bool AdvanceCandlesNext()
    {
        if (_uiFileIndex == null)
            return false;

        if (_uiCurrentFileIdx < 0)
            return false;

        if (_uiCandleStep is null &&
            _uiCandleStepPrevious is not null &&
            _uiCandleIndex is not null)
        {
            int nextCursor = _uiCandleStepPrevious.CurrentIdx + UiCandleRange + 1;
            if (nextCursor < _uiCandleIndex.Count)
            {
                _uiCandleIndex.ResetCursor();
                _uiCandleStep = _uiCandleIndex.CandlesNext(nextCursor, UiCandleRange);
                ApplyCandleStepToWindow(
                    _uiCandleStep,
                    replaceWindow: true,
                    resetView: false);
                ResetPreviousNavigationState();
                return true;
            }
        }

        if (_uiFileStep == null || _uiCandleStep == null)
        {
            if (_uiCandleIndex == null)
                return false;

            RebuildNextNavigationStateFromCurrentPosition();

            if (_uiFileStep == null || _uiCandleStep == null)
                return false;
        }

        if (_uiCandleStep.NextCursorIdx != -1)
        {
            _uiCandleStep = _uiCandleIndex!.CandlesNext(_uiCandleStep.NextCursorIdx, UiCandleRange);
            ApplyCandleStepToWindow(_uiCandleStep, replaceWindow: false, resetView: false);
            ResetPreviousNavigationState();
            return true;
        }

        if (MoveToNextPendingFileInCurrentStep())
        {
            RememberCurrentFileCursor();
            LoadCandlesForCurrentFileStep(resetView: false);
            ResetPreviousNavigationState();
            return _uiCandleStep != null && _windowLoaded > 0;
        }

        if (_uiFileStep.NextCursorIdx == -1)
            return false;

        _uiFileStep = _uiFileIndex.FilesNext(_uiFileStep.NextCursorIdx, UiFileRange);

        if (_uiFileStep.CurrentIdx < 0)
            return false;

        SetPendingFilesFromStep(_uiFileStep, useWindow: false);

        if (_uiPendingFileIdxs.Count == 0)
            return false;

        RememberCurrentFileCursor();
        LoadCandlesForCurrentFileStep(resetView: false);
        ResetPreviousNavigationState();
        return _uiCandleStep != null && _windowLoaded > 0;
    }

    private bool AdvanceCandlesPrevious()
    {
        if (_uiFileIndex == null)
            return false;

        if (_uiCurrentFileIdx < 0)
            return false;

        if (_uiCandleStepPrevious is null &&
            _uiCandleStep is not null &&
            _uiCandleIndex is not null)
        {
            int previousCursor = _uiCandleStep.CurrentIdx - UiCandleRange - 1;
            if (previousCursor >= 0)
            {
                _uiCandleIndex.ResetCursorPrevious();
                _uiCandleStepPrevious = _uiCandleIndex.CandlesPrevious(
                    previousCursor,
                    UiCandleRange);
                ApplyPreviousCandleStepToWindow(
                    _uiCandleStepPrevious,
                    replaceWindow: true,
                    resetView: false);
                ResetNextNavigationState();
                return true;
            }
        }

        if (_uiFileStepPrevious == null || _uiCandleStepPrevious == null)
        {
            if (_uiCandleIndex == null)
                return false;

            RebuildPreviousNavigationStateFromCurrentPosition();

            if (_uiFileStepPrevious == null || _uiCandleStepPrevious == null)
                return false;
        }

        if (_uiCandleIndex != null && _uiCandleStepPrevious.PreviousCursorIdx != -1)
        {
            _uiCandleStepPrevious = _uiCandleIndex.CandlesPrevious(_uiCandleStepPrevious.PreviousCursorIdx, UiCandleRange);
            ApplyPreviousCandleStepToWindow(
                _uiCandleStepPrevious,
                replaceWindow: false,
                resetView: false);
            ResetNextNavigationState();
            return true;
        }

        if (MoveToPreviousPendingFileInCurrentStep())
        {
            RememberCurrentFileCursor();
            LoadCandlesForCurrentPreviousFileStep(resetView: false);
            ResetNextNavigationState();
            return _uiCandleStepPrevious != null && _windowLoaded > 0;
        }

        if (_uiFileStepPrevious == null || _uiFileStepPrevious.PreviousCursorIdx == -1)
            return false;

        _uiFileStepPrevious = _uiFileIndex.FilesPrevious(_uiFileStepPrevious.PreviousCursorIdx, UiFileRange);
        if (_uiFileStepPrevious.CurrentIdx < 0)
            return false;

        SetPendingPreviousFilesFromStep(_uiFileStepPrevious, useWindow: false, currentFileIdx: _uiCurrentFileIdx);

        if (_uiPendingPreviousFileIdxs.Count == 0)
            return false;

        RememberCurrentFileCursor();
        LoadCandlesForCurrentPreviousFileStep(resetView: false);
        ResetNextNavigationState();
        return _uiCandleStepPrevious != null && _windowLoaded > 0;
    }

    private void SetPendingFilesFromStep(FileIndex.FileCursorStep step, bool useWindow)
    {
        _uiPendingFileIdxs.Clear();

        var source = useWindow ? step.Window : step.Added;

        foreach (var file in source)
        {
            if (file.Idx == -1)
                continue;

            _uiPendingFileIdxs.Add(file.Idx);
        }

        _uiPendingFilePos = 0;
    }

    private void SetPendingPreviousFilesFromStep(
        FileIndex.FileCursorStepPrevious step,
        bool useWindow,
        int currentFileIdx)
    {
        _uiPendingPreviousFileIdxs.Clear();

        var source = useWindow ? step.Window : step.Added;

        foreach (var file in source)
        {
            if (file.Idx == -1)
                continue;

            if (file.Idx >= currentFileIdx)
                continue;

            _uiPendingPreviousFileIdxs.Add(file.Idx);
        }

        _uiPendingPreviousFileIdxs.Sort();
        _uiPendingPreviousFileIdxs.Reverse();

        _uiPendingPreviousFilePos = -1;
    }

    private bool MoveToNextPendingFileInCurrentStep()
    {
        if (_uiPendingFileIdxs.Count == 0)
            return false;

        int nextPos = _uiPendingFilePos + 1;
        if (nextPos >= _uiPendingFileIdxs.Count)
            return false;

        _uiPendingFilePos = nextPos;
        return true;
    }

    private bool MoveToPreviousPendingFileInCurrentStep()
    {
        if (_uiPendingPreviousFileIdxs.Count == 0)
            return false;

        int nextPos = _uiPendingPreviousFilePos + 1;
        if (nextPos >= _uiPendingPreviousFileIdxs.Count)
            return false;

        _uiPendingPreviousFilePos = nextPos;
        return true;
    }
}
