using Avalonia;
using DatasetTool;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

public sealed partial class CandleChartControl
{
    internal int Test_WindowCount => WindowCount;
    internal int Test_CurrentFileIndex => _uiCurrentFileIdx;
    internal long Test_WindowStart => _windowStart;

    internal void Test_SetViewState(
        double centerTimeSec,
        double secondsPerPixel,
        double centerPrice,
        double pricePerPixel)
    {
        _centerTimeSec = centerTimeSec;
        _secondsPerPixel = secondsPerPixel;
        _centerPrice = centerPrice;
        _pricePerPixel = pricePerPixel;
        _xInited = true;
        _yInited = true;
    }

    internal (
        double CenterTimeSec,
        double SecondsPerPixel,
        double CenterPrice,
        double PricePerPixel,
        bool XInited,
        bool YInited) Test_GetViewState()
        => (
            _centerTimeSec,
            _secondsPerPixel,
            _centerPrice,
            _pricePerPixel,
            _xInited,
            _yInited);

    internal void Test_SetDataDirectory(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (_uiFileIndex is not null || _file is not null)
            throw new InvalidOperationException(
                "Le répertoire doit être configuré avant le chargement des données.");

        _dataDirectory = path;
        _manual.SetContext(System.IO.Path.GetFullPath(path));
    }

    internal void Test_InitializeFilesAndCandlesMode()
        => InitializeFilesAndCandlesMode();

    internal IReadOnlyList<CandleIndex.CandleItem> Test_GetRingCandles()
    {
        var result = new CandleIndex.CandleItem[_ringCount];
        for (int i = 0; i < _ringCount; i++)
        {
            result[i] = new CandleIndex.CandleItem(
                (int)(_ringFirstGlobalIdx + i),
                RingTsAtLogical(i),
                RingOAtLogical(i),
                RingHAtLogical(i),
                RingLAtLogical(i),
                RingCAtLogical(i),
                RingVAtLogical(i),
                RingSymAtLogical(i));
        }

        return result;
    }

    internal int Test_GetRingHead()
        => _ringHead;

    internal bool Test_AdvanceCandlesNext()
        => AdvanceCandlesNext();

    internal bool Test_AdvanceCandlesPrevious()
        => AdvanceCandlesPrevious();

    internal int Test_GetUiLoadedFileIdx()
        => _uiCurrentFileIdx;

    internal double Test_GetCandlePitchPixels()
        => EstimateDtSecondsWindow() / _secondsPerPixel;

    internal Rect Test_GetPlotRect()
        => GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));

    internal Point Test_ManualToPixel(ChartPoint point)
        => ManualToPixel(point, Test_GetPlotRect());

    internal double Test_PriceToY(double price)
        => PriceToYForCurrentView(price, Test_GetPlotRect());

    internal bool Test_DeleteSelectedManualObject()
        => DeleteSelectedManualObject();

    internal int Test_HoverLocalIndex => _crosshair.HoveredCandleIndex;

    internal bool Test_IsReplayCutoffActive => _replayState.IsActive;
    internal long? Test_ReplayCutoffTimestampNs =>
        _replayState.VisibleThroughTimestampNs;

    internal IReadOnlyList<CandleIndex.CandleItem> Test_GetDisplayedCandles()
    {
        int lastDisplayedIndex = GetLastDisplayedCandleIndex();
        if (lastDisplayedIndex < 0)
            return Array.Empty<CandleIndex.CandleItem>();

        var result = new CandleIndex.CandleItem[lastDisplayedIndex + 1];
        for (int i = 0; i <= lastDisplayedIndex; i++)
        {
            result[i] = new CandleIndex.CandleItem(
                checked((int)(_ringFirstGlobalIdx + i)),
                GetTs(i),
                GetO(i),
                GetH(i),
                GetL(i),
                GetC(i),
                GetV(i),
                GetSym(i));
        }

        return result;
    }

    internal double Test_GetCrosshairX()
        => GetCrosshairX(Test_GetPlotRect());

    internal (string Text, Rect Bounds)? Test_GetCrosshairPriceAxisLabel()
    {
        Rect plot = Test_GetPlotRect();
        if (!_crosshair.IsVisible || _crosshair.Mode != ChartCrosshairMode.Standard)
            return null;
        double y = Math.Clamp(_crosshair.PointerPosition.Y, plot.Top, plot.Bottom);
        string text = FormatYAxisLabel(YToPrice(y, plot));
        return _crosshair.TryGetYAxisLabelBounds(plot, y, text, out Rect bounds)
            ? (text, bounds)
            : null;
    }

    internal (
        bool DrawVertical,
        bool DrawHorizontal,
        bool IsDashed,
        Avalonia.Media.Color Color) Test_GetPointerGuideStyle()
    {
        ChartCrosshairStyle style = _crosshair.Style;
        return (style.DrawVertical, style.DrawHorizontal, style.IsDashed, style.Color);
    }

    internal double Test_GetCandleCenterX(int localIndex)
        => WorldTimeToScreenX(
            TsNsToEpochSeconds(GetTs(localIndex)),
            Test_GetPlotRect());

    internal void Test_SetReplayCutoff(long visibleThroughTimestampNs)
        => SetReplayCutoff(visibleThroughTimestampNs);

    internal IReadOnlyList<CandleIndex.CandleItem> Test_GetLastAddedCandles()
    {
        if (_uiCandleStep is null)
            return Array.Empty<CandleIndex.CandleItem>();

        return _uiCandleStep.Added.Where(candle => candle.Idx != -1).ToArray();
    }

    internal IReadOnlyList<CandleIndex.CandleItem> Test_GetLastAddedPreviousCandles()
    {
        if (_uiCandleStepPrevious is null)
            return Array.Empty<CandleIndex.CandleItem>();

        return _uiCandleStepPrevious.Added.Where(candle => candle.Idx != -1).ToArray();
    }
}
