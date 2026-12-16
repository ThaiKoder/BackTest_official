using BacktestApp.IndicatorPresets;
using MarketData.Core.Trades;
using static DatasetToolTest.BackTestApp.IndicatorPresets.IndicatorTestMarket;

namespace DatasetToolTest.BackTestApp.IndicatorPresets;

/// <summary>The five initial presets compared with independent reference calculations on known data.</summary>
public sealed class IndicatorPresetReferenceTests
{
    private static readonly IndicatorPresetLibrary Library = new();
    private static IndicatorPresetDefinition Preset(string name) => Library.Find(name)!;

    private static double[] Closes(IndicatorTestMarket market) => market.Candles.Select(c => c.Close).ToArray();

    internal static double[] ReferenceSma(IReadOnlyList<double> values, int length)
    {
        var result = new double[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            if (i < length - 1) { result[i] = double.NaN; continue; }
            double sum = 0;
            for (int k = i - length + 1; k <= i; k++) sum += values[k];
            result[i] = sum / length;
        }
        return result;
    }

    internal static double[] ReferenceWilder(IReadOnlyList<double> values, int length, int firstValid = 0)
    {
        var result = Enumerable.Repeat(double.NaN, values.Count).ToArray();
        int seed = firstValid + length - 1;
        if (seed >= values.Count) return result;
        result[seed] = values.Skip(firstValid).Take(length).Average();
        for (int i = seed + 1; i < values.Count; i++) result[i] = (result[i - 1] * (length - 1) + values[i]) / length;
        return result;
    }

    internal static double[] ReferenceRsi(IReadOnlyList<double> closes, int length)
    {
        var gains = new double[closes.Count];
        var losses = new double[closes.Count];
        for (int i = 1; i < closes.Count; i++)
        {
            double change = closes[i] - closes[i - 1];
            gains[i] = Math.Max(change, 0);
            losses[i] = Math.Max(-change, 0);
        }
        var averageGain = ReferenceWilder(gains, length, 1);
        var averageLoss = ReferenceWilder(losses, length, 1);
        return averageGain.Zip(averageLoss, (g, l) => double.IsNaN(g) ? double.NaN : g + l == 0 ? 50 : 100 * g / (g + l)).ToArray();
    }

    [Fact]
    public void Built_in_presets_are_data_and_compile_with_the_generic_engine()
    {
        Assert.Equal(19, IndicatorPresetLibrary.Defaults.Count);
        foreach (var name in new[] { "MMA", "RSI", "Stochastic RSI", "VWAP", "CVD", "SMA", "EMA", "RMA" })
        {
            var preset = Preset(name);
            Assert.True(Library.IsDefault(preset.Id));
            Assert.NotNull(Library.Compile(preset));
            // No indicator is a primitive of the engine.
            Assert.Null(IndicatorCatalog.Find(name));
        }
        Assert.Contains("RSI", Library.Dependencies(Preset("Stochastic RSI")));
        Assert.Contains("RMA", Library.Dependencies(Preset("MMA")));
    }

    [Fact]
    public void Mma_and_sma_match_the_reference_moving_averages()
    {
        var market = Create();
        var closes = Closes(market);
        var mma = Run(Library, Preset("MMA"), market, withTrades: false);
        AssertSeries(ReferenceWilder(closes, 14), mma["MMA"].Values);
        var sma = Run(Library, Preset("SMA"), market, withTrades: false, new Dictionary<string, string> { ["Length"] = "5" });
        AssertSeries(ReferenceSma(closes, 5), sma["SMA"].Values);
    }

    [Fact]
    public void Ema_is_seeded_with_the_sma_then_smoothed_with_two_over_length_plus_one()
    {
        var market = Create();
        var closes = Closes(market);
        var expected = ReferenceSma(closes, 10);
        for (int i = 10; i < closes.Length; i++) expected[i] = expected[i - 1] + 2.0 / 11 * (closes[i] - expected[i - 1]);
        var ema = Run(Library, Preset("EMA"), market, withTrades: false, new Dictionary<string, string> { ["Length"] = "10" });
        AssertSeries(expected, ema["EMA"].Values);
    }

    [Fact]
    public void Rsi_matches_wilder_reference_including_the_initial_period_and_flat_prices()
    {
        var market = Create(minutes: 240);
        var rsi = Run(Library, Preset("RSI"), market, withTrades: false);
        AssertSeries(ReferenceRsi(Closes(market), 14), rsi["RSI"].Values);
        Assert.All(rsi["Level70"].Values, v => Assert.Equal(70, v));

        var flat = new IndicatorTestMarket
        {
            Candles = Enumerable.Range(0, 30).Select(i => new IndicatorCandle(Start + i * Minute, 100, 100, 100, 100, 1)).ToArray(),
            Trades = global::DatasetTool.TradeTape.Empty
        };
        var flatRsi = Run(Library, Preset("RSI"), flat, withTrades: false);
        Assert.True(double.IsNaN(flatRsi["RSI"].Values[13]));
        Assert.Equal(50, flatRsi["RSI"].Values[14]);
    }

    [Fact]
    public void Stochastic_rsi_reuses_the_rsi_preset_and_matches_the_reference()
    {
        var market = Create(minutes: 300);
        var rsi = ReferenceRsi(Closes(market), 14);
        var stoch = new double[rsi.Length];
        for (int i = 0; i < rsi.Length; i++)
        {
            if (i < 13 || rsi.Skip(i - 13).Take(14).Any(double.IsNaN)) { stoch[i] = double.NaN; continue; }
            double low = rsi.Skip(i - 13).Take(14).Min(), high = rsi.Skip(i - 13).Take(14).Max();
            stoch[i] = high - low == 0 ? 50 : 100 * (rsi[i] - low) / (high - low);
        }
        double[] Smooth(double[] values, int length) => values.Select((_, i) =>
            i < length - 1 || values.Skip(i - length + 1).Take(length).Any(double.IsNaN) ? double.NaN
                : values.Skip(i - length + 1).Take(length).Average()).ToArray();
        var k = Smooth(stoch, 3);
        var d = Smooth(k, 3);
        var result = Run(Library, Preset("Stochastic RSI"), market, withTrades: false);
        AssertSeries(k, result["K"].Values);
        AssertSeries(d, result["D"].Values);
    }

    [Fact]
    public void Vwap_and_weighted_bands_use_exact_trade_sums_and_reset_each_session()
    {
        var market = Create(minutes: 240);
        var calendar = IndicatorSessionCalendar.CmeEquityFutures;
        var expected = new List<(double Vwap, double Sigma)>();
        double pv = 0, v = 0, p2v = 0;
        long? session = null;
        foreach (var candle in market.Candles)
        {
            long key = calendar.Key(IndicatorResetPeriod.Session, candle.TimestampNs);
            if (session != key) pv = v = p2v = 0;
            session = key;
            foreach (var trade in market.TradesOf(candle))
            {
                pv += trade.PriceValue * trade.Size;
                p2v += trade.PriceValue * trade.PriceValue * trade.Size;
                v += trade.Size;
            }
            double vwap = pv / v;
            expected.Add((vwap, Math.Sqrt(Math.Max(p2v / v - vwap * vwap, 0))));
        }
        var result = Run(Library, Preset("VWAP"), market);
        AssertSeries(expected.Select(e => e.Vwap).ToArray(), result["VWAP"].Values, 1e-12);
        AssertSeries(expected.Select(e => e.Vwap + 2 * e.Sigma).ToArray(), result["Upper2"].Values, 1e-9);
        AssertSeries(expected.Select(e => e.Vwap - 3 * e.Sigma).ToArray(), result["Lower3"].Values, 1e-9);
        // The session changes at 18:00 New York: the first candle of the new session starts a new average.
        int first = Array.FindIndex(market.Candles, c => calendar.Key(IndicatorResetPeriod.Session, c.TimestampNs) !=
                                                          calendar.Key(IndicatorResetPeriod.Session, market.Candles[0].TimestampNs));
        Assert.True(first > 0);
        double sessionVwap = market.TradesOf(market.Candles[first]).Sum(t => t.PriceValue * t.Size) /
                             market.TradesOf(market.Candles[first]).Sum(t => (double)t.Size);
        Assert.Equal(sessionVwap, result["VWAP"].Values[first], 9);
        Assert.Equal(result["Upper1"].Values, result["Band1Fill"].Values);
        Assert.Equal(result["Lower1"].Values, result["Band1Fill"].FillTo!);
    }

    [Fact]
    public void Vwap_without_trades_is_invalid_and_explains_why()
    {
        var market = Create();
        var result = Run(Library, Preset("VWAP"), market, withTrades: false);
        Assert.All(result["VWAP"].Values, v => Assert.True(double.IsNaN(v)));
        Assert.Contains(result.Warnings, w => w.Contains("transactionnelles indisponibles"));
    }

    [Fact]
    public void Cvd_uses_the_real_aggressor_side_counts_unknown_volume_apart_and_builds_generic_candles()
    {
        var market = Create(minutes: 240, unknownShare: 0.2);
        var calendar = IndicatorSessionCalendar.CmeEquityFutures;
        var closes = new List<double>();
        var candles = new List<(double O, double H, double L, double C)>();
        double cvd = 0, unknownTotal = 0;
        long? session = null;
        foreach (var candle in market.Candles)
        {
            double open = double.NaN, high = double.NaN, low = double.NaN;
            foreach (var trade in market.TradesOf(candle))
            {
                long key = calendar.Key(IndicatorResetPeriod.Session, trade.TimestampNs);
                if (session != key) cvd = 0;
                session = key;
                if (double.IsNaN(open)) open = high = low = cvd;
                cvd += trade.Side switch { TradeSide.Buy => trade.Size, TradeSide.Sell => -(double)trade.Size, _ => 0 };
                if (trade.Side == TradeSide.Unknown) unknownTotal += trade.Size;
                high = Math.Max(high, cvd);
                low = Math.Min(low, cvd);
            }
            closes.Add(cvd);
            candles.Add((open, high, low, cvd));
        }
        var result = Run(Library, Preset("CVD"), market);
        AssertSeries(closes, result["CVD"].Values);
        var generic = result["Candles"];
        AssertSeries(candles.Select(c => c.O).ToArray(), generic.Open!);
        AssertSeries(candles.Select(c => c.H).ToArray(), generic.High!);
        AssertSeries(candles.Select(c => c.L).ToArray(), generic.Low!);
        AssertSeries(candles.Select(c => c.C).ToArray(), generic.Values);
        Assert.All(result["Zero"].Values, v => Assert.Equal(0, v));
        Assert.Equal(unknownTotal, result.UnknownSideVolume);
        Assert.Contains(result.Warnings, w => w.Contains("potentiellement incomplet"));
        Assert.True(unknownTotal > 0);
    }

    [Fact]
    public void Real_time_updates_give_the_historical_result_without_double_counting()
    {
        var market = Create(minutes: 200);
        foreach (var name in new[] { "RSI", "VWAP", "CVD", "Stochastic RSI", "MMA" })
        {
            var preset = Preset(name);
            var batch = Run(Library, preset, market);
            var runtime = new IndicatorRuntime(Library.Compile(preset), IndicatorSessionCalendar.CmeEquityFutures, true);
            foreach (var candle in market.Candles)
            {
                runtime.OpenBar(candle.TimestampNs);
                double open = double.NaN, high = double.NaN, low = double.NaN, volume = 0;
                foreach (var trade in market.TradesOf(candle))
                {
                    runtime.AddTrade(trade);
                    double price = trade.PriceValue;
                    if (double.IsNaN(open)) open = high = low = price;
                    high = Math.Max(high, price);
                    low = Math.Min(low, price);
                    volume += trade.Size;
                    // The forming candle is evaluated several times before its close.
                    runtime.UpdateBar(open, high, low, price, volume);
                    runtime.EvaluateForming();
                    runtime.EvaluateForming();
                }
                runtime.UpdateBar(candle.Open, candle.High, candle.Low, candle.Close, candle.Volume);
                runtime.CloseBar();
            }
            foreach (var series in batch.Series)
            {
                var live = runtime.Result[series.Definition.Name];
                AssertSeries(series.Values, live.Values, 0);
                if (series.Open != null) AssertSeries(series.Open, live.Open!, 0);
            }
        }
    }

    [Fact]
    public void Provisional_values_of_the_forming_candle_follow_the_last_price_from_the_validated_state()
    {
        var market = Create(minutes: 60, maximumTrades: 6);
        var preset = Preset("RSI");
        var runtime = new IndicatorRuntime(Library.Compile(preset), IndicatorSessionCalendar.CmeEquityFutures, false);
        var closes = Closes(market);
        for (int i = 0; i < market.Candles.Length - 1; i++)
        {
            var c = market.Candles[i];
            runtime.OpenBar(c.TimestampNs);
            runtime.UpdateBar(c.Open, c.High, c.Low, c.Close, c.Volume);
            runtime.CloseBar();
        }
        var last = market.Candles[^1];
        runtime.OpenBar(last.TimestampNs);
        foreach (double probe in new[] { last.Close + 5, last.Close - 7, last.Close })
        {
            runtime.UpdateBar(last.Open, Math.Max(last.High, probe), Math.Min(last.Low, probe), probe, last.Volume);
            runtime.EvaluateForming();
            var expected = ReferenceRsi(closes.Take(closes.Length - 1).Append(probe).ToArray(), 14)[^1];
            Assert.Equal(expected, runtime.Result["RSI"].Values[^1], 9);
        }
    }
}
