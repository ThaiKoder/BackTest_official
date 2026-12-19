using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BacktestApp.Controls;

internal sealed class PatternRectangleRuntime
{
    private readonly List<PriceActionCandle> _bars;
    private readonly List<bool> _matches = [];
    private readonly Dictionary<Guid, string> _keys = [];
    private readonly long _duration;
    private string? _detectionKey;
    private int _current;
    private PatternPreviewEvaluator _evaluator = null!;
    private PatternRule _conditions = null!;
    internal readonly Dictionary<Guid, RectangleLayer> Layers = [];
    internal readonly RectangleMetrics Metrics = new();
    internal readonly PatternOccurrenceLog Occurrences = new();
    internal string Name { get; private set; } = "";

    /// <summary>Offsets from N of the candles of a detection with temporal constraints (null: consecutive bars).</summary>
    internal IReadOnlyList<int>? Placement(int rank) => _evaluator.Placement(rank);

    /// <summary>Closed bar of the session at <paramref name="rank"/> (the N of an occurrence).</summary>
    internal PriceActionCandle Bar(int rank) => _bars[rank];

    internal PatternRectangleRuntime(List<PriceActionCandle> bars, long duration)
    {
        _bars = bars;
        _duration = duration;
    }

    internal void Configure(PatternDocument document)
    {
        var library = document.Validate();
        Name = string.IsNullOrWhiteSpace(document.Name) ? "Sans nom" : document.Name;
        var presets = document.Presets.ToDictionary(p => p.Id);
        // Only definitions actually reached by an expression can change its value.
        object Dependencies(IEnumerable<PatternTerm> roots)
        {
            var used = new HashSet<Guid>();
            void Visit(PatternTerm term)
            {
                foreach (var node in term.Nodes())
                    if (node.Reference is Guid id && used.Add(id)) Visit(presets[id].Expression);
            }
            foreach (var root in roots) Visit(root);
            return used.Order().Select(id => new { id, presets[id].Expression }).ToArray();
        }
        var key = JsonSerializer.Serialize(new
        {
            Candles = document.Sequence.Candles.Select(c => new { c.Id, c.Direction, c.Timing }),
            document.Conditions,
            Presets = Dependencies(document.Conditions.Comparisons().SelectMany(c => new[] { c.Left, c.Right }))
        });
        _conditions = document.Conditions;
        var previous = _evaluator;
        _evaluator = PatternPreviewEvaluator.ForMarket(document.Sequence, library, offset => _bars[_current - offset], _duration);
        if (key != _detectionKey)
        {
            _detectionKey = key;
            _matches.Clear();
            Occurrences.Clear();
            _keys.Clear();
            Metrics.Error = null;
            for (int i = 0; i < _bars.Count; i++) Detect(i);
        }
        // Same detections: the place of their candles is still known.
        else _evaluator.InheritPlacements(previous);
        foreach (var id in Layers.Keys.Where(id => !document.Rectangles.Any(r => r.Id == id)).ToArray())
        {
            Metrics.Removed += Layers[id].Items.Count;
            Layers.Remove(id);
            _keys.Remove(id);
        }
        foreach (var item in document.Rectangles)
        {
            string geometryKey = JsonSerializer.Serialize(new
            {
                Drawing = item with { Options = item.Options with { Style = new() } },
                Presets = Dependencies(item.Options.Terms())
            });
            if (_keys.GetValueOrDefault(item.Id) == geometryKey)
            {
                Layers[item.Id].Definition = item;
                continue;
            }
            if (Layers.TryGetValue(item.Id, out var old)) Metrics.Removed += old.Items.Count;
            _keys[item.Id] = geometryKey;
            var layer = Layers[item.Id] = new(item, Metrics);
            for (int i = 0; i < _bars.Count; i++) Apply(layer, i);
        }
    }

    private void Detect(int i)
    {
        _current = i;
        _evaluator.BeginClosedBar(i, i);
        var before = _evaluator.ExpressionCount;
        var result = _evaluator.Evaluate(_conditions);
        Metrics.Expressions += _evaluator.ExpressionCount - before;
        Metrics.Detections++;
        if (result.Value == null && !result.Missing) Metrics.Error = result.Error;
        bool match = result.Value == true;
        _matches.Add(match);
        if (match) Occurrences.Add(i);
    }

    private void Apply(RectangleLayer layer, int i)
    {
        _current = i;
        long before = _evaluator.ExpressionCount;
        long confirmation = checked(_bars[i].TimestampNanoseconds + _duration - 1);
        layer.Advance(_bars, i, confirmation, _matches[i], _evaluator);
        Metrics.Expressions += _evaluator.ExpressionCount - before;
    }

    internal void Append(int index)
    {
        Detect(index);
        foreach (var layer in Layers.Values) Apply(layer, index);
    }

    internal void Rewind(int count)
    {
        _matches.RemoveRange(count, _matches.Count - count);
        Occurrences.Rewind(count);
        Metrics.Error = null;
        foreach (var layer in Layers.Values) layer.Rewind(count);
    }
}

// One shared closed series per chart. Changes to a forming candle never enter
// this buffer. A correction invalidates the dependent chronological suffix.
internal sealed class PatternRectangleSession(long duration)
{
    internal readonly Dictionary<Guid, PatternRectangleRuntime> Patterns = [];
    private readonly List<PriceActionCandle> _bars = [];
    internal int Count => _bars.Count;
    internal long LastTime => _bars.Count == 0 ? 0 : _bars[^1].TimestampNanoseconds;
    internal long ConfirmedThrough => LastTime + duration - 1;
    internal long Duration => duration;

    internal PatternRectangleRuntime Configure(PatternDocument document)
    {
        var id = document.Sequence.Id;
        var runtime = Patterns.GetValueOrDefault(id) ?? new PatternRectangleRuntime(_bars, duration);
        runtime.Configure(document);
        Patterns[id] = runtime;
        return runtime;
    }

    internal void Append(PriceActionCandle bar)
    {
        if (!bar.IsClosed) return;
        if (_bars.Count != 0 && bar.TimestampNanoseconds < LastTime)
            throw new InvalidDataException("Bougies reçues dans le désordre.");
        _bars.Add(bar);
        foreach (var pattern in Patterns.Values) pattern.Append(_bars.Count - 1);
    }

    internal void Sync(int start, int count, Func<int, PriceActionCandle> read, bool verifyOverlap)
    {
        int keep = Math.Min(Count, start + count);
        if (verifyOverlap)
            for (int index = start; index < keep; index++)
                if (_bars[index] != read(index - start)) { keep = index; break; }
        if (keep < Count)
        {
            foreach (var pattern in Patterns.Values) pattern.Rewind(keep);
            _bars.RemoveRange(keep, Count - keep);
        }
        for (int i = Count - start; i < count; i++) Append(read(i));
    }
}
