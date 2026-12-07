using Avalonia;
using Avalonia.Media;
using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Indicators;

internal readonly record struct PriceActionRenderPoint(long TimestampNanoseconds, double Price);

internal sealed record PriceActionRenderItem(
    IndicatorDisplayKind Kind,
    IReadOnlyList<PriceActionRenderPoint> Points,
    ConfirmationState State = ConfirmationState.Confirmed,
    string? Text = null,
    Guid? Identity = null);

/// <summary>
/// Rendering-only bridge between Price Action outputs and the existing chart.
/// Calculation remains owned by the core graph even when display is hidden.
/// </summary>
internal sealed class PriceActionGraphIndicatorAdapter : IGraphIndicator
{
    private IReadOnlyList<PriceActionRenderItem> _items = [];

    internal PriceActionGraphIndicatorAdapter(
        string name,
        IndicatorDisplayConfiguration display)
    {
        Name = string.IsNullOrWhiteSpace(name) ? "Price Action" : name;
        Display = display.Validate();
    }

    public string Name { get; private set; }
    internal IndicatorDisplayConfiguration Display { get; private set; }
    internal int Test_VisibleItemCount => VisibleItems().Count();
    internal IReadOnlyList<PriceActionRenderItem> Test_VisibleItems =>
        VisibleItems().ToArray();

    internal void Publish(IEnumerable<PriceActionRenderItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = items.ToArray();
    }

    internal void ConfigureDisplay(IndicatorDisplayConfiguration display) =>
        Display = display.Validate();

    internal void ConfigureName(string name) =>
        Name = string.IsNullOrWhiteSpace(name) ? "Price Action" : name.Trim();

    public void Reset() => _items = [];

    public void OnCandle(
        long ts,
        long open,
        long high,
        long low,
        long close,
        uint volume,
        byte sym,
        double priceScale)
    {
        // Intentionally empty: rendering must never duplicate core calculations.
    }

    public void Render(
        DrawingContext ctx,
        Rect plot,
        Func<long, double> tsToX,
        Func<double, double> priceToY)
    {
        if (!Display.IsVisible)
        {
            return;
        }

        var brush = new SolidColorBrush(Color.Parse(Display.Color))
        {
            Opacity = Display.Opacity
        };
        var pen = new Pen(
            brush,
            Display.Thickness,
            dashStyle: Display.Style switch
            {
                IndicatorLineStyle.Dashed => new DashStyle([6, 4], 0),
                IndicatorLineStyle.Dotted => new DashStyle([2, 3], 0),
                _ => null
            });
        foreach (PriceActionRenderItem item in VisibleItems())
        {
            DrawItem(ctx, plot, tsToX, priceToY, item, brush, pen);
        }
    }

    private IEnumerable<PriceActionRenderItem> VisibleItems()
    {
        IEnumerable<PriceActionRenderItem> filtered = _items.Where(item => item.State switch
        {
            ConfirmationState.Provisional => Display.ShowProvisional,
            ConfirmationState.Confirmed => Display.ShowConfirmed,
            ConfirmationState.Invalidated => Display.ShowInvalidated,
            _ => false
        });
        return Display.ShowHistory ? filtered : filtered.TakeLast(1);
    }

    private void DrawItem(
        DrawingContext ctx,
        Rect plot,
        Func<long, double> tsToX,
        Func<double, double> priceToY,
        PriceActionRenderItem item,
        IBrush brush,
        Pen pen)
    {
        if (item.Points.Count == 0)
        {
            return;
        }

        PriceActionRenderPoint first = item.Points[0];
        PriceActionRenderPoint last = item.Points[^1];
        double firstX = tsToX(first.TimestampNanoseconds);
        double lastX = tsToX(last.TimestampNanoseconds);
        double firstY = priceToY(first.Price);
        double lastY = priceToY(last.Price);
        switch (item.Kind)
        {
            case IndicatorDisplayKind.HorizontalLine:
                ctx.DrawLine(
                    pen,
                    new Point(Display.ExtendLeft ? plot.Left : firstX, firstY),
                    new Point(Display.ExtendRight ? plot.Right : lastX, firstY));
                break;
            case IndicatorDisplayKind.Line:
            case IndicatorDisplayKind.Segment:
                ctx.DrawLine(pen, new Point(firstX, firstY), new Point(lastX, lastY));
                break;
            case IndicatorDisplayKind.Curve:
            case IndicatorDisplayKind.NumericSeries:
                DrawSeries(ctx, item.Points, tsToX, priceToY, pen);
                break;
            case IndicatorDisplayKind.Zone:
                DrawZone(
                    ctx,
                    Display.ExtendLeft ? plot.Left : firstX,
                    Display.ExtendRight ? plot.Right : lastX,
                    firstY,
                    lastY,
                    brush,
                    pen);
                break;
            case IndicatorDisplayKind.Histogram:
                DrawHistogram(ctx, plot, item.Points, tsToX, priceToY, brush);
                break;
            case IndicatorDisplayKind.Background:
                ctx.FillRectangle(brush, plot);
                break;
            case IndicatorDisplayKind.CandleColor:
                ctx.FillRectangle(
                    brush,
                    new Rect(firstX - Display.Size / 2, plot.Top, Display.Size, plot.Height));
                break;
            case IndicatorDisplayKind.Label:
                DrawLabel(ctx, item.Text ?? Display.Text ?? Name, firstX, firstY, brush);
                break;
            case IndicatorDisplayKind.Point:
            case IndicatorDisplayKind.Marker:
                ctx.DrawEllipse(
                    brush,
                    pen,
                    new Point(firstX, firstY),
                    Display.Size / 2,
                    Display.Size / 2);
                if (!string.IsNullOrWhiteSpace(item.Text ?? Display.Text))
                {
                    DrawLabel(ctx, item.Text ?? Display.Text!, firstX, firstY, brush);
                }
                break;
            case IndicatorDisplayKind.Composite:
                DrawSeries(ctx, item.Points, tsToX, priceToY, pen);
                ctx.DrawEllipse(brush, pen, new Point(lastX, lastY),
                    Display.Size / 2, Display.Size / 2);
                break;
        }
    }

    private static void DrawSeries(
        DrawingContext ctx,
        IReadOnlyList<PriceActionRenderPoint> points,
        Func<long, double> tsToX,
        Func<double, double> priceToY,
        Pen pen)
    {
        for (int index = 1; index < points.Count; index++)
        {
            PriceActionRenderPoint previous = points[index - 1];
            PriceActionRenderPoint current = points[index];
            ctx.DrawLine(
                pen,
                new Point(tsToX(previous.TimestampNanoseconds), priceToY(previous.Price)),
                new Point(tsToX(current.TimestampNanoseconds), priceToY(current.Price)));
        }
    }

    private static void DrawZone(
        DrawingContext ctx,
        double firstX,
        double lastX,
        double firstY,
        double lastY,
        IBrush brush,
        Pen pen)
    {
        var rect = new Rect(
            new Point(Math.Min(firstX, lastX), Math.Min(firstY, lastY)),
            new Point(Math.Max(firstX, lastX), Math.Max(firstY, lastY)));
        ctx.FillRectangle(brush, rect);
        ctx.DrawRectangle(null, pen, rect);
    }

    private void DrawHistogram(
        DrawingContext ctx,
        Rect plot,
        IReadOnlyList<PriceActionRenderPoint> points,
        Func<long, double> tsToX,
        Func<double, double> priceToY,
        IBrush brush)
    {
        foreach (PriceActionRenderPoint point in points)
        {
            double x = tsToX(point.TimestampNanoseconds);
            double y = priceToY(point.Price);
            ctx.FillRectangle(
                brush,
                new Rect(x - Display.Size / 2, y, Display.Size, Math.Max(0, plot.Bottom - y)));
        }
    }

    private void DrawLabel(
        DrawingContext ctx,
        string text,
        double x,
        double y,
        IBrush brush)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            Display.Size,
            brush);
        Point position = Display.Position switch
        {
            IndicatorLabelPosition.Above => new Point(x - formatted.Width / 2, y - formatted.Height - 4),
            IndicatorLabelPosition.Below => new Point(x - formatted.Width / 2, y + 4),
            IndicatorLabelPosition.Left => new Point(x - formatted.Width - 4, y - formatted.Height / 2),
            IndicatorLabelPosition.Right => new Point(x + 4, y - formatted.Height / 2),
            IndicatorLabelPosition.Center => new Point(x - formatted.Width / 2, y - formatted.Height / 2),
            _ => new Point(x + 4, y - formatted.Height - 4)
        };
        ctx.DrawText(formatted, position);
    }
}
