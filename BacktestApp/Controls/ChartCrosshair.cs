using Avalonia;
using Avalonia.Media;
using System;
using System.Globalization;

namespace BacktestApp.Controls;

internal enum ChartCrosshairMode
{
    Standard,
    Rewind
}

internal readonly record struct ChartCrosshairStyle(
    bool DrawVertical,
    bool DrawHorizontal,
    bool IsDashed,
    Color Color,
    Color LabelBackground,
    Color LabelForeground,
    bool ShadeRight,
    Color ShadeColor);

/// <summary>
/// Owns the pointer-guide state and rendering for the standard crosshair and
/// rewind modes.
/// </summary>
internal sealed class ChartCrosshair
{
    private const byte RewindShadeAlpha = 0xA8;

    private static readonly Pen StandardPen = new(
        new SolidColorBrush(ChartPalette.Text),
        1,
        dashStyle: new DashStyle(new double[] { 6, 6 }, 0));

    private static readonly Pen RewindPen = new(
        new SolidColorBrush(ChartPalette.Accent),
        1);

    private static readonly IBrush StandardLabelBackground =
        new SolidColorBrush(ChartPalette.Text);

    private static readonly IBrush StandardLabelForeground =
        new SolidColorBrush(ChartPalette.Background);

    private static readonly IBrush RewindLabelBackground =
        new SolidColorBrush(ChartPalette.Accent);

    private static readonly IBrush RewindLabelForeground =
        new SolidColorBrush(ChartPalette.OnAccent);

    private static readonly Color RewindShadeColor =
        Color.FromArgb(RewindShadeAlpha, 0, 0, 0);

    private static readonly IBrush RewindShadeBrush =
        new SolidColorBrush(RewindShadeColor);

    public ChartCrosshairMode Mode { get; set; }
    public bool IsVisible { get; private set; }
    public Point PointerPosition { get; private set; }
    public int HoveredCandleIndex { get; private set; } = -1;

    public ChartCrosshairStyle Style => Mode == ChartCrosshairMode.Rewind
        ? new ChartCrosshairStyle(
            true,
            false,
            false,
            ChartPalette.Accent,
            ChartPalette.Accent,
            ChartPalette.OnAccent,
            true,
            RewindShadeColor)
        : new ChartCrosshairStyle(
            true,
            true,
            true,
            ChartPalette.Text,
            ChartPalette.Text,
            ChartPalette.Background,
            false,
            Colors.Transparent);

    public void UpdatePointer(Point position, bool isVisible, int hoveredCandleIndex)
    {
        PointerPosition = position;
        IsVisible = isVisible;
        HoveredCandleIndex = isVisible ? hoveredCandleIndex : -1;
    }

    public void Hide()
    {
        IsVisible = false;
        HoveredCandleIndex = -1;
    }

    public double GetX(Rect plot, int candleCount, Func<int, double> getCandleX)
    {
        ArgumentNullException.ThrowIfNull(getCandleX);

        double x = HoveredCandleIndex >= 0 && HoveredCandleIndex < candleCount
            ? getCandleX(HoveredCandleIndex)
            : PointerPosition.X;

        return Math.Clamp(x, plot.Left, plot.Right);
    }

    internal Rect? GetShadeRect(Rect plot, double x)
    {
        if (!IsVisible || Mode != ChartCrosshairMode.Rewind)
            return null;

        double left = Math.Clamp(x, plot.Left, plot.Right);
        return left < plot.Right
            ? new Rect(left, plot.Top, plot.Right - left, plot.Height)
            : null;
    }

    public void RenderGuide(DrawingContext context, Rect plot, double x)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!IsVisible)
            return;

        Rect? shade = GetShadeRect(plot, x);
        if (shade is not null)
        {
            context.FillRectangle(RewindShadeBrush, shade.Value);
        }

        Pen pen = Mode == ChartCrosshairMode.Rewind ? RewindPen : StandardPen;
        context.DrawLine(pen, new Point(x, plot.Top), new Point(x, plot.Bottom));

        if (Mode == ChartCrosshairMode.Standard)
        {
            double y = Math.Clamp(PointerPosition.Y, plot.Top, plot.Bottom);
            context.DrawLine(pen, new Point(plot.Left, y), new Point(plot.Right, y));
        }
    }

    public void RenderXAxisLabel(DrawingContext context, Rect plot, double centerX, string? label)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!IsVisible || HoveredCandleIndex < 0 || string.IsNullOrEmpty(label))
            return;

        IBrush labelBackground = Mode == ChartCrosshairMode.Rewind
            ? RewindLabelBackground
            : StandardLabelBackground;
        IBrush labelForeground = Mode == ChartCrosshairMode.Rewind
            ? RewindLabelForeground
            : StandardLabelForeground;
        var text = new FormattedText(
            label,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            10,
            labelForeground);
        double width = text.Width + 10;
        double height = Math.Max(15, text.Height + 2);
        double maxLeft = Math.Max(plot.Left, plot.Right - width);
        double left = Math.Clamp(centerX - width / 2, plot.Left, maxLeft);
        var labelRect = new Rect(left, plot.Bottom, width, height);
        context.FillRectangle(labelBackground, labelRect);
        context.DrawText(text, new Point(left + 5, plot.Bottom + (height - text.Height) / 2));
    }
}
