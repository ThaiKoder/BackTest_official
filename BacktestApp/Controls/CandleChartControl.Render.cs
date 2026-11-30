// rendu uniquement

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using System;
using System.Globalization;
using MarketData.Core;

namespace BacktestApp.Controls;

public sealed partial class CandleChartControl
{
    private static readonly IBrush BgBrush =
        (IBrush?)Application.Current?.FindResource("Color.Background") ?? Brushes.Black;

    private static readonly IBrush AxisBgBrush =
        (IBrush?)Application.Current?.FindResource("Color.Background") ?? Brushes.Black;

    private static readonly Pen AxisPen =
        new Pen(new SolidColorBrush(ChartPalette.Surface), 1);

    private static readonly Pen GridPen =
        new Pen(new SolidColorBrush(ChartPalette.Surface), 1);

    private static readonly IBrush LabelBrush =
        new SolidColorBrush(ChartPalette.Text);

    private static readonly Pen WickPen =
        new Pen(new SolidColorBrush(ChartPalette.Positive), 1);

    private static readonly IBrush UpBrush =
        new SolidColorBrush(ChartPalette.Positive);

    private static readonly IBrush DownBrush =
        new SolidColorBrush(ChartPalette.Negative);

    private static readonly Pen DownWickPen =
        new Pen(DownBrush, 1);

    private static readonly Pen CurrentPricePen =
        new Pen(
            new SolidColorBrush(ChartPalette.Text),
            1,
            dashStyle: new DashStyle(new double[] { 2, 2 }, 0));

    private static readonly IBrush CurrentPriceLabelBrush =
        new SolidColorBrush(ChartPalette.Text);

    private static readonly IBrush CurrentPriceTextBrush =
        new SolidColorBrush(ChartPalette.Background);

    // Crosshair pointillé
    private static readonly Pen CrosshairPen =
        new Pen(
            new SolidColorBrush(ChartPalette.Text),
            1,
            dashStyle: new DashStyle(new double[] { 6, 6 }, 0));

    private static readonly IBrush RewindGuideBrush =
        new SolidColorBrush(ChartPalette.Accent);

    private static readonly Pen RewindGuidePen =
        new Pen(RewindGuideBrush, 1);

    private static readonly double[] NicePriceSteps =
    {
        0.0001, 0.0002, 0.0005,
        0.001,  0.002,  0.005,
        0.01,   0.02,   0.05,
        0.1,    0.2,    0.5,
        1.0,    2.0,    5.0,
        10.0,   20.0,   50.0,
        100.0,  200.0,  500.0,
        1000.0, 2000.0, 5000.0
    };

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);

        var bounds = new Rect(0, 0, Bounds.Width, Bounds.Height);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var plot = GetPlotRect(bounds);
        if (plot.Width <= 0 || plot.Height <= 0) return;

        var bgBrush = (IBrush?)Application.Current?.FindResource("Color.Background") ?? Brushes.Black;
        ctx.FillRectangle(bgBrush, bounds);

        if (_windowLoaded <= 0) return;

        if (!_xInited)
        {
            InitViewXFromWindow(plot);
            _xInited = true;
        }

        if (!_yInited)
        {
            AutoScaleYFromWindow(plot);
            _yInited = true;
        }

        ClampCenterTimeToWindow(plot);

        double visiblePriceRange = plot.Height * _pricePerPixel;
        _visibleMinPrice = _centerPrice - visiblePriceRange / 2.0;
        _visibleMaxPrice = _centerPrice + visiblePriceRange / 2.0;
        if (_visibleMaxPrice <= _visibleMinPrice)
            _visibleMaxPrice = _visibleMinPrice + 1e-9;

        UpdateYAxisTicks(plot);
        UpdateXAxisTicks(plot);

        double bodyW = ComputeBodyWidthWindow();

        using (ctx.PushClip(plot))
        {
            DrawGrid(ctx, plot);

            for (int i = 0; i < _windowLoaded; i++)
            {
                double tSec = TsNsToEpochSeconds(GetTs(i));
                double xCenter = WorldTimeToScreenX(tSec, plot);

                if (xCenter < plot.Left - 100 || xCenter > plot.Right + 100)
                    continue;

                double o = GetO(i) / PriceScale;
                double h = GetH(i) / PriceScale;
                double l = GetL(i) / PriceScale;
                double cl = GetC(i) / PriceScale;

                double yH = PriceToY(h, plot);
                double yL = PriceToY(l, plot);
                double yO = PriceToY(o, plot);
                double yC = PriceToY(cl, plot);

                bool up = cl >= o;
                var brush = up ? UpBrush : DownBrush;

                ctx.DrawLine(up ? WickPen : DownWickPen, new Point(xCenter, yH), new Point(xCenter, yL));

                double top = Math.Min(yO, yC);
                double bot = Math.Max(yO, yC);

                double height = Math.Max(2, bot - top);
                var body = new Rect(xCenter - bodyW / 2, top, bodyW, height);
                ctx.FillRectangle(brush, body);
            }

            // IMPORTANT : les killzones sont dessinées ici
            DrawIndicators(ctx, plot);

            // Crosshair souris
            DrawMouseCrosshair(ctx, plot);
        }

        var leftAxisRect = new Rect(0, 0, plot.Left, bounds.Height);
        ctx.FillRectangle(AxisBgBrush, leftAxisRect);

        var bottomAxisRect = new Rect(0, plot.Bottom, bounds.Width, bounds.Height - plot.Bottom);
        ctx.FillRectangle(AxisBgBrush, bottomAxisRect);

        ctx.DrawLine(AxisPen, new Point(plot.Left, plot.Top), new Point(plot.Left, plot.Bottom));
        ctx.DrawLine(AxisPen, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));

        using (ctx.PushClip(leftAxisRect))
        {
            DrawYAxisSimple(ctx, plot, AxisPen, LabelBrush);
        }

        using (ctx.PushClip(bottomAxisRect))
        {
            DrawXAxisSimple(ctx, plot, AxisPen, LabelBrush);
        }

        DrawCurrentPrice(ctx, plot);
        DrawCrosshairDateLabel(ctx, plot);
    }

    private void DrawGrid(DrawingContext ctx, Rect plot)
    {
        for (int i = 0; i < _yTickCount; i++)
        {
            double y = _yTickPixels[i];
            ctx.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
        }

        for (int i = 0; i < _xTickCount; i++)
        {
            double x = _xTickPixels[i];
            ctx.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
    }

    private void DrawCurrentPrice(DrawingContext ctx, Rect plot)
    {
        int lastVisibleIndex = -1;
        for (int i = 0; i < _windowLoaded; i++)
        {
            double x = WorldTimeToScreenX(TsNsToEpochSeconds(GetTs(i)), plot);
            if (x >= plot.Left && x <= plot.Right)
                lastVisibleIndex = i;
        }

        if (lastVisibleIndex < 0)
            return;

        double price = GetC(lastVisibleIndex) / PriceScale;
        double y = PriceToY(price, plot);
        if (y < plot.Top || y > plot.Bottom)
            return;

        ctx.DrawLine(CurrentPricePen, new Point(plot.Left, y), new Point(plot.Right, y));

        string label = FormatYAxisLabel(price, _yTickStepPrice);
        var text = new FormattedText(
            label,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            10,
            CurrentPriceTextBrush);
        double labelHeight = Math.Max(15, text.Height + 2);
        var labelRect = new Rect(0, y - labelHeight / 2, plot.Left - 2, labelHeight);
        ctx.FillRectangle(CurrentPriceLabelBrush, labelRect);
        ctx.DrawText(text, new Point(4, y - text.Height / 2));
    }

    private void DrawMouseCrosshair(DrawingContext ctx, Rect plot)
    {
        if (!_hasMouseInPlot)
            return;

        double x = GetCrosshairX(plot);
        double y = Clamp(_mousePlotPosition.Y, plot.Top, plot.Bottom);

        if (_isRewindMode)
        {
            ctx.DrawLine(RewindGuidePen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            return;
        }

        ctx.DrawLine(CrosshairPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        ctx.DrawLine(CrosshairPen, new Point(plot.Left, y), new Point(plot.Right, y));
    }

    private double GetCrosshairX(Rect plot)
    {
        if (_hoverLocalIndex >= 0 && _hoverLocalIndex < _windowLoaded)
        {
            double candleTime = TsNsToEpochSeconds(GetTs(_hoverLocalIndex));
            return Clamp(WorldTimeToScreenX(candleTime, plot), plot.Left, plot.Right);
        }

        return Clamp(_mousePlotPosition.X, plot.Left, plot.Right);
    }

    private void DrawCrosshairDateLabel(DrawingContext ctx, Rect plot)
    {
        if (!_hasMouseInPlot ||
            _hoverLocalIndex < 0 ||
            _hoverLocalIndex >= _windowLoaded)
        {
            return;
        }

        string label = FormatCrosshairDate(GetTs(_hoverLocalIndex));
        var text = new FormattedText(
            label,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            10,
            CurrentPriceTextBrush);
        double width = text.Width + 10;
        double height = Math.Max(15, text.Height + 2);
        double centerX = GetCrosshairX(plot);
        double left = Clamp(centerX - width / 2, plot.Left, plot.Right - width);
        var labelRect = new Rect(left, plot.Bottom, width, height);
        ctx.FillRectangle(CurrentPriceLabelBrush, labelRect);
        ctx.DrawText(text, new Point(left + 5, plot.Bottom + (height - text.Height) / 2));
    }

    internal static string FormatCrosshairDate(long timestampNs)
    {
        long seconds = timestampNs / MarketDataFormat.NanosecondsPerSecond;
        return DateTimeOffset
            .FromUnixTimeSeconds(seconds)
            .UtcDateTime
            .ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
    }

    private int GetXAxisStepSeconds()
    {
        const double MinTickSpacingPx = 90.0;

        for (int i = 0; i < XAxisStepsSec.Length; i++)
        {
            double px = XAxisStepsSec[i] / _secondsPerPixel;
            if (px >= MinTickSpacingPx)
                return XAxisStepsSec[i];
        }

        return XAxisStepsSec[XAxisStepsSec.Length - 1];
    }

    private static double AlignTimeDown(double timeSec, int stepSec)
    {
        return Math.Floor(timeSec / stepSec) * stepSec;
    }

    private void UpdateXAxisTicks(Rect plot)
    {
        _xTickCount = 0;
        _xTickStepSec = GetXAxisStepSeconds();

        double leftTime = ScreenXToWorldTime(plot.Left, plot);
        double rightTime = ScreenXToWorldTime(plot.Right, plot);

        double t = AlignTimeDown(leftTime, _xTickStepSec);

        while (t <= rightTime + _xTickStepSec && _xTickCount < MaxAxisTicks)
        {
            double x = WorldTimeToScreenX(t, plot);

            if (x >= plot.Left && x <= plot.Right)
            {
                _xTickTimes[_xTickCount] = t;
                _xTickPixels[_xTickCount] = x;
                _xTickCount++;
            }

            t += _xTickStepSec;
        }
    }

    internal static string FormatXAxisLabel(double timeSec, int stepSec)
    {
        DateTime utc = DateTimeOffset
            .FromUnixTimeSeconds((long)timeSec)
            .UtcDateTime;

        if (stepSec < 3_600)
            return utc.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (stepSec < 24 * 3_600)
            return utc.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
        return utc.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    private void DrawYAxisSimple(DrawingContext ctx, Rect plot, Pen axisPen, IBrush labelBrush)
    {
        for (int i = 0; i < _yTickCount; i++)
        {
            double y = _yTickPixels[i];
            double price = _yTickPrices[i];

            string label = FormatYAxisLabel(price, _yTickStepPrice);

            var ft = new FormattedText(
                label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Inter"),
                10,
                labelBrush);

            double textX = 6;
            double textY = y - ft.Height / 2.0;

            ctx.DrawText(ft, new Point(textX, textY));
        }
    }

    private void DrawXAxisSimple(DrawingContext ctx, Rect plot, Pen axisPen, IBrush labelBrush)
    {
        for (int i = 0; i < _xTickCount; i++)
        {
            double x = _xTickPixels[i];
            double timeSec = _xTickTimes[i];

            string label = FormatXAxisLabel(timeSec, _xTickStepSec);
            DrawText(ctx, label, x - 20, plot.Bottom + 5, labelBrush);
        }
    }

    private static void DrawText(DrawingContext ctx, string text, double x, double y, IBrush brush)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            10,
            brush);

        ctx.DrawText(ft, new Point(x, y));
    }

    private static Rect GetPlotRect(Rect bounds)
    {
        const double leftAxisW = 66;
        const double bottomAxisH = 24;
        const double topPad = 8;

        return new Rect(
            x: leftAxisW,
            y: topPad,
            width: Math.Max(0, bounds.Width - leftAxisW),
            height: Math.Max(0, bounds.Height - bottomAxisH - topPad)
        );
    }

    private double GetYAxisStepPrice(Rect plot)
    {
        const int TargetTickCount = 8;

        double visibleRange = plot.Height * _pricePerPixel;
        if (visibleRange <= 0 || !double.IsFinite(visibleRange))
            return 1.0;

        double rawStep = visibleRange / TargetTickCount;
        return GetNiceStep(rawStep);
    }

    private static double AlignPriceDown(double price, double step)
    {
        return Math.Floor(price / step) * step;
    }

    private void UpdateYAxisTicks(Rect plot)
    {
        _yTickCount = 0;
        _yTickStepPrice = GetYAxisStepPrice(plot);

        double minPrice = _centerPrice - (plot.Height * _pricePerPixel) / 2.0;
        double maxPrice = _centerPrice + (plot.Height * _pricePerPixel) / 2.0;

        double p = AlignPriceDown(minPrice, _yTickStepPrice);

        while (p <= maxPrice + _yTickStepPrice && _yTickCount < MaxAxisTicks)
        {
            double y = PriceToY(p, plot);

            if (y >= plot.Top && y <= plot.Bottom)
            {
                _yTickPrices[_yTickCount] = p;
                _yTickPixels[_yTickCount] = y;
                _yTickCount++;
            }

            p += _yTickStepPrice;
        }
    }

    private static string FormatYAxisLabel(double price, double step)
    {
        if (!double.IsFinite(price))
            return "-";

        double displayStep = Math.Abs(step);
        int decimalPlaces = displayStep is > 0 and < 1
            ? Math.Clamp((int)Math.Ceiling(-Math.Log10(displayStep)), 0, 8)
            : 0;

        return price.ToString($"F{decimalPlaces}", CultureInfo.InvariantCulture);
    }

    private static double GetNiceStep(double rawStep)
    {
        if (rawStep <= 0 || !double.IsFinite(rawStep))
            return 1.0;

        double exponent = Math.Floor(Math.Log10(rawStep));
        double magnitude = Math.Pow(10.0, exponent);
        double normalized = rawStep / magnitude;

        double niceNormalized;
        if (normalized <= 1.0) niceNormalized = 1.0;
        else if (normalized <= 2.0) niceNormalized = 2.0;
        else if (normalized <= 5.0) niceNormalized = 5.0;
        else niceNormalized = 10.0;

        return niceNormalized * magnitude;
    }
}
