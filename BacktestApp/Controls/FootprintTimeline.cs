using DatasetTool;
using System;
using System.Collections.Generic;
using System.Threading;

namespace BacktestApp.Controls;

// Single background writer per source. Rewinds query the timestamped events
// already observed. No later confirmation can change an earlier snapshot.
internal sealed class FootprintTimeline(string path, string schema, TradeTape tape, int contract, FootprintOptions options)
{
    private readonly FootprintBook _book = new(options.Detection);
    private readonly AbsorptionDetector _absorption = new(options.Detection, options.Step / options.Group);
    private readonly List<FlowSignal> _signals = [];
    private readonly Mbp10Level[] _levels = new Mbp10Level[10];
    private long _position, _through;
    private int _trade, _refill;

    internal void Apply(FootprintBar bar, long from, long to, CancellationToken token)
    {
        if (_through < to) ReadDepth(to, token);
        var events = _book.Events;
        Action<FlowSignal> emit = _signals.Add;
        while (_trade < tape.Count && tape.Timestamps[_trade] < to)
        {
            if ((_trade & 4095) == 0) token.ThrowIfCancellationRequested();
            int index = _trade++;
            if (tape.SymbolIndexes[index] != contract) continue;
            var trade = tape[index];
            while (_refill < events.Count && events[_refill].Time < trade.TimestampNs)
            {
                var item = events[_refill++];
                _absorption.Refill(item.Price, item.Bid, item.Time);
            }
            _absorption.Process(trade, emit);
        }

        for (int i = LowerBound(events, from, static r => r.Time); i < events.Count && events[i].Time < to; i++)
            bar.Apply(events[i]);
        for (int i = LowerBound(_signals, from, static s => s.Time); i < _signals.Count && _signals[i].Time < to; i++)
            bar.Apply(_signals[i]);
    }

    private static int LowerBound<T>(List<T> items, long from, Func<T, long> time)
    {
        int lo = 0, hi = items.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (time(items[mid]) < from) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    // Read ahead in bounded blocks, keeping only resting orders and sparse
    // refill events. No handle survives navigation or dataset deletion.
    private void ReadDepth(long to, CancellationToken token)
    {
        string symbol = tape.Symbols[contract];
        bool mbo = schema.Equals("mbo", StringComparison.OrdinalIgnoreCase);
        bool depth = schema.Equals("mbp-10", StringComparison.OrdinalIgnoreCase);
        using var orders = mbo ? new MboBinaryReader(path) : null;
        using var levels = depth ? new Mbp10BinaryReader(path) : null;
        long count = orders?.Count ?? levels?.Count ?? 0;
        while (_position < count)
        {
            if ((_position & 4095) == 0)
            {
                token.ThrowIfCancellationRequested();
                if (_through >= to) return;
            }
            if (orders != null)
            {
                var item = orders.Read(_position++);
                if (!string.Equals(item.Symbol, symbol, StringComparison.OrdinalIgnoreCase)) continue;
                if ((item.Flags & 32) == 0) _through = Math.Max(_through, item.TsEventNs);
                _book.OnOrder(item);
            }
            else
            {
                var item = levels!.ReadInto(_position++, _levels);
                if (!string.Equals(item.Symbol, symbol, StringComparison.OrdinalIgnoreCase)) continue;
                _through = Math.Max(_through, item.TsEventNs);
                _book.OnDepth(item);
            }
        }
        _through = long.MaxValue;
    }
}
