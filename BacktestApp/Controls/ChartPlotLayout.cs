using Avalonia;
using System;

namespace BacktestApp.Controls;

internal static class ChartPlotLayout
{
    internal const double LeftAxisWidth = 66;
    internal const double BottomAxisHeight = 24;
    internal const double TopPadding = 8;

    internal static Rect GetPlotRect(Rect bounds) => new(
        LeftAxisWidth,
        TopPadding,
        Math.Max(0, bounds.Width - LeftAxisWidth),
        Math.Max(0, bounds.Height - BottomAxisHeight - TopPadding));
}
