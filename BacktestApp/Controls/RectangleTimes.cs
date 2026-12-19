using MarketData.Core;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.IO;

namespace BacktestApp.Controls;

// Neither an open side nor an unresolved bar has a synthetic timestamp.
internal readonly record struct RectangleMoment(long? Time, long? Rank = null, long? WaitUntil = null)
{
    internal bool Pending => WaitUntil.HasValue || (Time == null && Rank.HasValue);
    internal bool Open => Time == null && !Pending;
}

internal readonly record struct RectangleTimes(RectangleMoment Left, RectangleMoment Right,
    RectangleMoment Start, RectangleMoment End)
{
    internal bool Pending => Left.Pending || Right.Pending || Start.Pending || End.Pending;

    internal static RectangleTimes Resolve(PatternRectangle item, IReadOnlyList<PriceActionCandle> bars,
        int n, int last, RectangleTimes? previous = null, IReadOnlyList<int>? placement = null)
    {
        const long minute = 60 * MarketDataFormat.NanosecondsPerSecond;
        long Time(int i) => bars[i].TimestampNanoseconds;
        RectangleMoment At(long index)
        {
            if (index < 0) throw new InvalidDataException("Historique insuffisant pour la borne du rectangle.");
            return new(index <= last ? Time((int)index) : null, index);
        }
        RectangleMoment Date(DateTimeOffset date) => new(checked((date.UtcTicks - DateTime.UnixEpoch.Ticks) * 100L));
        RectangleMoment Minutes(RectangleMoment from, long count) => from.Time is long time
            ? new(checked(time + count * minute)) : from;
        // A side fixed on a candle of the pattern follows it when a temporal constraint places it further back.
        long Placed(int offset) => placement == null || offset >= 0 ? offset
            : -offset < placement.Count ? -placement[-offset] : offset + placement.Count - 1 - placement[^1];
        RectangleMoment Anchor(int offset, RectangleTime? date) => date == null ? At(n + Placed(offset)) :
            date.AbsoluteUtc is { } utc ? Date(utc) : Minutes(At(n), date.MinutesFromN!.Value);

        RectangleMoment Step(RectangleMoment from, long count)
        {
            if (from.Pending) return from;
            if (from.Rank is long rank) return At(rank + count);
            if (from.Time is not long time) throw new InvalidDataException("Borne de départ ouverte.");
            // For a date between candles, count only real bars strictly beyond it.
            if (time > Time(last)) return new(null, WaitUntil: time);
            int lo = 0, hi = last + 1;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (Time(mid) < time || (count > 0 && Time(mid) == time)) lo = mid + 1;
                else hi = mid;
            }
            return At(lo + count - (count > 0 ? 1 : 0));
        }

        RectangleMoment Extend(RectangleMoment from, RectangleExtension extension, int sign)
        {
            if (from.Pending) return from;
            long amount = (long)extension.Amount;
            var target = extension.Mode switch
            {
                ExtensionMode.None => from,
                ExtensionMode.Open or ExtensionMode.Until => default,
                ExtensionMode.Bars => Step(from, sign * amount),
                ExtensionMode.Minutes => Minutes(from, sign * amount),
                ExtensionMode.Date => Date(extension.Date!.Value),
                ExtensionMode.Relative => Minutes(At(n), amount),
                _ => throw new InvalidDataException("Prolongement temporel inconnu.")
            };
            if (extension.Mode != ExtensionMode.None && (sign > 0 ? target.Time < from.Time : target.Time > from.Time))
                throw new InvalidDataException("Date de prolongement à l’intérieur du rectangle.");
            return target;
        }

        var options = item.Options;
        var left = previous?.Left ?? default;
        var right = previous?.Right ?? default;
        bool needLeft = previous == null || left.Pending;
        bool needRight = previous == null || right.Pending;
        if (needLeft && options.UsesLeft) left = Anchor(item.Left, item.LeftTime);
        if (needRight && options.UsesRight) right = Anchor(item.Right, item.RightTime);
        switch (options.Width)
        {
            case WidthMode.BarsRight when needRight: right = Step(left, options.Span); break;
            case WidthMode.BarsLeft when needLeft: left = Step(right, -options.Span); break;
            case WidthMode.MinutesLeft when needLeft: left = Minutes(right, -options.Span); break;
            case WidthMode.MinutesRight when needRight: right = Minutes(left, options.Span); break;
        }
        if (left.Time > right.Time) throw new InvalidDataException("Dates inversées sur les données du marché.");
        var start = previous is { Start.Pending: false } cachedLeft ? cachedLeft.Start : Extend(left, options.Left, -1);
        var end = previous is { End.Pending: false } cachedRight ? cachedRight.End : Extend(right, options.Right, 1);
        return new(left, right, start, end);
    }
}
