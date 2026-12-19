using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;

namespace BacktestApp.Strategy;

/// <summary>
/// Detects the patterns used by a strategy on the strategy's own closed series and
/// keeps every occurrence with its drawings. It owns a dedicated
/// <see cref="PatternRectangleSession"/> (existing API, unchanged), so detections and
/// drawings do not depend on the chart buffer, on the chart's display limit
/// (circular system) or on rendering. Patterns without drawing are evaluated by a
/// <see cref="StrategyPatternDetector"/>. A runner keeps one feed per timeframe; the
/// timeframe is part of every occurrence key.
/// </summary>
internal sealed class StrategyPatternFeed : IStrategyOccurrenceSource
{
    private sealed class Pattern(Guid id)
    {
        internal readonly Guid Id = id;
        internal StrategyPatternDetector? Detector;
        internal PatternRectangleRuntime? Runtime;
        internal readonly Dictionary<Guid, StrategyObjectShape> Drawings = [];
        internal readonly List<StrategyOccurrence> Occurrences = [];
    }

    private readonly List<PriceActionCandle> _bars = [];
    private readonly Dictionary<Guid, Pattern> _patterns = [];
    private readonly PatternRectangleSession _session;
    private readonly StrategyMarketContext _detection;
    private readonly long _barDuration;

    internal StrategyPatternFeed(IEnumerable<PatternDocument> documents, long barDurationNanoseconds, int timeframeSeconds = 0)
    {
        ArgumentNullException.ThrowIfNull(documents);
        _barDuration = barDurationNanoseconds;
        TimeframeSeconds = timeframeSeconds;
        _session = new PatternRectangleSession(barDurationNanoseconds);
        _detection = new StrategyMarketContext(new PatternPresetLibrary(), FuturesInstrument.Nq, barDurationNanoseconds);
        foreach (var document in documents)
        {
            var pattern = new Pattern(document.Sequence.Id);
            if (!_patterns.TryAdd(pattern.Id, pattern))
                throw new InvalidOperationException($"Pattern utilisé deux fois : {document.Name}.");
            if (document.Rectangles.IsEmpty)
            {
                pattern.Detector = new StrategyPatternDetector(document, barDurationNanoseconds);
                continue;
            }
            pattern.Runtime = _session.Configure(document);
            foreach (var drawing in document.Rectangles)
                pattern.Drawings[drawing.Id] = drawing.Options.IsLine ? StrategyObjectShape.Line : StrategyObjectShape.Rectangle;
        }
    }

    internal IReadOnlyList<PriceActionCandle> Bars => _bars;

    /// <summary>Timeframe of the series in seconds, written into each occurrence key (0: unspecified).</summary>
    internal int TimeframeSeconds { get; }
    internal IEnumerable<Guid> PatternIds => _patterns.Keys;

    internal IReadOnlyList<StrategyOccurrence> OccurrencesOf(Guid patternId) =>
        _patterns.TryGetValue(patternId, out var pattern) ? pattern.Occurrences : [];

    /// <summary>Appends the next closed bar and returns the occurrences detected on it.</summary>
    internal IReadOnlyList<StrategyOccurrence> Append(PriceActionCandle bar)
    {
        if (!bar.IsClosed) throw new InvalidDataException("Seules les bougies clôturées alimentent la détection.");
        if (_bars.Count != 0 && bar.TimestampNanoseconds < _bars[^1].TimestampNanoseconds)
            throw new InvalidDataException("Bougies reçues dans le désordre.");
        _bars.Add(bar);
        int rank = _bars.Count - 1;
        _session.Append(bar);
        _detection.MoveTo(checked(bar.TimestampNanoseconds + _barDuration - 1), _bars.Count, i => _bars[rank - i]);

        List<StrategyOccurrence>? found = null;
        foreach (var pattern in _patterns.Values)
        {
            bool detected = pattern.Detector != null
                ? pattern.Detector.Detect(_detection, out _).Value == true
                : pattern.Runtime!.Occurrences.Count != 0 && pattern.Runtime.Occurrences.Ranks[^1] == rank;
            if (!detected) continue;
            var occurrence = new StrategyOccurrence(Key(pattern.Id, rank), rank,
                checked(bar.TimestampNanoseconds + _barDuration - 1), Snapshots(pattern, rank))
            {
                Placement = pattern.Detector != null ? pattern.Detector.Placement(rank) : pattern.Runtime!.Placement(rank)
            };
            pattern.Occurrences.Add(occurrence);
            (found ??= []).Add(occurrence);
        }
        return found ?? (IReadOnlyList<StrategyOccurrence>)[];
    }

    /// <summary>Keeps only the first <paramref name="count"/> bars, with the detections and drawing states of that past.</summary>
    internal void Rewind(int count)
    {
        if (count < 0 || count > _bars.Count) throw new ArgumentOutOfRangeException(nameof(count));
        if (count == _bars.Count) return;
        _session.Sync(0, count, i => _bars[i], false);
        _bars.RemoveRange(count, _bars.Count - count);
        foreach (var pattern in _patterns.Values)
            pattern.Occurrences.RemoveAll(o => o.Rank >= count);
    }

    public StrategyOccurrence? Latest(Guid patternId, int back, long nowNanoseconds)
    {
        if (back < 0 || !_patterns.TryGetValue(patternId, out var pattern)) return null;
        for (int i = pattern.Occurrences.Count - 1; i >= 0; i--)
        {
            var occurrence = pattern.Occurrences[i];
            if (occurrence.AvailableAtNanoseconds > nowNanoseconds) continue;
            if (back-- == 0) return occurrence;
        }
        return null;
    }

    public StrategyObjectSnapshot? Live(StrategyEventKey occurrence, Guid drawingId)
    {
        if (!_patterns.TryGetValue(occurrence.DefinitionId, out var pattern) ||
            pattern.Runtime?.Layers.TryGetValue(drawingId, out var layer) != true ||
            Find(pattern, occurrence) is not { } known)
            return null;
        return Snapshot(pattern, layer!, drawingId, known.Rank);
    }

    /// <summary>Copy of an occurrence whose drawings are captured in their current state.</summary>
    internal StrategyOccurrence Capture(StrategyOccurrence occurrence)
    {
        var pattern = _patterns[occurrence.PatternId];
        return occurrence with { Objects = Snapshots(pattern, occurrence.Rank) };
    }

    private static StrategyOccurrence? Find(Pattern pattern, StrategyEventKey key)
    {
        var list = pattern.Occurrences;
        int low = 0, high = list.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            var key2 = list[middle].Key;
            int order = key2.BarTimestampNanoseconds != key.BarTimestampNanoseconds
                ? key2.BarTimestampNanoseconds.CompareTo(key.BarTimestampNanoseconds)
                : key2.Ordinal.CompareTo(key.Ordinal);
            if (order == 0) return list[middle];
            if (order < 0) low = middle + 1;
            else high = middle - 1;
        }
        return null;
    }

    private StrategyEventKey Key(Guid patternId, int rank)
    {
        long time = _bars[rank].TimestampNanoseconds;
        int ordinal = 0;
        while (rank - ordinal - 1 >= 0 && _bars[rank - ordinal - 1].TimestampNanoseconds == time) ordinal++;
        return new(patternId, time, ordinal, TimeframeSeconds);
    }

    private static ImmutableArray<StrategyObjectSnapshot> Snapshots(Pattern pattern, int rank)
    {
        if (pattern.Runtime == null) return [];
        var builder = ImmutableArray.CreateBuilder<StrategyObjectSnapshot>();
        foreach (var (drawingId, layer) in pattern.Runtime.Layers)
            if (Snapshot(pattern, layer, drawingId, rank) is { } snapshot) builder.Add(snapshot);
        return builder.ToImmutable();
    }

    private static StrategyObjectSnapshot? Snapshot(Pattern pattern, RectangleLayer layer, Guid drawingId, int rank)
    {
        var items = layer.Items;
        int low = 0, high = items.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (items[middle].N < rank) low = middle + 1;
            else high = middle;
        }
        // A drawing whose geometry could not be resolved has no item for this occurrence.
        if (low == items.Count || items[low].N != rank) return null;
        return new StrategyObjectSnapshot(drawingId, pattern.Drawings[drawingId], items[low].State);
    }
}
