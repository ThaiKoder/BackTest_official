using BacktestApp.Controls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BacktestApp.Strategy;

/// <summary>
/// One use of a saved strategy as an indicator of the main chart. The definition is never copied: the
/// instance keeps only its identifier and its display settings (visibility, number of attempts shown).
/// </summary>
internal sealed record StrategyIndicatorInstance(Guid InstanceId, Guid StrategyId, bool Visible = true, int? MaxOccurrences = null);

/// <summary>
/// Saved strategies shown on the main chart as indicators (§130–§144). Each instance runs the real
/// <see cref="StrategyRunner"/> through a <see cref="StrategyReplaySession"/> on the closed bars under the Replay
/// cursor, exactly as the visual backtest of the Strategy Builder: same step validation, invalidation, expiry,
/// references and virtual position, no look-ahead, rewind when the Replay goes back. It never sends an order.
/// Display settings never change the attempts: the occurrence limit only selects the last attempts drawn.
/// </summary>
internal sealed class StrategyChartIndicators
{
    /// <summary>Closed bars evaluated when an instance starts (the history before the Replay cursor).</summary>
    internal const int HistoryBars = 5000;

    private readonly StrategyDefinitionStore _strategies;
    private readonly PatternDefinitionStore _patterns;
    private readonly string _path;
    private readonly List<StrategyIndicatorInstance> _all = [];
    private readonly Dictionary<Guid, StrategyReplaySession> _sessions = [];
    private readonly Dictionary<Guid, string> _names = [];
    private readonly Dictionary<Guid, string> _errors = [];

    internal StrategyChartIndicators(StrategyDefinitionStore strategies, PatternDefinitionStore patterns)
    {
        _strategies = strategies;
        _patterns = patterns;
        _path = Path.Combine(Path.GetDirectoryName(strategies.FilePath)!, "strategy-indicators.json");
        try
        {
            if (File.Exists(_path) && JsonSerializer.Deserialize<StrategyIndicatorInstance[]>(File.ReadAllText(_path)) is { } saved)
            {
                var known = _strategies.LoadAll().Select(s => s.Id).ToHashSet();
                _all.AddRange(saved.Where(item => item.InstanceId != Guid.Empty && known.Contains(item.StrategyId) &&
                    item.MaxOccurrences is null or > 0).DistinctBy(item => item.InstanceId));
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Error = $"Stratégies du graphique illisibles : {error.Message}";
        }
    }

    internal event Action? Changed;

    internal string? Error { get; private set; }

    internal IReadOnlyList<StrategyIndicatorInstance> All => _all;

    internal StrategyIndicatorInstance? Find(Guid instanceId) => _all.FirstOrDefault(i => i.InstanceId == instanceId);

    internal string Name(Guid instanceId) => _names.GetValueOrDefault(instanceId) ??
        (Find(instanceId) is { } item ? _strategies.LoadAll().FirstOrDefault(s => s.Id == item.StrategyId)?.Name : null) ?? "Stratégie";

    /// <summary>Why an instance cannot run (diagnostic of its strategy, missing chart data…), or null.</summary>
    internal string? Problem(Guid instanceId) => _errors.GetValueOrDefault(instanceId);

    /// <summary>Runner of an instance, or null before the first synchronisation or when it cannot run.</summary>
    internal StrategyRunner? Runner(Guid instanceId) => _sessions.GetValueOrDefault(instanceId)?.Runner;

    /// <summary>Adds an instance of a saved strategy. Several instances of the same strategy may coexist.</summary>
    internal StrategyIndicatorInstance Add(Guid strategyId, StrategyIndicatorInstance? template = null)
    {
        var saved = _strategies.LoadAll().FirstOrDefault(s => s.Id == strategyId)
            ?? throw new InvalidDataException("Enregistrez d'abord la stratégie.");
        // A draft or a construction defined as a pattern is not a strategy: the pattern itself is the indicator.
        if (saved.Kind != StrategyConstructionKind.Strategy)
            throw new InvalidDataException("Définissez d'abord la construction comme stratégie.");
        var item = new StrategyIndicatorInstance(Guid.NewGuid(), strategyId, template?.Visible ?? true, template?.MaxOccurrences);
        _all.Add(item);
        Save();
        return item;
    }

    internal void Remove(Guid instanceId)
    {
        _all.RemoveAll(i => i.InstanceId == instanceId);
        _sessions.Remove(instanceId);
        _errors.Remove(instanceId);
        _names.Remove(instanceId);
        Save();
    }

    internal void Configure(Guid instanceId, bool visible, int? maxOccurrences)
    {
        if (maxOccurrences is <= 0) throw new InvalidDataException("Le nombre d'occurrences affichées doit être strictement positif.");
        int index = _all.FindIndex(i => i.InstanceId == instanceId);
        if (index < 0) return;
        _all[index] = _all[index] with { Visible = visible, MaxOccurrences = maxOccurrences };
        Save();
    }

    /// <summary>Forgets every execution: the next synchronisation starts again (new dataset, timeframe or definition).</summary>
    internal void Reset()
    {
        _sessions.Clear();
        _errors.Clear();
    }

    /// <summary>
    /// Follows the Replay: each instance appends the bars closed since its last call or rewinds to them.
    /// Returns whether anything changed. A strategy that cannot run is reported, never repaired.
    /// </summary>
    internal bool Sync(StrategyReplayInput? input)
    {
        if (input == null || _all.Count == 0) return false;
        bool changed = false;
        Dictionary<Guid, StrategyDocument>? strategies = null;
        (Dictionary<Guid, PatternDocument> Patterns, PatternPresetLibrary Presets)? dependencies = null;
        foreach (var item in _all)
        {
            if (_sessions.TryGetValue(item.InstanceId, out var session))
            {
                changed |= session.Sync(input.Closed);
                continue;
            }
            if (_errors.ContainsKey(item.InstanceId)) continue;
            strategies ??= _strategies.LoadAll().ToDictionary(s => s.Id);
            dependencies ??= StrategyDependencies.Load(_patterns);
            if (!strategies.TryGetValue(item.StrategyId, out var strategy))
            {
                _errors[item.InstanceId] = "Stratégie supprimée.";
                continue;
            }
            _names[item.InstanceId] = strategy.Name;
            var (patterns, presets) = dependencies.Value;
            if (strategy.Diagnose(patterns, presets).FirstOrDefault() is { } problem)
            {
                _errors[item.InstanceId] = problem.Message;
                changed = true;
                continue;
            }
            try
            {
                _sessions[item.InstanceId] = StrategyReplaySession.Scan((duration, from) => new StrategyRunner(strategy, patterns,
                    presets, FuturesInstrument.Nq, duration, input.ChartTimeframeSeconds) { EvaluateFromNanoseconds = from }, input,
                    HistoryBars);
                changed = true;
            }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException or ArgumentException)
            {
                _errors[item.InstanceId] = error.Message;
                changed = true;
            }
        }
        if (changed) Changed?.Invoke();
        return changed;
    }

    /// <summary>
    /// Attempts drawn for an instance: the last <see cref="StrategyIndicatorInstance.MaxOccurrences"/> attempts
    /// among those accepted by the marker filter, each with all its markers and its position (§143). The
    /// attempts, their states and their results are never changed (§144).
    /// </summary>
    internal static IReadOnlyList<StrategyAttempt> Displayed(IReadOnlyList<StrategyAttempt> attempts, StrategyMarkerFilter filter,
        int? maxOccurrences)
    {
        var eligible = attempts.Where(a => (StrategyMarkerFilterOf(a) & filter) != 0).ToList();
        return maxOccurrences is int limit && eligible.Count > limit ? eligible.GetRange(eligible.Count - limit, limit) : eligible;
    }

    internal static StrategyMarkerFilter StrategyMarkerFilterOf(StrategyAttempt attempt) => attempt.Outcome switch
    {
        StrategyAttemptOutcome.Active => StrategyMarkerFilter.InProgress,
        StrategyAttemptOutcome.Invalidated or StrategyAttemptOutcome.Expired => StrategyMarkerFilter.Invalid,
        StrategyAttemptOutcome.Completed => StrategyMarkerFilter.Completed,
        StrategyAttemptOutcome.TakeProfit => StrategyMarkerFilter.TakeProfit,
        StrategyAttemptOutcome.StopLoss => StrategyMarkerFilter.StopLoss,
        _ => StrategyMarkerFilter.Other
    };

    /// <summary>A saved strategy changed or was deleted: its instances start again on the next synchronisation.</summary>
    internal void DefinitionsChanged()
    {
        var known = _strategies.LoadAll().Select(s => s.Id).ToHashSet();
        if (_all.RemoveAll(i => !known.Contains(i.StrategyId)) > 0) Save();
        Reset();
        Changed?.Invoke();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_all));
            File.Move(temporary, _path, true);
            Error = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Error = $"Configuration non enregistrée · {error.Message}";
        }
        Changed?.Invoke();
    }
}

/// <summary>Saved patterns and the presets they offer to strategies, loaded once for the Strategy Builder and the chart.</summary>
internal static class StrategyDependencies
{
    /// <summary>
    /// Every readable saved pattern (unreadable ones are counted in <paramref name="invalid"/>) and the union of
    /// their presets; presets in conflict are left out (<paramref name="clashes"/>).
    /// </summary>
    internal static (Dictionary<Guid, PatternDocument> Patterns, PatternPresetLibrary Presets) Load(PatternDefinitionStore store,
        out int invalid, out int clashes, Dictionary<Guid, DateTimeOffset>? versions = null)
    {
        var patterns = new Dictionary<Guid, PatternDocument>();
        invalid = 0;
        foreach (var entry in store.LoadAll())
        {
            try
            {
                patterns[entry.Id] = PatternDocument.Load(entry);
                if (versions != null) versions[entry.Id] = entry.UpdatedAtUtc;
            }
            catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error)) { invalid++; }
        }
        var presets = PatternPresetLibrary.Union(patterns.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => p.Presets.AsEnumerable()), out clashes);
        return (patterns, presets);
    }

    internal static (Dictionary<Guid, PatternDocument> Patterns, PatternPresetLibrary Presets) Load(PatternDefinitionStore store) =>
        Load(store, out _, out _);
}
