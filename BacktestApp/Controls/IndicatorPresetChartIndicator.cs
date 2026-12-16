using Avalonia;
using Avalonia.Media;
using BacktestApp.Indicators;
using BacktestApp.IndicatorPresets;
using DatasetTool;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>
/// One Indicator Preset instance on the main chart. It follows the chart's indicator contract
/// (<see cref="IGraphIndicator"/>): the chart resets it and feeds its candles in order, and the instance runs them
/// through the same <see cref="IndicatorRuntime"/> as the editor (one candle = open, its trades, prices, close).
/// Overlay outputs are drawn on the candles; panel outputs are drawn by <see cref="IndicatorPresetPanelControl"/>
/// from <see cref="Result"/>. Trades come from <see cref="SetTrades"/>, only for the covered days: the other
/// candles get invalid trade data. When the fed candles need days that were never offered, the instance asks for
/// them once through <see cref="TradesNeeded"/>.
/// </summary>
internal sealed class IndicatorPresetChartIndicator : IGraphIndicator
{
    /// <summary>Most recent UTC days of trades loaded for the main chart (an MBP-10 day is 11–13 GB to extract once).</summary>
    internal const int TradeDays = 2;
    private const long DayNs = 86_400_000_000_000L;

    private readonly IndicatorSessionCalendar _calendar;
    private readonly Func<long> _candleDurationNs;
    private readonly SortedSet<long> _fedDays = [];
    private readonly HashSet<long> _requestedDays = [];
    private readonly Func<IndicatorProgram> _compile;
    private IndicatorRuntime _runtime;
    private TradeTape? _trades;
    private IReadOnlyList<(long From, long To)> _coverage = [];

    /// <param name="compile">Compiles the preset: a program holds the state of one calculation, so each
    /// <see cref="Reset"/> starts from a new one.</param>
    internal IndicatorPresetChartIndicator(Guid instanceId, IndicatorPresetDefinition preset, Func<IndicatorProgram> compile,
        IndicatorSessionCalendar calendar, Func<long> candleDurationNs)
    {
        InstanceId = instanceId;
        Preset = preset;
        _compile = compile;
        Program = compile();
        _calendar = calendar;
        _candleDurationNs = candleDurationNs;
        _runtime = new IndicatorRuntime(Program, calendar, tradesAvailable: false);
    }

    public string Name => Preset.Name;

    internal Guid InstanceId { get; }

    internal IndicatorPresetDefinition Preset { get; }

    /// <summary>Program of the current calculation.</summary>
    internal IndicatorProgram Program { get; private set; }

    /// <summary>Values computed from the candles fed since the last <see cref="Reset"/>.</summary>
    internal IndicatorResult Result => _runtime.Result;

    /// <summary>Raised (once per set of days) when the fed candles need trade days not offered yet.</summary>
    internal event Action<IndicatorPresetChartIndicator, IReadOnlyList<DateOnly>>? TradesNeeded;

    /// <summary>Raised after the chart drew the instance: its panels can be redrawn.</summary>
    internal event Action? Rendered;

    /// <summary>The last <see cref="TradeDays"/> UTC days that have fed candles.</summary>
    internal IReadOnlyList<DateOnly> NeededTradeDays => _fedDays.Reverse().Take(TradeDays)
        .Select(day => DateOnly.FromDateTime(DateTime.UnixEpoch.AddDays(day))).OrderBy(d => d).ToArray();

    /// <summary>Trades of the instrument and the time ranges they cover; takes effect at the next feed.</summary>
    internal void SetTrades(TradeTape? trades, IReadOnlyList<(long From, long To)> coverage)
    {
        _trades = trades;
        _coverage = coverage;
        foreach (var (from, to) in coverage)
            for (long day = Math.DivRem(from, DayNs, out _); day * DayNs < to; day++) _requestedDays.Add(day);
    }

    /// <summary>Marks days as asked for (loaded or without a source), so they are not requested again.</summary>
    internal void MarkRequested(IEnumerable<DateOnly> days)
    {
        foreach (var day in days) _requestedDays.Add(day.DayNumber - DateOnly.FromDateTime(DateTime.UnixEpoch).DayNumber);
    }

    public void Reset()
    {
        Program = _compile();
        _runtime = new IndicatorRuntime(Program, _calendar, tradesAvailable: false);
        _fedDays.Clear();
    }

    public void OnCandle(long ts, long open, long high, long low, long close, uint volume, byte sym, double priceScale)
    {
        var timestamps = _runtime.Result.Timestamps;
        if (timestamps.Count > 0 && ts <= timestamps[^1]) return;
        _fedDays.Add(Math.DivRem(ts, DayNs, out _));
        bool covered = _trades != null && Covered(ts);
        _runtime.TradesAvailable = covered;
        _runtime.OpenBar(ts);
        if (covered)
        {
            long end = ts + Math.Max(1, _candleDurationNs());
            var trades = _trades!;
            for (int i = trades.LowerBound(ts); i < trades.Count && trades.Timestamps[i] < end; i++)
                _runtime.AddTrade(trades[i]);
        }
        _runtime.UpdateBar(open / priceScale, high / priceScale, low / priceScale, close / priceScale, volume);
        _runtime.CloseBar();
    }

    private bool Covered(long ts)
    {
        foreach (var (from, to) in _coverage)
            if (ts >= from && ts < to) return true;
        return false;
    }

    public void Render(DrawingContext ctx, Rect plot, Func<long, double> tsToX, Func<double, double> priceToY)
    {
        var timestamps = _runtime.Result.Timestamps;
        if (timestamps.Count > 0)
        {
            var (first, last) = VisibleRange(timestamps, plot, tsToX, _candleDurationNs());
            double barWidth = Math.Max(1, tsToX(timestamps[0] + _candleDurationNs()) - tsToX(timestamps[0]));
            using (ctx.PushClip(plot))
            {
                foreach (var series in _runtime.Result.Series.Where(s => s.Definition.Visible && s.Definition.IsOverlay))
                    IndicatorSeriesRenderer.Draw(ctx, series, first, last, i => tsToX(timestamps[i]), priceToY, plot, barWidth);
            }
        }
        RequestMissingTrades();
        Rendered?.Invoke();
    }

    private void RequestMissingTrades()
    {
        if (!Program.ReadsTrades || TradesNeeded == null) return;
        var missing = NeededTradeDays.Where(day => !_requestedDays.Contains(day.DayNumber - DateOnly.FromDateTime(DateTime.UnixEpoch).DayNumber))
            .ToArray();
        if (missing.Length == 0) return;
        MarkRequested(missing);
        TradesNeeded(this, missing);
    }

    /// <summary>Indexes of the bars inside the plot (one bar of margin on each side).</summary>
    internal static (int First, int Last) VisibleRange(IReadOnlyList<long> timestamps, Rect plot, Func<long, double> tsToX, long durationNs)
    {
        int Lower(Func<long, bool> after)
        {
            int lo = 0, hi = timestamps.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (after(timestamps[mid])) hi = mid;
                else lo = mid + 1;
            }
            return lo;
        }
        int first = Math.Max(0, Lower(ts => tsToX(ts + durationNs) >= plot.Left) - 1);
        int last = Math.Min(timestamps.Count - 1, Lower(ts => tsToX(ts) > plot.Right));
        return (first, last);
    }

    /// <summary>Range of a day of a Databento source file, as covered trades.</summary>
    internal static (long From, long To) DayRange(DateOnly day)
    {
        long from = (long)(day.ToDateTime(TimeOnly.MinValue) - DateTime.UnixEpoch).TotalDays * DayNs;
        return (from, from + DayNs);
    }
}
