using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BacktestApp.Controls;

// MaxOccurrences is a display preference: null shows every detection (also the value of older files).
// TimeframeSeconds is the calculation timeframe of the instance: null follows the chart (the behaviour,
// and the value, of files written before multi-timeframe support). Several instances may share a definition.
internal sealed record PatternInstance(Guid DefinitionId, Guid InstanceId, bool Visible, int? MaxOccurrences = null,
    int? TimeframeSeconds = null);

internal sealed partial class PatternDefinitionStore
{
    // One publisher per local library on the Avalonia UI thread.
    private static readonly List<WeakReference<PatternDefinitionStore>> Stores = [];
    internal static PatternDefinitionStore Shared(string? root = null)
    {
        var candidate = new PatternDefinitionStore(root);
        Stores.RemoveAll(reference => !reference.TryGetTarget(out _));
        foreach (var reference in Stores)
            if (reference.TryGetTarget(out var existing) &&
                string.Equals(existing._path, candidate._path, StringComparison.OrdinalIgnoreCase))
                return existing;
        Stores.Add(new(candidate));
        return candidate;
    }

    private readonly Dictionary<int, PatternChartIndicators> _charts = [];
    internal event Action? CatalogChanged;
    internal bool IsActive(Guid id) => _charts.Values.Any(chart => chart.Instances.ContainsKey(id));

    internal int Register(PatternChartIndicators chart)
    {
        int slot = 0;
        while (_charts.ContainsKey(slot)) slot++;
        _charts.Add(slot, chart);
        return slot;
    }

    internal void Unregister(int slot) => _charts.Remove(slot);

    private string ChartPath(int slot) => Path.Combine(Path.GetDirectoryName(_path)!, $"chart-{slot}.json");

    internal PatternInstance[] ReadChart(int slot)
    {
        string path = ChartPath(slot);
        if (!File.Exists(path)) return [];
        var items = JsonSerializer.Deserialize<PatternInstance[]>(File.ReadAllText(path), Options);
        if (items == null || items.Any(item => item == null || item.InstanceId == Guid.Empty ||
            item.DefinitionId == Guid.Empty || item.MaxOccurrences <= 0 || item.TimeframeSeconds <= 0) ||
            items.DistinctBy(item => item.InstanceId).Count() != items.Length)
            throw new InvalidDataException("Configuration des indicateurs invalide.");
        return items;
    }

    internal void SaveChart(int slot, IEnumerable<PatternInstance> instances) =>
        WriteFile(ChartPath(slot), instances.ToArray());

    internal static bool IsDefinitionError(Exception error) => error is InvalidDataException or IOException or
        UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or OverflowException;

    private readonly Dictionary<Guid, (DateTimeOffset Updated, bool Valid, bool HasRectangle)> _index = [];

    private PatternDocument? Index(SavedPatternDefinition entry)
    {
        try
        {
            var document = PatternDocument.Load(entry);
            _index[entry.Id] = (entry.UpdatedAtUtc, true, document.Rectangles.Any(d => !d.Options.IsLine));
            return document.Rectangles.IsEmpty ? null : document;
        }
        catch (Exception ex) when (IsDefinitionError(ex))
        {
            _index[entry.Id] = (entry.UpdatedAtUtc, false, false);
            return null;
        }
    }

    internal IReadOnlyList<(Guid Id, string Name)> Catalog(out int invalid, PatternChartIndicators? chart = null)
    {
        invalid = 0;
        var entries = new List<(Guid, string)>();
        foreach (var entry in LoadAll())
        {
            if (!_index.TryGetValue(entry.Id, out var item) || item.Updated != entry.UpdatedAtUtc)
            {
                Index(entry);
                item = _index[entry.Id];
            }
            if (!item.Valid) invalid++;
            else if (item.HasRectangle || chart?.Instances.ContainsKey(entry.Id) == true)
                entries.Add((entry.Id, entry.Name));
        }
        return entries;
    }

    private void Publish(Guid id, SavedPatternDefinition? saved)
    {
        _index.Remove(id);
        var document = saved == null ? null : Index(saved);
        foreach (var chart in _charts.Values)
            chart.DefinitionChanged(id, document);
        CatalogChanged?.Invoke();
        if (document != null) return;

        // Also forget references belonging to windows that are currently closed.
        string[] paths;
        try { paths = Directory.GetFiles(Path.GetDirectoryName(_path)!, "chart-*.json"); }
        catch (Exception ex) when (IsDefinitionError(ex))
        {
            System.Diagnostics.Trace.TraceWarning("Nettoyage différé des graphiques · {0}", ex.Message);
            return;
        }
        foreach (var path in paths)
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(path).AsSpan(6), out int slot) ||
                slot < 0 || _charts.ContainsKey(slot)) continue;
            try
            {
                var instances = ReadChart(slot);
                if (instances.Any(item => item.DefinitionId == id))
                    SaveChart(slot, instances.Where(item => item.DefinitionId != id));
            }
            catch (Exception ex) when (IsDefinitionError(ex))
            {
                // A missing definition is also pruned on restoration.
                System.Diagnostics.Trace.TraceWarning("Configuration {0} : {1}", path, ex.Message);
            }
        }
    }
}
