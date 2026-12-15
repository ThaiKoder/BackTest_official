using BacktestApp.Timeframes;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>Settings edited by the common indicator settings window; null limit = unlimited, null timeframe = chart.</summary>
internal sealed record IndicatorSettings(bool Visible, int? MaxOccurrences, int? TimeframeSeconds);

// Only identities, visibility, display limits and timeframes survive a chart restart. Market
// data, projections and incremental layers belong to the attached chart and its series.
// Several instances may use the same definition: each has its own identifier, timeframe,
// visibility and limit, while the definition (and its detections in one timeframe) is shared.
internal sealed class PatternChartIndicators : IDisposable
{
    private readonly CandleChartControl _chart;
    private readonly PatternDefinitionStore _store;
    private readonly int _slot;
    private readonly List<PatternInstance> _all = [];
    private Dictionary<Guid, PatternInstance> _first = [];

    /// <summary>First instance of each definition (the one managed by the pattern picker).</summary>
    internal IReadOnlyDictionary<Guid, PatternInstance> Instances => _first;

    /// <summary>Every instance, in the order they were added.</summary>
    internal IReadOnlyList<PatternInstance> All => _all;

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
                    // A saved timeframe that this dataset cannot build stays configured and is reported.
                    chart.ApplyRectangles(document, item.TimeframeSeconds);
                    _all.Add(item);
                }
                catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex))
                {
                    Error = $"{entry.Name} · {ex.Message}";
                }
            }
            Reindex();
            if (_all.Count != references.Length && Error == null) Save();
        }
        catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex)) { Error = ex.Message; }
    }

    private void Reindex()
    {
        var first = new Dictionary<Guid, PatternInstance>();
        foreach (var item in _all) first.TryAdd(item.DefinitionId, item);
        _first = first;
    }

    private void Save()
    {
        Reindex();
        try
        {
            _store.SaveChart(_slot, _all);
            Error = null;
        }
        catch (Exception ex) when (PatternDefinitionStore.IsDefinitionError(ex))
        {
            Error = $"Configuration non enregistrée · {ex.Message}";
        }
        Changed?.Invoke();
    }

    internal PatternInstance? Find(Guid instanceId) => _all.FirstOrDefault(item => item.InstanceId == instanceId);

    /// <summary>Shows a definition on the chart (first instance, following the chart's timeframe).</summary>
    internal PatternRectangleRuntime Add(Guid id)
    {
        ObjectDisposedException.ThrowIf(_chart.PatternIndicators != this, this);
        var document = _store.LoadIndicator(id);
        var runtime = _chart.ApplyRectangles(document);
        if (!_first.ContainsKey(id))
        {
            _all.Add(new(id, Guid.NewGuid(), true));
            Save();
        }
        return runtime;
    }

    /// <summary>
    /// Adds another instance of a definition with its own timeframe and settings, copied
    /// from <paramref name="template"/> when given. The definition is not duplicated.
    /// </summary>
    internal PatternInstance AddInstance(Guid definitionId, int? timeframeSeconds, PatternInstance? template = null)
    {
        ObjectDisposedException.ThrowIf(_chart.PatternIndicators != this, this);
        CheckTimeframe(timeframeSeconds);
        var document = _store.LoadIndicator(definitionId);
        _chart.ApplyRectangles(document, timeframeSeconds);
        var instance = new PatternInstance(definitionId, Guid.NewGuid(), template?.Visible ?? true,
            template?.MaxOccurrences, timeframeSeconds);
        _all.Add(instance);
        Save();
        return instance;
    }

    internal void SetVisible(Guid id, bool visible)
    {
        if (!_first.TryGetValue(id, out var item) || item.Visible == visible) return;
        Replace(item, item with { Visible = visible });
    }

    // Display only: detections and their layers are untouched, so raising the
    // limit or going back to unlimited restores older occurrences immediately.
    internal void SetMaxOccurrences(Guid id, int? maximum)
    {
        PatternOccurrenceLog.Validate(maximum);
        if (!_first.TryGetValue(id, out var item) || item.MaxOccurrences == maximum) return;
        Replace(item, item with { MaxOccurrences = maximum });
    }

    /// <summary>
    /// Applies the settings window to one instance. Only that instance changes: its
    /// identifier, definition and style are kept; a new timeframe replaces its
    /// calculation context (detections of the old timeframe are no longer drawn for
    /// it). Other instances and strategies using the definition are not touched.
    /// </summary>
    internal void Configure(Guid instanceId, IndicatorSettings settings)
    {
        PatternOccurrenceLog.Validate(settings.MaxOccurrences);
        var item = Find(instanceId) ?? throw new InvalidOperationException("Instance introuvable.");
        if (settings.TimeframeSeconds != item.TimeframeSeconds)
        {
            CheckTimeframe(settings.TimeframeSeconds);
            _chart.ApplyRectangles(_store.LoadIndicator(item.DefinitionId), settings.TimeframeSeconds);
        }
        var updated = item with
        {
            Visible = settings.Visible, MaxOccurrences = settings.MaxOccurrences, TimeframeSeconds = settings.TimeframeSeconds
        };
        if (updated == item) return;
        Replace(item, updated);
        if (item.TimeframeSeconds != updated.TimeframeSeconds) ReleaseUnused(item.DefinitionId, item.TimeframeSeconds);
    }

    private void CheckTimeframe(int? seconds)
    {
        if (seconds is not int value) return;
        var availability = TimeframeCatalog.Availability(value, _chart.BaseIntervalSeconds);
        if (!availability.IsAvailable)
            throw new InvalidOperationException($"{TimeframeCatalog.Label(value)} indisponible : {availability.Reason}");
    }

    private void Replace(PatternInstance before, PatternInstance after)
    {
        _all[_all.IndexOf(before)] = after;
        _chart.InvalidateVisual();
        Save();
    }

    /// <summary>Removes every instance of a definition.</summary>
    internal void Remove(Guid id)
    {
        if (_all.RemoveAll(item => item.DefinitionId == id) == 0) return;
        _chart.RemoveRectangles(id);
        Save();
    }

    /// <summary>Removes one instance; the others, even of the same definition, are kept.</summary>
    internal void RemoveInstance(Guid instanceId)
    {
        var item = Find(instanceId);
        if (item == null) return;
        _all.Remove(item);
        ReleaseUnused(item.DefinitionId, item.TimeframeSeconds);
        Save();
    }

    private void ReleaseUnused(Guid definitionId, int? timeframeSeconds)
    {
        if (_all.Any(other => other.DefinitionId == definitionId && other.TimeframeSeconds == timeframeSeconds)) return;
        if (_all.Any(other => other.DefinitionId == definitionId)) _chart.ReleaseRectangles(definitionId, timeframeSeconds);
        else _chart.RemoveRectangles(definitionId);
    }

    internal void DefinitionChanged(Guid id, PatternDocument? document)
    {
        if (!_all.Any(item => item.DefinitionId == id)) return;
        if (document == null) { Remove(id); return; }
        try
        {
            foreach (var timeframe in _all.Where(item => item.DefinitionId == id).Select(item => item.TimeframeSeconds).Distinct())
                _chart.ApplyRectangles(document, timeframe);
        }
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
        foreach (var id in _all.Select(item => item.DefinitionId).Distinct()) _chart.RemoveRectangles(id);
        _all.Clear();
        _first = [];
        Changed = null;
    }
}
