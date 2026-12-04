using Avalonia;
using System;
using System.Security.Cryptography;

namespace BacktestApp.Controls;

public sealed partial class CandleChartControl
{
    public void ResetViewport()
    {
        if (_windowLoaded <= 0)
            return;

        Rect plot = GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));
        if (plot.Width <= 0 || plot.Height <= 0)
            return;

        ApplyInitialViewport(plot);
        InvalidateVisual();
    }

    private void ApplyInitialViewport(Rect plot)
    {
        InitViewXFromWindow(plot);
        AutoScaleYFromWindow(plot);
        _xInited = true;
        _yInited = true;
    }

    // =========================
    // Init X/Y (une seule fois)
    // =========================
    private void InitViewXFromWindow(Rect plot)
    {
        if (_windowLoaded <= 0) return;

        double dt = EstimateDtSecondsWindow();
        if (dt <= 0) dt = 60;

        double candleAreaWidth = Math.Max(
            1.0,
            plot.Width * (1.0 - InitialRightMarginFraction));
        int visibleIntervals = Math.Max(1, InitialVisibleCandleCount - 1);
        _secondsPerPixel = (visibleIntervals * dt) / candleAreaWidth;

        double lastT = TsNsToEpochSeconds(RingTsAtLogical(_windowLoaded - 1));
        double lastCandlePosition = 1.0 - InitialRightMarginFraction;
        _centerTimeSec = lastT -
            ((lastCandlePosition - 0.5) * plot.Width * _secondsPerPixel);

        ClampCenterTimeToWindow(plot);
    }

    private void AutoScaleYFromWindow(Rect plot)
    {
        if (_windowLoaded <= 0) return;
        if (plot.Height <= 0) return;

        double minP = double.PositiveInfinity;
        double maxP = double.NegativeInfinity;

        int lastDisplayedIndex = GetLastDisplayedCandleIndex();
        for (int i = 0; i <= lastDisplayedIndex; i++)
        {
            double time = TsNsToEpochSeconds(RingTsAtLogical(i));
            double x = WorldTimeToScreenX(time, plot);
            if (x < plot.Left || x > plot.Right)
                continue;

            double low = GetL(i) / PriceScale;
            double high = GetH(i) / PriceScale;
            if (low < minP) minP = low;
            if (high > maxP) maxP = high;
        }

        if (!double.IsFinite(minP) || !double.IsFinite(maxP) || maxP <= minP)
        {
            minP = 0;
            maxP = 1;
        }

        _centerPrice = (minP + maxP) * 0.5;
        double candleHeightFraction = 1.0 - 2.0 * InitialVerticalMarginFraction;
        _pricePerPixel = ((maxP - minP) / candleHeightFraction) / plot.Height;
        if (_pricePerPixel <= 0) _pricePerPixel = 1e-6;
    }

    // =========================
    // Clamp centre X (anti “centre dans le futur”)
    // =========================
    private void ClampCenterTimeToWindow(Rect plot)
    {
        if (_windowLoaded <= 0) return;

        int lastDisplayedIndex = GetLastDisplayedCandleIndex();
        if (lastDisplayedIndex < 0) return;

        double firstT = TsNsToEpochSeconds(RingTsAtLogical(0));
        double lastT = TsNsToEpochSeconds(RingTsAtLogical(lastDisplayedIndex)) +
            GetActiveCandleDurationSeconds();

        double minCenter = firstT;
        double maxCenter = lastT;

        if (_centerTimeSec < minCenter) _centerTimeSec = minCenter;
        if (_centerTimeSec > maxCenter) _centerTimeSec = maxCenter;
    }

    // =========================
    // Helpers: X/Y mapping
    // =========================
    private double WorldTimeToScreenX(double timeSec, Rect plot)
    {
        double dxSec = timeSec - _centerTimeSec;
        double dxPx = dxSec / _secondsPerPixel;
        return (plot.Left + plot.Width / 2) + dxPx;
    }


    private double ScreenXToWorldTime(double x, Rect plot)
    {
        double dxPx = x - (plot.Left + plot.Width / 2);
        return _centerTimeSec + dxPx * _secondsPerPixel;
    }


    private double PriceToY(double price, Rect plot)
    {
        double t = (price - _visibleMinPrice) / (_visibleMaxPrice - _visibleMinPrice);
        return plot.Bottom - t * plot.Height;
    }


    private double YToPrice(double y, Rect plot)
    {
        double span = Math.Max(1e-12, _visibleMaxPrice - _visibleMinPrice);
        double t = (plot.Bottom - y) / plot.Height;
        return _visibleMinPrice + t * span;
    }

    // =========================
    // Zoom clamp & widths
    // =========================
    private double EstimateDtSecondsWindow()
    {
        if (_windowLoaded < 2) return 60.0;

        long t0 = GetTs(0);
        for (int i = 1; i < _windowLoaded; i++)
        {
            long ti = GetTs(i);
            if (ti != t0)
            {
                double a = TsNsToEpochSeconds(t0);
                double b = TsNsToEpochSeconds(ti);
                return Math.Max(1e-6, Math.Abs(b - a));
            }
        }

        return 60.0;
    }

    private void ClampZoomToGapWindow(Rect plot)
    {
        double dtSec = EstimateDtSecondsWindow();

        double maxPitch = BodyMax + GapMaxPx;

        double minSecondsPerPixel = dtSec / maxPitch;
        double maxSecondsPerPixel = CandleWindowPolicy.SecondsPerPixelForVisibleCount(
            Math.Max(1, plot.Width),
            dtSec,
            CandleWindowPolicy.MaximumVisibleCount);

        _secondsPerPixel = Clamp(_secondsPerPixel, minSecondsPerPixel, maxSecondsPerPixel);
    }


    private double ComputeBodyWidthWindow()
    {
        double dtSec = EstimateDtSecondsWindow();
        double pxPerCandle = dtSec / _secondsPerPixel;

        if (pxPerCandle < GapMinPx + 1.0)
            return Math.Max(0.5, pxPerCandle * 0.70);

        double pxClamped = Clamp(pxPerCandle, GapMinPx + 1.0, GapMaxPx + BodyMax);
        double desired = pxClamped * 0.70;
        double maxAllowedByGap = Math.Max(1.0, pxClamped - GapMinPx);

        return Clamp(desired, BodyMin, Math.Min(BodyMax, maxAllowedByGap));
    }


    // =========================
    // Prefetch margin dynamique
    // =========================
    private int GetPrefetchMargin()
    {
        return Math.Min(CandleWindowPolicy.PreloadCountPerSide, _windowLoaded / 2);
    }
}
