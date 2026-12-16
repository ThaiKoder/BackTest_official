using BacktestApp.IndicatorPresets;
using DatasetTool;
using MarketData.Core;
using MarketData.Core.Trades;

namespace DatasetToolTest.BackTestApp.IndicatorPresets;

/// <summary>Deterministic synthetic trades and the one-minute candles built from them.</summary>
internal sealed class IndicatorTestMarket
{
    internal const long Minute = MarketDataFormat.NanosecondsPerMinute;

    // 2026-11-02 21:30 UTC = 16:30 New York (EST): the Globex session changes at 23:00 UTC.
    internal static readonly long Start = new DateTimeOffset(2026, 11, 2, 21, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000;

    internal required IndicatorCandle[] Candles { get; init; }
    internal required TradeTape Trades { get; init; }

    internal static IndicatorTestMarket Create(int minutes = 180, int seed = 7, long? start = null, double unknownShare = 0.05,
        int maximumTrades = 12)
    {
        var random = new Random(seed);
        var builder = new TradeTape.Builder();
        var candles = new List<IndicatorCandle>();
        long origin = start ?? Start;
        double price = 20_000;
        for (int minute = 0; minute < minutes; minute++)
        {
            long bar = origin + minute * Minute;
            int count = random.Next(0, maximumTrades + 1);
            if (minute % 37 == 5) count = 0; // a minute without trades: no candle
            double open = 0, high = 0, low = 0, close = 0, volume = 0;
            for (int t = 0; t < count; t++)
            {
                price += (random.Next(-4, 5)) * 0.25;
                long timestamp = bar + (long)(Minute * (t + 0.5) / count);
                uint size = (uint)random.Next(1, 11);
                double draw = random.NextDouble();
                var side = draw < unknownShare ? TradeSide.Unknown : draw < (1 + unknownShare) / 2 ? TradeSide.Buy : TradeSide.Sell;
                builder.Add(timestamp, (long)Math.Round(price * MarketDataFormat.FixedPointScale), size, side, 0);
                if (t == 0) open = high = low = price;
                high = Math.Max(high, price);
                low = Math.Min(low, price);
                close = price;
                volume += size;
            }
            if (count > 0) candles.Add(new IndicatorCandle(bar, open, high, low, close, volume));
        }
        return new IndicatorTestMarket { Candles = candles.ToArray(), Trades = builder.Build(["NQZ6"]) };
    }

    internal IEnumerable<TradePrint> TradesOf(IndicatorCandle candle)
    {
        for (int i = Trades.LowerBound(candle.TimestampNs); i < Trades.Count && Trades.Timestamps[i] < candle.TimestampNs + Minute; i++)
            yield return Trades[i];
    }

    internal static IndicatorResult Run(IndicatorPresetLibrary library, IndicatorPresetDefinition preset, IndicatorTestMarket market,
        bool withTrades = true, IReadOnlyDictionary<string, string>? parameters = null)
    {
        var program = library.Compile(preset, parameterValues: parameters);
        return IndicatorRuntime.Run(program, IndicatorSessionCalendar.CmeEquityFutures, market.Candles,
            withTrades ? market.Trades : null, Minute);
    }

    internal static IndicatorPresetDefinition Script(string script, params IndicatorOutput[] outputs) =>
        new(Guid.NewGuid(), "Test", "", "Tests", [], script, outputs);

    internal static void AssertSeries(IReadOnlyList<double> expected, IReadOnlyList<double> actual, double tolerance = 1e-9)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            if (double.IsNaN(expected[i]))
                Assert.True(double.IsNaN(actual[i]), $"Index {i}: NaN attendu, {actual[i]} obtenu.");
            else
                Assert.True(Math.Abs(expected[i] - actual[i]) <= tolerance * Math.Max(1, Math.Abs(expected[i])),
                    $"Index {i}: {expected[i]} attendu, {actual[i]} obtenu.");
        }
    }
}
