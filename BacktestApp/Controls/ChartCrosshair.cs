using Avalonia;
using Avalonia.Media;
using System;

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

    private static readonly Color RewindShadeColor =
        Color.FromArgb(RewindShadeAlpha, 0, 0, 0);

    private static readonly IBrush RewindShadeBrush =
        new SolidColorBrush(RewindShadeColor);

    public ChartCrosshairMode Mode { get; set; }
    public bool IsVisible { get; private set; }
    public Point PointerPosition { get; private set; }
    public int HoveredCandleIndex { get; private set; } = -1;

    public ChartCrosshairStyle Style
    {
        get
        {
            bool rewind = Mode == ChartCrosshairMode.Rewind;
            ChartAxisLabelStyle labelStyle = ChartAxisLabelRenderer.Shared.GetStyle(
                rewind
                    ? ChartAxisLabelVariant.Accent
                    : ChartAxisLabelVariant.Standard);
            return new ChartCrosshairStyle(
                true,
                !rewind,
                !rewind,
                rewind ? ChartPalette.Accent : ChartPalette.Text,
                labelStyle.Background,
                labelStyle.Foreground,
                rewind,
                rewind ? RewindShadeColor : Colors.Transparent);
        }
    }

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

        ChartAxisLabelVariant variant = Mode == ChartCrosshairMode.Rewind
            ? ChartAxisLabelVariant.Accent
            : ChartAxisLabelVariant.Standard;
        ChartAxisLabelRenderer renderer = ChartAxisLabelRenderer.Shared;
        renderer.DrawMeasured(
            context,
            label,
            variant,
            size =>
            {
                double maxLeft = Math.Max(plot.Left, plot.Right - size.Width);
                double left = Math.Clamp(
                    centerX - size.Width / 2,
                    plot.Left,
                    maxLeft);
                return new Rect(left, plot.Bottom, size.Width, size.Height);
            },
            centerText: true);
    }

    public void RenderYAxisLabel(
        DrawingContext context,
        Rect plot,
        double centerY,
        string? label)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!TryGetYAxisLabelBounds(plot, centerY, label, out Rect bounds))
            return;
        ChartAxisLabelRenderer.Shared.Draw(
            context,
            label!,
            bounds,
            ChartAxisLabelVariant.Standard,
            centerText: true);
    }

    internal bool TryGetYAxisLabelBounds(
        Rect plot,
        double centerY,
        string? label,
        out Rect bounds)
    {
        bounds = default;
        if (!IsVisible || Mode != ChartCrosshairMode.Standard || string.IsNullOrEmpty(label))
            return false;
        Size size = ChartAxisLabelRenderer.Shared.Measure(
            label,
            ChartAxisLabelVariant.Standard);
        double top = Math.Clamp(
            centerY - size.Height / 2,
            plot.Top,
            Math.Max(plot.Top, plot.Bottom - size.Height));
        bounds = new Rect(0, top, plot.Left - 2, size.Height);
        return true;
    }
}
