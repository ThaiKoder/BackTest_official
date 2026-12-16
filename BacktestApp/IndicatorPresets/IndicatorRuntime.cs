using DatasetTool;
using MarketData.Core.Trades;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace BacktestApp.IndicatorPresets;

/// <summary>Candle prices given to the engine (display units), at the start time of the candle.</summary>
internal readonly record struct IndicatorCandle(long TimestampNs, double Open, double High, double Low, double Close, double Volume);

/// <summary>Values of one output, one entry per candle (Open/High/Low for candlesticks, the fill boundary, the colour condition).</summary>
internal sealed class IndicatorSeries(IndicatorOutput definition)
{
    internal IndicatorOutput Definition { get; } = definition;
    internal List<double> Values { get; } = [];
    internal List<double>? Open { get; } = definition.Kind == IndicatorPlotKind.Candlestick ? [] : null;
    internal List<double>? High { get; } = definition.Kind == IndicatorPlotKind.Candlestick ? [] : null;
    internal List<double>? Low { get; } = definition.Kind == IndicatorPlotKind.Candlestick ? [] : null;
    internal List<double>? FillTo { get; } = definition.Kind == IndicatorPlotKind.FillBetween ? [] : null;
    internal List<bool>? Alternate { get; } = string.IsNullOrWhiteSpace(definition.ColorCondition) ? null : [];
}

/// <summary>Output series of an evaluation, aligned on <see cref="Timestamps"/>, with data-quality notes.</summary>
internal sealed class IndicatorResult
{
    internal List<long> Timestamps { get; } = [];
    internal required IReadOnlyList<IndicatorSeries> Series { get; init; }
    internal bool TradesAvailable { get; set; }
    internal long TradeCount { get; set; }
    internal double TradeVolume { get; set; }
    internal double UnknownSideVolume { get; set; }
    internal long TradesOutsideCandles { get; set; }
    internal List<string> Warnings { get; } = [];

    internal IndicatorSeries this[string name] =>
        Series.First(s => string.Equals(s.Definition.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Evaluates an <see cref="IndicatorProgram"/> incrementally. The events are explicit: <see cref="OpenBar"/>
/// (new candle), <see cref="AddTrade"/> (each real trade, counted once), <see cref="UpdateBar"/> and
/// <see cref="EvaluateForming"/> (provisional values of the forming candle, recomputed from the validated
/// state) and <see cref="CloseBar"/> (final values, state validated). The historical calculation of
/// <see cref="Run"/> goes through the same events, so history and real time give the same results.
/// Not thread-safe: one runtime is driven by one thread; results are copied for rendering.
/// </summary>
internal sealed class IndicatorRuntime
{
    private readonly IndicatorProgram _program;
    private readonly IndicatorContext _context;
    private readonly IndicatorSeries[] _series;
    private bool _open;
    private bool _candlePrices;
    private double _tradeOpen = double.NaN, _tradeHigh, _tradeLow, _tradeClose, _tradeVolume;

    internal IndicatorRuntime(IndicatorProgram program, IndicatorSessionCalendar calendar, bool tradesAvailable)
    {
        _program = program;
        _context = new IndicatorContext(calendar) { TradesAvailable = tradesAvailable };
        _series = program.Outputs.Select(o => new IndicatorSeries(o.Definition)).ToArray();
        Result = new IndicatorResult { Series = _series, TradesAvailable = tradesAvailable };
    }

    internal IndicatorResult Result { get; }

    internal bool IsBarOpen => _open;

    /// <summary>
    /// Whether trades are known for the next candles (set before <see cref="OpenBar"/>). When trades are only
    /// loaded for some days, the other candles get invalid trade data instead of an empty, false, activity.
    /// </summary>
    internal bool TradesAvailable
    {
        get => _context.TradesAvailable;
        set
        {
            if (_open) throw new InvalidOperationException("La disponibilité des transactions change entre deux bougies.");
            _context.TradesAvailable = value;
            if (value) Result.TradesAvailable = true;
        }
    }

    internal void OpenBar(long timestampNs)
    {
        if (_open) throw new InvalidOperationException("Clôturez la bougie courante avant d'en ouvrir une autre.");
        if (Result.Timestamps.Count > 0 && timestampNs <= Result.Timestamps[^1])
            throw new InvalidOperationException("Les bougies doivent être ouvertes par ordre chronologique.");
        _open = true;
        _candlePrices = false;
        _context.BarIndex++;
        _context.BarTimestamp = timestampNs;
        _context.Open = _context.High = _context.Low = _context.Close = _context.Volume = double.NaN;
        _context.BuyVolume = _context.SellVolume = _context.UnknownVolume = _context.TradeCount = 0;
        _context.PriceVolume = _context.PriceSquaredVolume = 0;
        _tradeOpen = _tradeHigh = _tradeLow = _tradeClose = double.NaN;
        _tradeVolume = 0;
        foreach (var aggregator in _program.Aggregators) aggregator.BeginBar();
        Result.Timestamps.Add(timestampNs);
        foreach (var series in _series)
        {
            series.Values.Add(double.NaN);
            series.Open?.Add(double.NaN);
            series.High?.Add(double.NaN);
            series.Low?.Add(double.NaN);
            series.FillTo?.Add(double.NaN);
            series.Alternate?.Add(false);
        }
    }

    /// <summary>One real trade: trade nodes advance once and the forming candle accumulates it.</summary>
    internal void AddTrade(in TradePrint trade)
    {
        if (!_open) throw new InvalidOperationException("Une transaction doit appartenir à une bougie ouverte.");
        double price = trade.PriceValue, size = trade.Size;
        switch (trade.Side)
        {
            case TradeSide.Buy: _context.BuyVolume += size; break;
            case TradeSide.Sell: _context.SellVolume += size; break;
            default:
                _context.UnknownVolume += size;
                Result.UnknownSideVolume += size;
                break;
        }
        _context.TradeCount++;
        _context.PriceVolume += price * size;
        _context.PriceSquaredVolume += price * price * size;
        if (double.IsNaN(_tradeOpen)) _tradeOpen = _tradeHigh = _tradeLow = price;
        _tradeHigh = Math.Max(_tradeHigh, price);
        _tradeLow = Math.Min(_tradeLow, price);
        _tradeClose = price;
        _tradeVolume += size;
        Result.TradeCount++;
        Result.TradeVolume += size;
        ProcessTrade(trade);
        foreach (var aggregator in _program.Aggregators) aggregator.OnTrade();
    }

    /// <summary>A trade between two candles (missing candle): it updates the trade series without belonging to a candle.</summary>
    internal void AddTradeOutsideCandles(in TradePrint trade)
    {
        Result.TradesOutsideCandles++;
        ProcessTrade(trade);
    }

    private void ProcessTrade(in TradePrint trade)
    {
        _context.Trade = trade;
        var nodes = _program.TickNodes;
        for (int i = 0; i < nodes.Count; i++) nodes[i].Evaluate(_context, true);
        for (int i = 0; i < nodes.Count; i++) nodes[i].Commit(_context);
    }

    /// <summary>Prices of the forming candle from the candle feed; without them the trades give OHLC.</summary>
    internal void UpdateBar(double open, double high, double low, double close, double volume)
    {
        if (!_open) throw new InvalidOperationException("Aucune bougie ouverte.");
        _candlePrices = true;
        _context.Open = open;
        _context.High = high;
        _context.Low = low;
        _context.Close = close;
        _context.Volume = volume;
    }

    /// <summary>Provisional values of the forming candle; the validated state is not changed.</summary>
    internal void EvaluateForming() => Evaluate(final: false);

    /// <summary>Final values of the candle; the state of every node is validated.</summary>
    internal void CloseBar()
    {
        Evaluate(final: true);
        _open = false;
    }

    private void Evaluate(bool final)
    {
        if (!_open) throw new InvalidOperationException("Aucune bougie ouverte.");
        if (!_candlePrices)
        {
            _context.Open = _tradeOpen;
            _context.High = _tradeHigh;
            _context.Low = _tradeLow;
            _context.Close = _tradeClose;
            _context.Volume = _context.TradesAvailable ? _tradeVolume : double.NaN;
        }
        else if (_context.TradesAvailable)
        {
            // Volume sums the same trades as PriceVolume, so the weighted means stay exact.
            _context.Volume = _tradeVolume;
        }
        var nodes = _program.BarNodes;
        for (int i = 0; i < nodes.Count; i++) nodes[i].Evaluate(_context, final);
        int last = Result.Timestamps.Count - 1;
        for (int s = 0; s < _series.Length; s++)
        {
            var output = _program.Outputs[s];
            var series = _series[s];
            if (output.Node is OhlcAggregateNode ohlc)
            {
                series.Open![last] = ohlc.Open;
                series.High![last] = ohlc.High;
                series.Low![last] = ohlc.Low;
                series.Values[last] = ohlc.Close;
            }
            else series.Values[last] = output.Node.Value;
            if (series.FillTo != null) series.FillTo[last] = output.FillTo!.Value;
            if (series.Alternate != null) series.Alternate[last] = output.Condition!.Value is double c && !double.IsNaN(c) && c != 0;
        }
        if (final)
            for (int i = 0; i < nodes.Count; i++) nodes[i].Commit(_context);
    }

    /// <summary>
    /// Historical calculation over closed candles and, when given, the trades of the same instrument. Each
    /// trade belongs to the candle whose interval [start, start + duration) contains it.
    /// </summary>
    internal static IndicatorResult Run(IndicatorProgram program, IndicatorSessionCalendar calendar,
        IReadOnlyList<IndicatorCandle> candles, TradeTape? trades, long candleDurationNs, CancellationToken cancellationToken = default)
    {
        var runtime = new IndicatorRuntime(program, calendar, trades != null);
        int next = 0;
        int tradeCount = trades?.Count ?? 0;
        for (int i = 0; i < candles.Count; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var candle = candles[i];
            long end = candle.TimestampNs + candleDurationNs;
            if (i + 1 < candles.Count) end = Math.Min(end, candles[i + 1].TimestampNs);
            while (next < tradeCount && trades!.Timestamps[next] < candle.TimestampNs)
                runtime.AddTradeOutsideCandles(trades[next++]);
            runtime.OpenBar(candle.TimestampNs);
            while (next < tradeCount && trades!.Timestamps[next] < end)
                runtime.AddTrade(trades[next++]);
            runtime.UpdateBar(candle.Open, candle.High, candle.Low, candle.Close, candle.Volume);
            runtime.CloseBar();
        }
        runtime.AddQualityWarnings(program);
        return runtime.Result;
    }

    internal void AddQualityWarnings(IndicatorProgram program)
    {
        var result = Result;
        result.Warnings.Clear();
        if (program.ReadsTrades && !result.TradesAvailable)
            result.Warnings.Add("Données transactionnelles indisponibles pour cette source : les séries issues des transactions sont invalides.");
        if (program.ReadsSide && result.UnknownSideVolume > 0)
        {
            double share = result.TradeVolume > 0 ? result.UnknownSideVolume / result.TradeVolume : 0;
            result.Warnings.Add(string.Format(CultureInfo.CurrentCulture,
                "Côté agressif inconnu pour {0:N0} contrats ({1:P2}) : comptés à part, sans direction. Le résultat est potentiellement incomplet.",
                result.UnknownSideVolume, share));
        }
        if (result.TradesOutsideCandles > 0)
            result.Warnings.Add($"{result.TradesOutsideCandles:N0} transactions hors des bougies chargées (bougies manquantes).");
    }
}
