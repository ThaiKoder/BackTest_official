using MarketData.Core.Trades;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

internal enum FootprintMode { BidAsk, Volume, Delta, Profile, Imbalances, Absorption, Icebergs }

internal sealed record FootprintOptions
{
    internal FootprintMode Mode { get; set; } = FootprintMode.Imbalances;
    internal FootprintDetection Detection { get; set; } = new();
    internal string? Schema { get; set; }
    internal bool CanAbsorb => DatasetTool.TradeTapeCache.IsSupported(Schema);
    internal bool CanDetectIcebergs => string.Equals(Schema, "mbo", StringComparison.OrdinalIgnoreCase);
    internal bool UsesSignals => Mode is FootprintMode.Absorption or FootprintMode.Icebergs;
    internal decimal Tick { get; set; } = 0.25m;
    internal int Group { get; set; } = 1;
    internal long Step => checked((long)(Tick * MarketData.Core.MarketDataFormat.FixedPointScale) * Group);
    internal int Ratio { get; set; } = 300;
    internal int Stack { get; set; } = 3;
    internal int Minimum { get; set; } = 1;
    internal int Width { get; set; } = 55;
    internal int Font { get; set; } = 11;
    internal int Opacity { get; set; } = 80;
    internal bool LogScale { get; set; }
    internal bool Poc { get; set; } = true;
    internal bool Delta { get; set; } = true;
    internal bool Volume { get; set; } = true;
    internal bool Zeros { get; set; }
    internal bool Body { get; set; } = true;
    internal bool Wicks { get; set; } = true;
    internal bool Stacked { get; set; } = true;
    internal bool Numbers { get; set; } = true;
    internal string Bid { get; set; } = "#E15569";
    internal string Ask { get; set; } = "#13B994";
    internal string Absorption { get; set; } = "#FFC96B";
    internal string Iceberg { get; set; } = "#78BEFF";
}

internal sealed class FootprintLevel(long price)
{
    internal long Price { get; } = price;
    internal long Bid, Ask, Unknown, Count;
    internal long Total => Bid + Ask + Unknown;
    internal long Delta => Ask - Bid;
    internal double? BidRatio, AskRatio;
    internal bool BidStack, AskStack;
    internal FlowSignal? Absorption, Iceberg;
    internal long BidAdded, AskAdded;
    internal int Refills;
    internal FootprintLevel Clone() => (FootprintLevel)MemberwiseClone();
}

// Single writer. Publish only after Finish, never mutate a published bar.
internal sealed class FootprintBar(long step)
{
    private readonly Dictionary<long, FootprintLevel> _levels = new();
    internal FootprintLevel[] Rows { get; private set; } = [];
    internal FootprintLevel? Poc { get; private set; }
    internal long Total { get; private set; }
    internal long Delta { get; private set; }

    internal FootprintBar Copy()
    {
        var copy = new FootprintBar(step) { Total = Total, Delta = Delta };
        foreach (var row in Rows)
            copy._levels.Add(row.Price, row.Clone());
        if (Poc != null) copy.Poc = copy._levels[Poc.Price];
        return copy;
    }

    private FootprintLevel Level(long price)
    {
        long remainder = price % step;
        long key = price - remainder - (remainder < 0 ? step : 0);
        if (!_levels.TryGetValue(key, out var row))
            _levels.Add(key, row = new(key));
        return row;
    }

    internal void Apply(FlowSignal signal)
    {
        var row = Level(signal.Price);
        if (signal.State is FlowState.Native or FlowState.Synthetic) row.Iceberg = signal;
        else row.Absorption = signal;
    }

    internal void Apply(Refill refill)
    {
        var row = Level(refill.Price);
        row.Refills++;
        if (refill.Bid) row.BidAdded += refill.Quantity;
        else row.AskAdded += refill.Quantity;
        if (refill.Iceberg is { } signal) Apply(signal);
    }

    internal void Add(in TradePrint trade)
    {
        var row = Level(trade.Price);
        row.Count++;
        Total += trade.Size;
        switch (trade.Side)
        {
            case TradeSide.Buy: row.Ask += trade.Size; Delta += trade.Size; break;
            case TradeSide.Sell: row.Bid += trade.Size; Delta -= trade.Size; break;
            default: row.Unknown += trade.Size; break;
        }
        if (Poc == null || row.Total > Poc.Total || row.Total == Poc.Total && row.Price < Poc.Price)
            Poc = row;
    }

    internal void Finish(FootprintOptions options)
    {
        Rows = _levels.Values.OrderBy(r => r.Price).ToArray();
        int bids = 0, asks = 0;
        for (int i = 0; i < Rows.Length; i++)
        {
            var row = Rows[i];
            row.BidStack = row.AskStack = false;
            row.BidRatio = Compare(row.Bid, _levels.GetValueOrDefault(row.Price + step)?.Ask);
            row.AskRatio = Compare(row.Ask, _levels.GetValueOrDefault(row.Price - step)?.Bid);
            if (i > 0 && row.Price - Rows[i - 1].Price != step) bids = asks = 0;
            bids = row.BidRatio >= options.Ratio ? bids + 1 : 0;
            asks = row.AskRatio >= options.Ratio ? asks + 1 : 0;
            if (bids >= options.Stack)
                for (int j = bids == options.Stack ? i - bids + 1 : i; j <= i; j++) Rows[j].BidStack = true;
            if (asks >= options.Stack)
                for (int j = asks == options.Stack ? i - asks + 1 : i; j <= i; j++) Rows[j].AskStack = true;
        }

        // A missing neighbour or a zero denominator gives no measurable ratio.
        static double? Compare(long volume, long? opposite) => opposite > 0 ? 100d * volume / opposite : null;
    }
}
