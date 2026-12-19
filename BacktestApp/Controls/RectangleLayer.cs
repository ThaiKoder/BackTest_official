using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;

namespace BacktestApp.Controls;

internal sealed class RectangleMetrics
{
    internal long Detections, Expressions, Geometries, TimeResolutions, Created, Removed, Updated, Conditions, Drawn;
    internal string? Error;
}

internal readonly record struct RectangleState(RectangleTimes Times, RectanglePrices Prices,
    bool Deleted = false, bool StoppedLeft = false, bool StoppedRight = false,
    bool StoppedUp = false, bool StoppedDown = false, RectangleStyle? Override = null,
    ImmutableHashSet<int>? Fired = null);

internal sealed class MarketRectangle(int n, long confirmation, RectangleState state)
{
    internal readonly int N = n;
    internal readonly long Confirmation = confirmation;
    internal RectangleState State = state;
}

// A layer is scoped to one pattern and one drawing. N is the unique rank in
// this source history, even when two records have the same timestamp.
internal sealed class RectangleLayer(PatternRectangle definition, RectangleMetrics metrics)
{
    internal PatternRectangle Definition = definition;
    internal readonly List<MarketRectangle> Items = [];
    private readonly List<int> _active = [];
    private readonly PriorityQueue<int, long> _ranks = new(), _dates = new();
    private readonly Stack<(int Bar, int Index, RectangleState Before)> _changes = new();
    private const int BlockSize = 64;
    private readonly List<(long Min, long Max)> _blocks = [];
    private readonly HashSet<int> _dirtyBlocks = [];
    private RectangleOptions Options => Definition.Options;

    private bool Tracking(RectangleState state) => !state.Deleted &&
        ((!state.StoppedLeft && Options.Left.Condition != null) ||
         (!state.StoppedRight && Options.Right.Condition != null) ||
         (!state.StoppedUp && Options.Up.Condition != null) ||
         (!state.StoppedDown && Options.Down.Condition != null) ||
         (state.Fired?.Count ?? 0) < Options.Invalidations.Length);

    private void Schedule(int index)
    {
        var state = Items[index].State;
        if (state.Deleted || !state.Times.Pending) return;
        long rank = long.MaxValue, date = long.MaxValue;
        void Consider(RectangleMoment moment)
        {
            if (!moment.Pending) return;
            if (moment.WaitUntil is long until) date = Math.Min(date, until);
            else rank = Math.Min(rank, moment.Rank!.Value);
        }
        Consider(state.Times.Left);
        Consider(state.Times.Right);
        Consider(state.Times.Start);
        Consider(state.Times.End);
        // Keep only one outstanding wake-up per occurrence. When both kinds
        // are pending, revisit on the next close that can resolve either.
        if (date != long.MaxValue && rank != long.MaxValue) _ranks.Enqueue(index, _last + 1L);
        else if (rank != long.MaxValue) _ranks.Enqueue(index, rank);
        else if (date != long.MaxValue) _dates.Enqueue(index, date);
    }

    private int _last;
    private void Include(int index)
    {
        int block = index / BlockSize;
        if (block == _blocks.Count) _blocks.Add((long.MaxValue, long.MinValue));
        var state = Items[index].State;
        if (state.Deleted) return;
        var (min, max) = _blocks[block];
        _blocks[block] = (Math.Min(min, state.Times.Start.Time ?? long.MinValue),
            Math.Max(max, state.Times.End.Time ?? long.MaxValue));
    }

    // Items are ordered by N: the first one shown for a display limit is found
    // by bisection so hidden older occurrences cost nothing while drawing.
    private int FirstIndexFrom(int rank)
    {
        int low = 0, high = Items.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (Items[middle].N < rank) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    internal void Visible(long from, long to, Action<MarketRectangle> draw, int firstRank = 0)
    {
        int first = firstRank <= 0 ? 0 : FirstIndexFrom(firstRank);
        // A pending/open end may have acquired a finite limit, or the last
        // drawing in a block may have expired. Tighten only affected blocks.
        foreach (int blockIndex in _dirtyBlocks)
        {
            _blocks[blockIndex] = (long.MaxValue, long.MinValue);
            int limit = Math.Min(Items.Count, (blockIndex + 1) * BlockSize);
            for (int i = blockIndex * BlockSize; i < limit; i++) Include(i);
        }
        _dirtyBlocks.Clear();
        for (int b = first / BlockSize; b < _blocks.Count; b++)
        {
            var block = _blocks[b];
            if (block.Min > to || block.Max < from) continue;
            int end = Math.Min(Items.Count, (b + 1) * BlockSize);
            for (int i = Math.Max(b * BlockSize, first); i < end; i++)
            {
                var state = Items[i].State;
                if (!state.Deleted && !state.Times.Start.Pending && !(state.Times.Start.Time > to) &&
                    !(state.Times.End.Time < from)) draw(Items[i]);
            }
        }
    }

    internal void Rewind(int count)
    {
        while (_changes.TryPeek(out var change) && change.Bar >= count)
        {
            Items[change.Index].State = change.Before;
            _changes.Pop();
        }
        while (Items.Count > 0 && Items[^1].N >= count)
        {
            Items.RemoveAt(Items.Count - 1);
            metrics.Removed++;
        }
        _last = count - 1;
        _blocks.Clear();
        _dirtyBlocks.Clear();
        _active.Clear();
        _ranks.Clear();
        _dates.Clear();
        for (int i = 0; i < Items.Count; i++)
        {
            Include(i);
            Schedule(i);
            if (Tracking(Items[i].State)) _active.Add(i);
        }
    }

    private void Update(int index, RectangleState next)
    {
        var item = Items[index];
        if (item.State == next) return;
        _changes.Push((_last, index, item.State));
        if (next.Deleted || next.Times != item.State.Times) _dirtyBlocks.Add(index / BlockSize);
        if (next.Deleted) metrics.Removed++;
        else metrics.Updated++;
        item.State = next;
    }

    internal void Advance(List<PriceActionCandle> bars, int m, long confirmation, bool match,
        PatternPreviewEvaluator evaluator)
    {
        _last = m;
        long now = bars[m].TimestampNanoseconds;
        void ResolveDue(PriorityQueue<int, long> queue, long limit)
        {
            while (queue.TryPeek(out int index, out long due) && due <= limit)
            {
                queue.Dequeue();
                var item = Items[index];
                var state = item.State;
                if (state.Deleted) continue;
                try
                {
                    metrics.TimeResolutions++;
                    var times = RectangleTimes.Resolve(Definition, bars, item.N, m, state.Times, evaluator.Placement(item.N));
                    if (state.StoppedLeft) times = times with { Start = times.Left };
                    if (state.StoppedRight) times = times with { End = state.Times.End.Pending ? times.Right : state.Times.End };
                    Update(index, state with { Times = times });
                    Schedule(index);
                }
                catch (Exception ex) when (ex is InvalidDataException or OverflowException)
                {
                    metrics.Error = ex.Message;
                    Update(index, state with { Deleted = true });
                }
            }
        }
        ResolveDue(_ranks, m);
        ResolveDue(_dates, now);

        for (int k = _active.Count - 1; k >= 0; k--)
        {
            int index = _active[k];
            var item = Items[index];
            if (!item.State.Deleted)
            {
                evaluator.BeginClosedBar(m, item.N, item.State.Prices);
                Update(index, Follow(item.State, evaluator, now));
            }
            if (!Tracking(item.State))
            {
                _active[k] = _active[^1];
                _active.RemoveAt(_active.Count - 1);
            }
        }
        if (!match) return;
        try
        {
            evaluator.BeginClosedBar(m, m);
            metrics.Geometries++;
            var prices = RectangleGeometry.ResolvePrices(Definition, evaluator, evaluator.ReadLevel, market: true);
            metrics.TimeResolutions++;
            var times = RectangleTimes.Resolve(Definition, bars, m, m, null, evaluator.Placement(m));
            var state = new RectangleState(times, prices);
            int index = Items.Count;
            Items.Add(new(m, confirmation, state));
            metrics.Created++;
            Include(index);
            Schedule(index);
            if (Tracking(state)) _active.Add(index);
        }
        catch (Exception ex) when (ex is InvalidDataException or OverflowException)
        {
            metrics.Error = ex.Message;
        }
    }

    private RectangleState Follow(RectangleState state, PatternPreviewEvaluator evaluator, long now)
    {
        bool Trigger(PatternRule? rule)
        {
            if (rule == null) return false;
            metrics.Conditions++;
            var result = evaluator.EvaluateCondition(rule);
            if (result.Value == null) metrics.Error = result.Error;
            return result.Value == true;
        }

        bool left = !state.StoppedLeft && Trigger(Options.Left.Condition);
        bool right = !state.StoppedRight && Trigger(Options.Right.Condition);
        bool up = !state.StoppedUp && Trigger(Options.Up.Condition);
        bool down = !state.StoppedDown && Trigger(Options.Down.Condition);
        for (int i = 0; i < Options.Invalidations.Length; i++)
        {
            var rule = Options.Invalidations[i];
            if (state.Fired?.Contains(i) == true || !Trigger(rule.Condition)) continue;
            if (rule.Delete) return state with { Deleted = true };
            state = state with
            {
                Fired = (state.Fired ?? ImmutableHashSet<int>.Empty).Add(i),
                Override = rule.NewStyle ?? state.Override
            };
            left |= rule.StopX && !state.StoppedLeft && Options.Left.Mode != ExtensionMode.None;
            right |= rule.StopX && !state.StoppedRight && (Options.Right.Mode != ExtensionMode.None ||
                Options.IsLine && Options.Width is WidthMode.OpenRight or WidthMode.OpenBoth);
            up |= rule.StopY && !state.StoppedUp && Options.Up.Mode != ExtensionMode.None;
            down |= rule.StopY && !state.StoppedDown && Options.Down.Mode != ExtensionMode.None;
        }

        var times = state.Times;
        var prices = state.Prices;
        // Never clip the initial geometry. A leftward extension cannot
        // advance into a later M, so stopping it restores its initial side.
        if (left) times = times with { Start = times.Left };
        if (right)
        {
            var end = times.End;
            if (end.Open || end.Pending || end.Time > now)
                end = times.Right.Pending || times.Right.Time > now ? times.Right : new(now);
            times = times with { End = end };
        }
        if (up && prices.Upper == null) prices = prices with { Upper = prices.Top };
        if (down && prices.Lower == null) prices = prices with { Lower = prices.Bottom };
        return state with
        {
            Times = times, Prices = prices,
            StoppedLeft = state.StoppedLeft || left, StoppedRight = state.StoppedRight || right,
            StoppedUp = state.StoppedUp || up, StoppedDown = state.StoppedDown || down
        };
    }
}
