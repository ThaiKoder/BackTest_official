using Avalonia;
using Avalonia.Media;
using BacktestApp.Strategy;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Draws the attempts of a strategy run on the chart: numbered marker of each validated
/// step above its bar, a cross where an attempt became invalid, and the position as an
/// RR representation (take profit zone in green, stop loss zone in red, entry line) from
/// its entry to its exit. Colours distinguish the outcomes.
/// </summary>
internal static class StrategyChartLayer
{
    private static readonly IBrush StepBrush = new SolidColorBrush(Color.FromRgb(0x4F, 0x8C, 0xFF));
    private static readonly IBrush InvalidBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0x4F, 0x4F));
    private static readonly IBrush RejectedBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xA0, 0x30));
    private static readonly IBrush ProfitZone = new SolidColorBrush(Color.FromArgb(0x40, 0x2E, 0xB8, 0x72));
    private static readonly IBrush LossZone = new SolidColorBrush(Color.FromArgb(0x40, 0xE0, 0x4F, 0x4F));
    private static readonly IPen EntryPen = new Pen(Brushes.White, 1);
    private static readonly IPen InvalidPen = new Pen(InvalidBrush, 2);
    private static readonly Typeface Font = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

    internal static StrategyMarkerFilter Category(StrategyAttempt attempt) => StrategyChartIndicators.StrategyMarkerFilterOf(attempt);

    /// <param name="chartDurationNanoseconds">
    /// Duration of the candles displayed: a marker of a base bar is drawn at the centre of
    /// the chart candle that contains it (candles are aligned on the UTC epoch).
    /// </param>
    internal static void Render(DrawingContext context, Rect plot, Func<long, double> timeToX, Func<decimal, double> priceToY,
        StrategyRunner runner, StrategyMarkerFilter filter, int? highlighted = null, long? chartDurationNanoseconds = null,
        int? maxOccurrences = null)
    {
        var bars = runner.Bars;
        if (bars.Count == 0) return;
        long duration = runner.BarDurationNanoseconds;
        long candle = chartDurationNanoseconds is > 0 and long chart ? Math.Max(chart, duration) : duration;
        using var clip = context.PushClip(plot);
        // An occurrence limit keeps whole attempts (every marker and the position of each), never parts of them.
        var shown = maxOccurrences == null ? null
            : StrategyChartIndicators.Displayed(runner.Attempts, filter, maxOccurrences).Select(a => a.Number).ToHashSet();
        foreach (var attempt in runner.Attempts)
        {
            if ((Category(attempt) & filter) == 0 && attempt.Number != highlighted) continue;
            if (shown != null && !shown.Contains(attempt.Number) && attempt.Number != highlighted) continue;
            bool emphasized = attempt.Number == highlighted;
            if (attempt.Position is { EntryPrice: decimal entry, FilledAtNanoseconds: long filled } position)
            {
                double left = timeToX(filled);
                double right = timeToX(position.ExitedAtNanoseconds ?? bars[^1].TimestampNanoseconds + duration);
                double y = priceToY(entry);
                if (position.TakeProfit is decimal target) context.FillRectangle(ProfitZone, Span(left, right, y, priceToY(target)));
                context.FillRectangle(LossZone, Span(left, right, y, priceToY(position.StopLoss)));
                context.DrawLine(EntryPen, new Point(left, y), new Point(right, y));
            }
            int number = 0;
            foreach (var transition in attempt.Transitions)
            {
                if (transition.Bar < 0 || transition.Bar >= bars.Count) continue;
                var bar = bars[transition.Bar];
                long start = candle == duration ? bar.TimestampNanoseconds
                    : bar.TimestampNanoseconds - (bar.TimestampNanoseconds % candle + candle) % candle;
                double x = timeToX(start + candle / 2);
                switch (transition.Kind)
                {
                    case StrategyTransitionKind.Validated:
                    {
                        number++;
                        double y = priceToY(bar.High) - 10 - (number - 1) % 3 * 12;
                        context.DrawEllipse(StepBrush, emphasized ? new Pen(Brushes.White, 2) : null, new Point(x, y), 6, 6);
                        var text = new FormattedText(number.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight, Font, 9, Brushes.White);
                        context.DrawText(text, new Point(x - text.Width / 2, y - text.Height / 2));
                        break;
                    }
                    case StrategyTransitionKind.Invalidated or StrategyTransitionKind.Expired or StrategyTransitionKind.PersistenceBroken:
                    {
                        double y = priceToY(bar.Low) + 10;
                        context.DrawLine(InvalidPen, new Point(x - 5, y - 5), new Point(x + 5, y + 5));
                        context.DrawLine(InvalidPen, new Point(x - 5, y + 5), new Point(x + 5, y - 5));
                        break;
                    }
                    case StrategyTransitionKind.Rejected:
                        context.DrawEllipse(null, new Pen(RejectedBrush, 2), new Point(x, priceToY(bar.Low) + 10), 5, 5);
                        break;
                }
            }
        }
    }

    private static Rect Span(double left, double right, double y1, double y2) =>
        new(Math.Min(left, right), Math.Min(y1, y2), Math.Max(1, Math.Abs(right - left)), Math.Abs(y2 - y1));
}
