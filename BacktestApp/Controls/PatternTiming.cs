using BacktestApp.Strategy;
using MarketData.Core;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>Validation, references and labels of the temporal constraints of candles, shared by every editor and engine.</summary>
internal static class CandleTimingRules
{
    /// <summary>What is missing or impossible in the constraint itself (null: none).</summary>
    internal static string? Problem(CandleTiming timing)
    {
        if (!Enum.IsDefined(timing.Mode)) return "Mode temporel inconnu.";
        if (!StrategyTime.IsSupported(timing.Zone)) return $"Fuseau horaire non pris en charge : {timing.Zone}.";
        if (timing.UsesTime != (timing.Time != null)) return timing.UsesTime ? "Indiquez une heure." : "Une contrainte de date n'a pas d'heure.";
        if (timing.UsesDate != (timing.Date != null)) return timing.UsesDate ? "Indiquez une date." : "Une contrainte d'heure n'a pas de date.";
        if (timing.Date is { Year: < 1971 }) return "Date antérieure à 1971.";
        if (timing.Relation is { } relation)
        {
            if (timing.Mode != CandleTimingMode.Time) return "Une relation temporelle porte sur une heure.";
            if (relation.CandleId == Guid.Empty || !Enum.IsDefined(relation.Position)) return "Choisissez la bougie de référence.";
        }
        if (timing.Mode == CandleTimingMode.DateTime && StrategyTime.Instants(timing.Date!.Value, timing.Time!.Value, timing.Zone).Count == 0)
            return $"Heure inexistante en {timing.Zone} (passage à l'heure d'été).";
        return null;
    }

    /// <summary>Problems of the constraints of one sequence. References to other sequences are left to the strategy.</summary>
    internal static string? Problem(CandleSequencePreview sequence)
    {
        if (sequence.Candles.All(c => c.Timing == null)) return null;
        var byId = sequence.Candles.ToDictionary(c => c.Id);
        foreach (var candle in sequence.Candles)
        {
            if (candle.Timing is not { } timing) continue;
            if (Problem(timing) is string problem) return $"{candle.ReferenceLabel} : {problem}";
            if (timing.Relation is not { } relation) continue;
            if (IsCircular(candle.Id, byId.GetValueOrDefault)) return $"{candle.ReferenceLabel} : référence temporelle circulaire.";
            if (byId.TryGetValue(relation.CandleId, out var reference) &&
                (relation.Position == CandleTimingPosition.After) != (reference.BarsAgo > candle.BarsAgo))
                return $"{candle.ReferenceLabel} est placée {(reference.BarsAgo > candle.BarsAgo ? "après" : "avant")} {reference.ReferenceLabel} : " +
                    "la relation temporelle dit le contraire.";
        }
        return null;
    }

    /// <summary>Whether following the references from <paramref name="start"/> comes back to a candle already met.</summary>
    internal static bool IsCircular(Guid start, Func<Guid, CandlePreviewConfiguration?> find)
    {
        var seen = new HashSet<Guid> { start };
        for (var id = find(start)?.Timing?.Relation?.CandleId; id is Guid next; id = find(next)?.Timing?.Relation?.CandleId)
            if (!seen.Add(next)) return true;
        return false;
    }

    /// <summary>Candles constrained relatively to a candle of another sequence.</summary>
    internal static IEnumerable<CandlePreviewConfiguration> External(CandleSequencePreview sequence) =>
        sequence.Candles.Where(c => c.Timing?.Relation is { } r && sequence.Candles.All(o => o.Id != r.CandleId));

    /// <summary>The candles with their references following <paramref name="ids"/>; unknown references are kept.</summary>
    internal static CandlePreviewConfiguration[] Remap(IEnumerable<CandlePreviewConfiguration> candles, IReadOnlyDictionary<Guid, Guid> ids) =>
        candles.Select(c => c.Timing is { Relation: { } r } t && ids.TryGetValue(r.CandleId, out var id)
            ? c with { Timing = t with { Relation = r with { CandleId = id } } } : c).ToArray();

    /// <summary>
    /// Indication drawn near the candle: « 20:00 », « 01:00 +1J », « 18/12/2026 », in UTC as the main chart; another zone
    /// is always named (« 09:00 NY »), as it designates another bar there. The day shift is the nominal one
    /// relative to the reference; a reference that cannot be found or is circular is marked « ⚠ ».
    /// </summary>
    internal static string Label(CandlePreviewConfiguration candle, Func<Guid, CandlePreviewConfiguration?> find)
    {
        if (candle.Timing is not { } timing) return "";
        string time = timing.Time is { } t ? t.ToString(t.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture) : "";
        string date = timing.Date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "";
        string text = string.Join(" ", new[] { date, time, ZoneSuffix(timing.Zone) }.Where(s => s.Length > 0));
        if (timing.Relation is not { } relation) return text;
        if (find(relation.CandleId) is not { } reference || IsCircular(candle.Id, id => id == candle.Id ? candle : find(id))) return "⚠ " + text;
        int days = DayShift(timing, reference.Timing);
        return days == 0 ? text : $"{text} {(days > 0 ? "+" : "−")}{Math.Abs(days)}J";
    }

    /// <summary>Zone of the time axis of the main chart, where patterns are detected.</summary>
    internal const string ChartZone = StrategyTime.Utc;

    /// <summary>
    /// Zone proposed for a new constraint: the one already used by the pattern, then by the other candles of the
    /// construction, so that two times of one pattern never silently differ; otherwise the one of the main chart.
    /// </summary>
    internal static string DefaultZone(CandleSequencePreview sequence, IEnumerable<CandlePreviewConfiguration> others) =>
        sequence.Candles.Concat(others).Select(c => c.Timing?.Zone).FirstOrDefault(z => z != null) ?? ChartZone;

    private static string ZoneSuffix(string zone) => zone switch
    {
        ChartZone => "",
        StrategyTime.NewYork => "NY",
        _ => zone[(zone.LastIndexOf('/') + 1)..]
    };

    // Without a time of day, or with two zones and no date to compare them on, the shift is unknown: nothing is shown.
    private static int DayShift(CandleTiming timing, CandleTiming? reference)
    {
        if (timing.Time is not { } own || reference?.Time is not { } other) return 0;
        if (timing.Zone != reference.Zone)
        {
            if (reference.Date is not { } day || StrategyTime.Instants(day, other, reference.Zone) is not [var instant, ..]) return 0;
            other = TimeOnly.FromDateTime(StrategyTime.ToLocal(instant, timing.Zone).Local);
        }
        return timing.Relation!.Position == CandleTimingPosition.After ? own <= other ? 1 : 0 : own >= other ? -1 : 0;
    }
}

/// <summary>Why a candle was not found: never replaced by another one.</summary>
internal enum CandleSearchStatus { Found, History, Absent }

internal readonly record struct CandleSearch(CandleSearchStatus Status, int Offset = -1)
{
    internal bool Found => Status == CandleSearchStatus.Found;

    internal string Message => Status == CandleSearchStatus.Absent
        ? "Bougie absente à l'heure ou à la date demandée." : "Aucune bougie compatible dans l'historique disponible.";
}

/// <summary>
/// Finds the bars that satisfy a temporal constraint in a closed series read by offset from its latest bar. A bar
/// is designated by its opening (the convention of every series of the application) and covers
/// [opening, opening + duration): a time of day designates the bar that contains it, whatever the timeframe.
/// Dates are calendar dates of the constraint's zone, also inside an overnight session.
/// <para>
/// When no bar covers the wanted instant, two cases are distinguished from the data, as the application has no
/// calendar of closures: a hole of at least <see cref="ClosureNanoseconds"/> (the daily CME maintenance hour, a
/// week-end, a holiday) is a closed market and the next occurrence of the time is searched; a shorter one is a missing
/// bar and nothing is found.
/// </para>
/// </summary>
internal sealed class CandleTimeSearch(Func<int, PriceActionCandle> read, int available, long duration)
{
    internal const long ClosureNanoseconds = 60 * MarketDataFormat.NanosecondsPerMinute;
    /// <summary>Longest closure crossed to reach the next occurrence of a time of day.</summary>
    private const int MaximumDays = 10;

    internal long Open(int offset) => read(offset).TimestampNanoseconds;
    internal long End(int offset) => checked(Open(offset) + duration);

    internal bool Matches(CandleTiming timing, int offset)
    {
        long open = Open(offset), end = End(offset);
        var first = Day(open, timing.Zone);
        if (timing.Mode == CandleTimingMode.Date) return first == timing.Date;
        if (timing.Mode == CandleTimingMode.DateTime)
            return StrategyTime.Instants(timing.Date!.Value, timing.Time!.Value, timing.Zone).Any(t => t >= open && t < end);
        for (var day = first; day <= Day(end - 1, timing.Zone); day = day.AddDays(1))
            foreach (long t in StrategyTime.Instants(day, timing.Time!.Value, timing.Zone))
                if (t >= open && t < end) return true;
        return false;
    }

    /// <summary>The nearest compatible bar at offset <paramref name="from"/> or older, for an instant before <paramref name="before"/>.</summary>
    internal CandleSearch Before(CandleTiming timing, long before, int from)
    {
        if (from >= available) return new(CandleSearchStatus.History);
        if (timing.Mode == CandleTimingMode.Date)
        {
            var next = StrategyTime.Instants(timing.Date!.Value.AddDays(1), TimeOnly.MinValue, timing.Zone);
            int last = Latest(Math.Min(before, next[0]) - 1, from);
            if (last >= available) return new(CandleSearchStatus.History);
            return Day(Open(last), timing.Zone) == timing.Date ? new(CandleSearchStatus.Found, last) : new(CandleSearchStatus.Absent);
        }
        var day = timing.Date ?? Day(before - 1, timing.Zone);
        for (int i = 0; i <= (timing.Date == null ? MaximumDays : 0); i++, day = day.AddDays(-1))
            foreach (long t in StrategyTime.Instants(day, timing.Time!.Value, timing.Zone).Reverse())
            {
                if (t >= before) continue;
                if (At(t, from) is not { } found) continue;
                if (found.Status != CandleSearchStatus.Absent || timing.Date != null || !Closed(t)) return found;
            }
        return new(timing.Date == null ? CandleSearchStatus.History : CandleSearchStatus.Absent);
    }

    /// <summary>The nearest compatible bar for an instant at or after <paramref name="after"/>; never one that does not exist yet.</summary>
    internal CandleSearch After(CandleTiming timing, long after)
    {
        var day = Day(after, timing.Zone);
        for (int i = 0; i <= MaximumDays; i++, day = day.AddDays(1))
            foreach (long t in StrategyTime.Instants(day, timing.Time!.Value, timing.Zone))
            {
                if (t < after) continue;
                if (available == 0 || t >= End(0)) return new(CandleSearchStatus.History);
                var found = At(t, 0)!.Value;
                if (found.Found || found.Status == CandleSearchStatus.Absent && !Closed(t)) return found;
            }
        return new(CandleSearchStatus.History);
    }

    // Null when only a bar more recent than `from` covers the instant.
    private CandleSearch? At(long t, int from)
    {
        int offset = Latest(t, 0);
        if (offset >= available) return new(CandleSearchStatus.History);
        if (t >= End(offset)) return new(CandleSearchStatus.Absent);
        return offset >= from ? new(CandleSearchStatus.Found, offset) : null;
    }

    private bool Closed(long t)
    {
        int previous = Latest(t, 0);
        return previous > 0 && previous < available && Open(previous - 1) - End(previous) >= ClosureNanoseconds;
    }

    /// <summary>Smallest offset from <paramref name="from"/> whose bar opened at or before the instant (<see cref="available"/>: none).</summary>
    private int Latest(long t, int from)
    {
        int low = from, high = available;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (Open(middle) <= t) high = middle;
            else low = middle + 1;
        }
        return low;
    }

    private static DateOnly Day(long t, string zone) => DateOnly.FromDateTime(StrategyTime.ToLocal(t, zone).Local);
}

/// <summary>
/// Places the candles of a constrained sequence in the market, N being the bar evaluated. Only past bars are read.
/// <list type="bullet">
/// <item>unconstrained candles stay contiguous to their neighbours, as in any pattern;</item>
/// <item>a constrained candle followed by another constrained one is searched on its own: the nearest compatible bar
/// before the candle that follows it (or before its reference);</item>
/// <item>« after a reference » holds when the candle is the first compatible bar after the reference. When the
/// reference itself has no constraint, every bar for which this holds is a candidate, the most recent first.</item>
/// </list>
/// </summary>
internal sealed class PatternTimeResolver
{
    private const long FloatingNanoseconds = 10L * StrategyValue.NanosecondsPerDay;
    private readonly CandlePreviewConfiguration[] _candles;   // Index: BarsAgo.
    private readonly int?[] _reference;                      // BarsAgo of the reference, when it is in the sequence.
    private readonly bool[] _open;                           // Whether other bars may lie between BarsAgo i and i − 1.
    private readonly long _duration;

    private PatternTimeResolver(CandleSequencePreview sequence, long duration)
    {
        _duration = duration;
        _candles = sequence.Candles.OrderBy(c => c.BarsAgo).ToArray();
        var positions = _candles.ToDictionary(c => c.Id, c => c.BarsAgo);
        _reference = _candles.Select(c => c.Timing?.Relation is { } r && positions.TryGetValue(r.CandleId, out int p) ? p : (int?)null).ToArray();
        _open = new bool[_candles.Length];
        bool newer = false;
        for (int i = 0; i < _candles.Length; i++)
        {
            _open[i] = i > 0 && newer && _candles[i].Timing != null;
            newer |= _candles[i].Timing != null;
        }
        for (int i = 0; i < _candles.Length; i++)
        {
            if (_reference[i] is not int r) continue;
            int low = Math.Min(i, r) + 1, high = Math.Max(i, r);
            if (Enumerable.Range(low, high - low + 1).All(gap => !_open[gap])) _open[r > i ? i + 1 : i] = true;
        }
    }

    /// <summary>Null for a sequence without temporal constraint: its candles are the consecutive bars N − x.</summary>
    internal static PatternTimeResolver? For(CandleSequencePreview sequence, long duration) =>
        sequence.Candles.Any(c => c.Timing != null) ? new(sequence, duration) : null;

    /// <summary>Why the last enumeration gave nothing although N was compatible (null: the constraints are simply not met).</summary>
    internal string? Failure { get; private set; }

    /// <summary>The possible offsets from N of each candle, indexed by BarsAgo; at most one unless a reference is free.</summary>
    internal IEnumerable<int[]> Resolve(int available, Func<int, PriceActionCandle> read)
    {
        Failure = null;
        if (available <= 0) return [];
        return Place(new CandleTimeSearch(read, available, _duration), available, new int[_candles.Length], 0);
    }

    private IEnumerable<int[]> Place(CandleTimeSearch search, int available, int[] at, int first)
    {
        if (first == _candles.Length)
        {
            for (int i = 0; i < at.Length; i++)
                if (!Follows(search, at, i)) yield break;
            yield return (int[])at.Clone();
            yield break;
        }
        int last = first;
        while (last + 1 < _candles.Length && !_open[last + 1]) last++;
        int earliest = first == 0 ? 0 : at[first - 1] + 1;
        int timed = Array.FindIndex(_candles, first, last - first + 1, c => c.Timing != null);
        int start = earliest;
        if (first != 0 && timed >= 0)
        {
            var timing = _candles[timed].Timing!;
            int from = earliest + timed - first;
            if (from >= available) { Failure ??= new CandleSearch(CandleSearchStatus.History).Message; yield break; }
            // « Before » is counted from the reference, otherwise from the candle that follows.
            int limit = timing.Relation is { Position: CandleTimingPosition.Before } && _reference[timed] is int r && r < first ? at[r] : at[first - 1];
            var found = search.Before(timing, search.Open(limit), limit + 1);
            if (!found.Found) { Failure ??= found.Message; yield break; }
            if (found.Offset < from) yield break;                       // It would overlap the candles that follow.
            start = found.Offset - (timed - first);
        }
        bool floating = first != 0 && timed < 0;
        long oldest = floating ? search.Open(at[first - 1]) - FloatingNanoseconds : 0;
        for (int offset = start; ; offset++)
        {
            if (offset + last - first >= available) { Failure ??= new CandleSearch(CandleSearchStatus.History).Message; yield break; }
            for (int i = first; i <= last; i++) at[i] = offset + i - first;
            bool compatible = Enumerable.Range(first, last - first + 1).All(i => _candles[i].Timing is not { } t || search.Matches(t, at[i]));
            if (compatible)
            {
                // Going further back never makes the following candle the nearest one again.
                if (floating && (!Follows(search, at, first - 1, last) || search.Open(offset) < oldest)) yield break;
                foreach (var placed in Place(search, available, at, last + 1)) yield return placed;
            }
            if (!floating) yield break;
        }
    }

    private bool Follows(CandleTimeSearch search, int[] at, int candle, int placed = int.MaxValue) =>
        _candles[candle].Timing is not { Relation.Position: CandleTimingPosition.After } timing ||
        _reference[candle] is not int reference || reference > placed ||
        search.After(timing, search.End(at[reference])) is { Found: true } found && found.Offset == at[candle];
}
