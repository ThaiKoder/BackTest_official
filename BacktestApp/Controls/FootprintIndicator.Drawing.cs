using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace BacktestApp.Controls;

internal sealed partial class FootprintIndicator
{
    private readonly Dictionary<(string Color, int Tone), IBrush> _brushes = new();
    private readonly Dictionary<(string Value, int Size), FormattedText> _labels = new();
    private readonly Dictionary<(long Number, int Size), TextLayout> _numbers = new();

    private TextLayout Number(long number, int size)
    {
        if (_numbers.TryGetValue((number, size), out var layout)) return layout;
        if (_numbers.Count >= 2048) ClearNumbers();
        return _numbers[(number, size)] = new(number.ToString(CultureInfo.InvariantCulture),
            Typeface.Default, size, Brushes.White);
    }

    private void ClearNumbers()
    {
        foreach (var layout in _numbers.Values) layout.Dispose();
        _numbers.Clear();
    }

    private Pen? _absorptionPen;
    private IBrush? _icebergBrush;
    private static readonly Pen FormingPen = new(Brushes.Goldenrod, 1, DashStyle.Dash);
    private static readonly Pen PocPen = new(Brushes.Gold, 1.2);
    private static readonly Pen ImbalancePen = new(Brushes.White, 1);

    private FormattedText Label(string value, int size)
    {
        if (_labels.TryGetValue((value, size), out var label)) return label;
        if (_labels.Count >= 2048) _labels.Clear();
        return _labels[(value, size)] = new(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Typeface.Default, size, Brushes.White);
    }

    private IBrush Shade(string color, double fraction)
    {
        int tone = (int)Math.Round(32 * fraction);
        if (!_brushes.TryGetValue((color, tone), out var brush))
            _brushes[(color, tone)] = brush = new SolidColorBrush(Color.Parse(color),
                Options.Opacity / 100d * (.12 + .88 * tone / 32d));
        return brush;
    }

    internal double HalfWidth(double pitch) => Math.Min(Options.Width + 2, pitch * .47);

    internal void DrawBar(DrawingContext ctx, Rect plot, FootprintBar bar, double x, double pitch,
        double lowY, Func<double, double> y)
    {
        var o = Options;
        double half = HalfWidth(pitch);
        double gap = o.Body || o.Wicks ? Math.Min(2, half * .12) : 0;
        double scale = MarketDataFormat.FixedPointScale;
        double step = o.Step / scale;
        double height = Math.Abs(y(0) - y(step));
        double max = bar.Poc!.Total;
        bool split = o.Mode is not (FootprintMode.Volume or FootprintMode.Profile or FootprintMode.Delta);
        bool signals = o.Mode == FootprintMode.Imbalances;
        double Normalize(long value) => o.LogScale ? Math.Log(1d + value) / Math.Log(1 + max) : value / max;

        double offset = (step - (double)o.Tick) / 2;
        int first = 0, upper = bar.Rows.Length;
        while (first < upper)
        {
            int middle = (first + upper) / 2;
            if (y(bar.Rows[middle].Price / scale + offset) - height / 2 > plot.Bottom) first = middle + 1;
            else upper = middle;
        }
        for (int index = first; index < bar.Rows.Length; index++)
        {
            var row = bar.Rows[index];
            double mid = y(row.Price / scale + offset);
            if (mid + height / 2 < plot.Top) break;
            var signal = o.Mode == FootprintMode.Absorption ? row.Absorption :
                o.Mode == FootprintMode.Icebergs ? row.Iceberg : null;
            if (row.Total < o.Minimum && (signal == null || row.Count > 0)) continue;
            var bounds = new Rect(x - half, mid - height / 2, half * 2, height);
            if (split && row.Count > 0)
            {
                Cell(bounds.X, half - gap, row.Bid, o.Bid, signals && row.BidRatio >= o.Ratio, row.BidStack);
                Cell(x + gap, half - gap, row.Ask, o.Ask, signals && row.AskRatio >= o.Ratio, row.AskStack);
            }
            else if (!split && row.Count > 0)
            {
                long value = o.Mode == FootprintMode.Delta ? row.Delta : row.Total;
                Cell(bounds.X, bounds.Width, value, row.Delta == 0 ? "#74879B" : row.Delta > 0 ? o.Ask : o.Bid, false, false);
            }
            if (o.Poc && row == bar.Poc && half >= 2 && height >= 1)
                ctx.DrawRectangle(null, PocPen, bounds);
            if (signal != null)
            {
                var cell = new Rect(signal.Bid ? bounds.X : x + gap, bounds.Y, half - gap, height);
                switch (signal.State)
                {
                    case FlowState.Native:
                    case FlowState.Synthetic:
                        var marker = new Point(signal.Bid ? bounds.Left : bounds.Right, mid);
                        ctx.DrawEllipse(_icebergBrush ??= Brush.Parse(o.Iceberg),
                            signal.State == FlowState.Native ? ImbalancePen : null, marker, 3, 3);
                        break;
                    case FlowState.Invalidated:
                        ctx.DrawLine(ImbalancePen, cell.BottomLeft, cell.TopRight);
                        break;
                    default:
                        var pen = signal.State == FlowState.Forming ? FormingPen :
                            _absorptionPen ??= new Pen(Brush.Parse(o.Absorption), 2);
                        ctx.DrawRectangle(null, pen, cell);
                        break;
                }
            }
            if (_pointer is Point point && bounds.Contains(point))
            {
                string price = (row.Price / (decimal)MarketDataFormat.FixedPointScale).ToString("0.#########");
                if (o.Group > 1) price += $" – {row.Price / (decimal)MarketDataFormat.FixedPointScale + o.Tick * (o.Group - 1):0.#########}";
                _tip = $"Prix  {price}\nBid  {row.Bid}    Ask  {row.Ask}\nΔ  {row.Delta}    Volume  {row.Total}" +
                    $"\nNon classé  {row.Unknown}    Transactions  {row.Count}" +
                    $"\nDiagonale Bid  {Ratio(row.BidRatio)}    Ask  {Ratio(row.AskRatio)}" +
                    (o.UsesSignals ? $"\nSource {o.Schema}" : "") +
                    (row.Refills == 0 ? "" : $"\nRecharges estimées {row.Refills} · Bid +{row.BidAdded} / Ask +{row.AskAdded}") +
                    (signal == null ? "" : "\n" + signal.Describe());
            }

            void Cell(double left, double width, long value, string color, bool highlight, bool stack)
            {
                double strength = Normalize(Math.Abs(value));
                double fill = o.Mode == FootprintMode.Profile ? width * strength : width;
                var cell = new Rect(left, bounds.Y, fill, height);
                if (value != 0 || o.Zeros) ctx.FillRectangle(Shade(color, strength), cell);
                else if (split && row.Bid == 0 && row.Ask == 0)
                    ctx.FillRectangle(Shade("#74879B", Normalize(row.Unknown)), cell);
                if (highlight && width >= 3 && height >= 2)
                {
                    ctx.DrawRectangle(null, ImbalancePen, cell);
                    if (stack && o.Stacked)
                        ctx.FillRectangle(Brushes.Gold, new Rect(left < x ? left : left + width - 2, cell.Y, 2, height));
                }
                if (!o.Numbers || value == 0 && !o.Zeros || width < 7 || height < 9) return;
                int size = Math.Min(o.Font, (int)(height * .76));
                if (size < 7) return;
                var text = Number(value, size);
                if (text.Width + 2 <= width && text.Height <= height)
                    text.Draw(ctx, new Point(left + (width - text.Width) / 2, mid - text.Height / 2));
            }
        }

        double bottom = lowY + height + 3;
        if (half >= 14)
        {
            if (o.Delta) Footer($"Δ {bar.Delta:+0;-0;0}");
            if (o.Volume) Footer($"V {bar.Total}");
        }

        void Footer(string value)
        {
            var label = Label(value, o.Font);
            if (label.Width <= half * 2) ctx.DrawText(label, new Point(x - label.Width / 2, bottom));
            bottom += label.Height;
        }
        static string Ratio(double? ratio) => ratio is double v ? $"{v:0.#} %" : "—";
    }
}
