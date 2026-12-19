using MarketData.Core.Trades;
using System;
using System.Collections.Generic;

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
    // Only the writer holds a map. Published bars keep just a sorted array.
    private Dictionary<long, FootprintLevel>? _changes;
    private int _insertions;
    private long _first = long.MaxValue, _last = long.MinValue;
    internal FootprintLevel[] Rows { get; private set; } = [];
    internal FootprintLevel? Poc { get; private set; }
    internal long Total { get; private set; }
    internal long Delta { get; private set; }

    internal FootprintBar Copy() => new(step) { Total = Total, Delta = Delta, Rows = Rows, Poc = Poc };

    private int Find(long key)
    {
        int lo = 0, hi = Rows.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (Rows[mid].Price < key) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private FootprintLevel Level(long price)
    {
        long remainder = price % step;
        long key = price - remainder - (remainder < 0 ? step : 0);
        _changes ??= new();
        if (_changes.TryGetValue(key, out var row)) return row;
        int index = Find(key);
        if (index < Rows.Length && Rows[index].Price == key) row = Rows[index].Clone();
        else
        {
            row = new(key);
            _insertions++;
        }
        _changes.Add(key, row);
        _first = Math.Min(_first, key);
        _last = Math.Max(_last, key);
        if (Poc?.Price == key) Poc = row;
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
        if (_changes == null) return;
        var rows = new FootprintLevel[Rows.Length + _insertions];
        Rows.CopyTo(rows, 0);
        int next = Rows.Length;
        foreach (var (key, row) in _changes)
        {
            int index = Find(key);
            if (index < Rows.Length && Rows[index].Price == key) rows[index] = row;
            else rows[next++] = row;
        }
        if (_insertions > 0) Array.Sort(rows, static (a, b) => a.Price.CompareTo(b.Price));
        Rows = rows;

        // A modified level can affect the two diagonals next to it, then
        // membership in a run of at most Stack consecutive qualifying rows.
        int first = Math.Max(0, Find(_first) - 1);
        int last = Math.Min(rows.Length - 1, Find(_last) + 1);
        for (int i = first; i <= last; i++)
        {
            var row = rows[i];
            double? bid = i + 1 < rows.Length && rows[i + 1].Price == row.Price + step
                ? Compare(row.Bid, rows[i + 1].Ask) : null;
            double? ask = i > 0 && rows[i - 1].Price == row.Price - step
                ? Compare(row.Ask, rows[i - 1].Bid) : null;
            if (row.BidRatio == bid && row.AskRatio == ask) continue;
            row = Writable(i);
            row.BidRatio = bid;
            row.AskRatio = ask;
        }
        for (int i = Math.Max(0, first - options.Stack + 1); i <= Math.Min(rows.Length - 1, last + options.Stack - 1); i++)
        {
            bool bid = Stacked(i, true), ask = Stacked(i, false);
            if (rows[i].BidStack == bid && rows[i].AskStack == ask) continue;
            var row = Writable(i);
            row.BidStack = bid;
            row.AskStack = ask;
        }
        _changes = null;
        _insertions = 0;
        _first = long.MaxValue;
        _last = long.MinValue;

        FootprintLevel Writable(int i)
        {
            var row = rows[i];
            if (_changes!.ContainsKey(row.Price)) return row;
            rows[i] = row = row.Clone();
            _changes.Add(row.Price, row);
            if (Poc?.Price == row.Price) Poc = row;
            return row;
        }

        bool Stacked(int index, bool bid)
        {
            if (!Qualifies(rows[index])) return false;
            int count = 1;
            for (int j = index - 1; count < options.Stack && j >= 0 &&
                rows[j + 1].Price - rows[j].Price == step && Qualifies(rows[j]); j--) count++;
            for (int j = index + 1; count < options.Stack && j < rows.Length &&
                rows[j].Price - rows[j - 1].Price == step && Qualifies(rows[j]); j++) count++;
            return count >= options.Stack;

            bool Qualifies(FootprintLevel row) => (bid ? row.BidRatio : row.AskRatio) >= options.Ratio;
        }
        static double? Compare(long volume, long opposite) => opposite > 0 ? 100d * volume / opposite : null;
    }
}
