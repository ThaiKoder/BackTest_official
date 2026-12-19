using DatasetTool;
using System;
using System.Collections.Generic;

namespace BacktestApp.Controls;

internal readonly record struct Refill(long Time, long Price, bool Bid, long Quantity, FlowSignal? Iceberg);

// Only a fully executed resting order can seed a chain. A cancellation alone
// never qualifies. Native and synthetic sequences cannot lend each other hits.
internal sealed class IcebergDetector(FootprintDetection options)
{
    internal readonly record struct Chain(long Start, long Initial, long Executed, int Count, bool Native);
    internal (Chain Next, FlowSignal? Signal) Reload(Chain chain, long now, long price, bool bid,
        ulong id, long displayed, long executed, long firstFill, bool native)
    {
        if (chain.Count == 0 || native != chain.Native)
            chain = new(firstFill, executed, 0, 0, native);
        if (Math.Abs(displayed - chain.Initial) * 100 > chain.Initial * options.Tolerance)
            return default;
        chain = chain with { Count = chain.Count + 1, Executed = chain.Executed + executed };
        int score = Math.Min(100, (native ? 60 : 45) + Math.Min(30, chain.Count * 10)
            + (displayed == chain.Initial ? 10 : 0));
        if (!(native ? options.Native : options.Synthetic) || chain.Count < options.Refills ||
            chain.Executed < options.IceVolume || chain.Executed * 100d < options.Multiple * (double)chain.Initial ||
            score < options.IceScore) return (chain, null);
        return (chain, new(now, price, bid, native ? FlowState.Native : FlowState.Synthetic,
            score, chain.Executed, 0, chain.Count, now - chain.Start, id, chain.Initial));
    }
}

internal sealed class FootprintBook(FootprintDetection options)
{
    private struct Order
    {
        internal long Price, Visible, Filled, Matched, FirstFill, LastFill;
        internal bool Bid;
        internal IcebergDetector.Chain Chain;
    }

    private readonly Dictionary<ulong, Order> _orders = new();
    private readonly Dictionary<(long Price, bool Bid), (ulong Id, Order Order)> _depleted = new();
    private readonly IcebergDetector _detector = new(options);
    private long _time;
    private long Delay => options.DelayMs * 1_000_000L;
    internal List<Refill> Events { get; } = [];

    internal void OnOrder(in MboEvent e)
    {
        if (e.Action == 'R')
        {
            _orders.Clear();
            _depleted.Clear();
            return;
        }
        // Aggregated and top-of-book records have no individual order identity.
        if (e.OrderId == 0 || (e.Flags & 0x50) != 0 || e.Action is not ('A' or 'F' or 'C' or 'M')) return;
        bool snapshot = (e.Flags & 32) != 0;
        if (!snapshot) _time = Math.Max(_time, e.TsEventNs);
        ulong id = e.OrderId;
        bool known = _orders.TryGetValue(id, out var old);
        if (e.Action == 'F')
        {
            // F supplies execution evidence. Only C/M change displayed quantity.
            if (!known || snapshot || e.Price != old.Price || e.Size == 0 || e.Side != (old.Bid ? 'B' : 'A')) return;
            if (old.Filled + old.Matched == 0 || _time - old.LastFill > Delay)
            {
                old.Filled = old.Matched = 0;
                old.FirstFill = _time;
            }
            old.Filled += e.Size;
            old.LastFill = _time;
            _orders[id] = old;
            return;
        }
        if (e.Action == 'C' || e.Size == 0)
        {
            if (!known) return;
            if (e.Size < old.Visible && e.Size != 0)
            {
                old.Matched += Math.Min(old.Filled, e.Size);
                old.Visible -= e.Size;
                old.Filled = Math.Max(0, old.Filled - e.Size);
                _orders[id] = old;
                return;
            }
            _orders.Remove(id);
            if (!snapshot && old.Filled >= old.Visible && _time - old.LastFill <= Delay)
                _depleted[(old.Price, old.Bid)] = (id, old);
            return;
        }
        if (e.Side is not ('B' or 'A')) return;
        bool bid = e.Side == 'B';
        var next = new Order { Price = e.Price, Visible = e.Size, Bid = bid };
        ulong priorId = id;
        if (!snapshot && !known && e.Action == 'A' && _depleted.Remove((e.Price, bid), out var prior))
        {
            priorId = prior.Id;
            old = prior.Order;
            known = true;
        }
        if (!snapshot && known && old.Price == e.Price && old.Bid == bid)
        {
            next.Chain = old.Chain;
            if (old.Filled >= old.Visible && _time - old.LastFill <= Delay)
            {
                var result = _detector.Reload(old.Chain, _time, e.Price, bid, id, e.Size,
                    old.Filled + old.Matched, old.FirstFill, priorId == id);
                next.Chain = result.Next;
                Events.Add(new(_time, e.Price, bid, e.Size, result.Signal));
            }
            else if (old.Filled > 0 && _time - old.LastFill <= Delay && next.Visible == old.Visible - old.Filled)
            {
                next.Matched = old.Matched + old.Filled;
                next.FirstFill = old.FirstFill;
                next.LastFill = old.LastFill;
            }
            else if (priorId != id || old.Visible != next.Visible) next.Chain = default;
        }
        _orders[id] = next;
    }

    // MBP-10 exposes aggregated quantities. Require an observed reduction
    // followed by a rise at exactly the same price while it remains in depth.
    private readonly Dictionary<(long Price, bool Bid), (long Time, long Size, bool Fell)> _watch = new();
    private readonly List<(long Price, bool Bid)> _remove = [];

    internal void OnDepth(in Mbp10Event e)
    {
        _time = Math.Max(_time, e.TsEventNs);
        if (e.Action == 'R' || (e.Flags & 32) != 0) { _watch.Clear(); return; }
        foreach (var (key, previous) in _watch)
        {
            long quantity = SizeAt(e.Levels, key.Price, key.Bid);
            if (_time - previous.Time > Delay || quantity < 0) _remove.Add(key);
            else if (quantity > previous.Size && previous.Fell)
            {
                Events.Add(new(_time, key.Price, key.Bid, quantity - previous.Size, null));
                _remove.Add(key);
            }
            else if (quantity < previous.Size) _watch[key] = (previous.Time, quantity, true);
        }
        foreach (var key in _remove) _watch.Remove(key);
        _remove.Clear();
        if (e.Action != 'T' || e.Side is not ('A' or 'B')) return;
        bool bid = e.Side == 'A';
        long size = SizeAt(e.Levels, e.Price, bid);
        if (size >= 0) _watch.TryAdd((e.Price, bid), (_time, size, false));
    }

    private static long SizeAt(IReadOnlyList<Mbp10Level> levels, long price, bool bid)
    {
        for (int i = 0; i < levels.Count; i++)
        {
            var level = levels[i];
            if ((bid ? level.BidPrice : level.AskPrice) == price)
                return bid ? level.BidSize : level.AskSize;
        }
        return -1;
    }
}
