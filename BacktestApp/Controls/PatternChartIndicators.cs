using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

// Only identities and visibility survive a chart restart. Market data, projections
// and incremental layers belong to the attached chart and its current series.
internal sealed class PatternChartIndicators : IDisposable
{
    private readonly CandleChartControl _chart;
    private readonly PatternDefinitionStore _store;
    private readonly int _slot;
    private readonly Dictionary<Guid, PatternInstance> _instances = [];
    internal IReadOnlyDictionary<Guid, PatternInstance> Instances => _instances;
    internal string? Error { get; private set; }
    internal event Action? Changed;

    internal PatternChartIndicators(CandleChartControl chart, PatternDefinitionStore store)
    {
        if (chart.PatternIndicators != null) throw new InvalidOperationException("Graphique déjà associé.");
        _chart = chart;
        _store = store;
        _slot = store.Register(this);
        chart.PatternIndicators = this;
        try
        {
            var references = store.ReadChart(_slot);
            if (references.Length == 0) return;
            var saved = store.LoadAll().ToDictionary(entry => entry.Id);
            foreach (var item in references)
            {
                if (!saved.TryGetValue(item.DefinitionId, out var entry)) continue;
                try
                {
                    var document = PatternDocument.Load(entry);
                    if (document.Rectangles.IsEmpty) continue;
                    chart.ApplyRectangles(document);
                    _instances.Add(item.DefinitionId, item);
                }
                catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex))
                {
                    Error = $"{entry.Name} · {ex.Message}";
                }
            }
            if (_instances.Count != references.Length && Error == null) Save();
        }
        catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex)) { Error = ex.Message; }
    }

    private void Save()
    {
        try
        {
            _store.SaveChart(_slot, _instances.Values);
            Error = null;
        }
        catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex))
        {
            Error = $"Configuration non enregistrée · {ex.Message}";
        }
        Changed?.Invoke();
    }

    internal PatternRectangleRuntime Add(Guid id)
    {
        ObjectDisposedException.ThrowIf(_chart.PatternIndicators != this, this);
        var document = _store.LoadIndicator(id);
        var runtime = _chart.ApplyRectangles(document);
        if (_instances.TryAdd(id, new(id, Guid.NewGuid(), true))) Save();
        return runtime;
    }

    internal void SetVisible(Guid id, bool visible)
    {
        if (!_instances.TryGetValue(id, out var item) || item.Visible == visible) return;
        _instances[id] = item with { Visible = visible };
        _chart.InvalidateVisual();
        Save();
    }

    // Display only: detections and their layers are untouched, so raising the
    // limit or going back to unlimited restores older occurrences immediately.
    internal void SetMaxOccurrences(Guid id, int? maximum)
    {
        PatternOccurrenceLog.Validate(maximum);
        if (!_instances.TryGetValue(id, out var item) || item.MaxOccurrences == maximum) return;
        _instances[id] = item with { MaxOccurrences = maximum };
        _chart.InvalidateVisual();
        Save();
    }

    internal void Remove(Guid id)
    {
        if (!_instances.Remove(id)) return;
        _chart.RemoveRectangles(id);
        Save();
    }

    internal void DefinitionChanged(Guid id, PatternDocument? document)
    {
        if (!_instances.ContainsKey(id)) return;
        if (document == null) { Remove(id); return; }
        try { _chart.ApplyRectangles(document); }
        catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex))
        {
            Remove(id);
            Error = ex.Message;
        }
        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_chart.PatternIndicators != this) return;
        _store.Unregister(_slot);
        _chart.PatternIndicators = null;
        foreach (var id in _instances.Keys) _chart.RemoveRectangles(id);
        _instances.Clear();
        Changed = null;
    }
}
