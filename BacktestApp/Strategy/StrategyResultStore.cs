using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BacktestApp.Strategy;

/// <summary>
/// Saved results of a run: the attempts with their references (occurrence keys and
/// ranks, without the drawings' geometry), the data range, and fingerprints of the
/// strategy and of the patterns it used, so that a later modification of a dependency
/// is reported instead of silently mixing old results with a new definition.
/// <see cref="BarDurationNanoseconds"/> is the base series' duration; the chart timeframe
/// frozen at launch and the timeframe of each step are kept for the journal (absent from
/// results saved before multi-timeframe support).
/// </summary>
internal sealed record StrategyRunResult(
    int SchemaVersion,
    Guid StrategyId,
    string StrategyFingerprint,
    IReadOnlyDictionary<Guid, DateTimeOffset> Patterns,
    DateTimeOffset RunAtUtc,
    long BarDurationNanoseconds,
    long? FirstBarNanoseconds,
    long? LastBarNanoseconds,
    int Bars,
    ImmutableArray<StrategyAttempt> Attempts,
    int? ChartTimeframeSeconds = null,
    int[]? StepTimeframes = null)
{
    internal const int CurrentSchema = 1;

    internal static string Fingerprint(StrategyDocument strategy) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(strategy with
        {
            Markers = StrategyMarkerFilter.All, Workspace = null,
            // The link to the library changes nothing to the results.
            LocalPatterns = strategy.LocalPatterns.IsDefault ? default : [.. strategy.LocalPatterns.Select(l => l with { Origin = null })]
        },
            StrategyDefinitionStore.Options))));

    /// <summary>Why these results may no longer describe <paramref name="strategy"/>, or null when they still do.</summary>
    internal string? Staleness(StrategyDocument strategy, IReadOnlyDictionary<Guid, DateTimeOffset> patterns)
    {
        if (Fingerprint(strategy) != StrategyFingerprint) return "La stratégie a été modifiée depuis ces résultats.";
        foreach (var (id, updated) in Patterns)
        {
            if (!patterns.TryGetValue(id, out var current)) return "Un pattern utilisé a été supprimé depuis ces résultats.";
            if (current != updated) return "Un pattern utilisé a été modifié depuis ces résultats.";
        }
        return null;
    }

    internal static StrategyRunResult From(StrategyRunner runner, IReadOnlyDictionary<Guid, DateTimeOffset> patterns,
        long barDurationNanoseconds, DateTimeOffset runAtUtc)
    {
        var strategy = runner.Strategy;
        var bars = runner.Bars;
        // Occurrences keep their identity and rank; drawings are not part of the saved results.
        var attempts = runner.Close().Select(a => a with
        {
            Bindings = a.Bindings.Select(b => b with { Occurrence = b.Occurrence is { } o ? o with { Objects = [] } : null })
                .ToImmutableArray()
        }).ToImmutableArray();
        return new(CurrentSchema, strategy.Id, Fingerprint(strategy),
            strategy.PatternIds().Where(patterns.ContainsKey).ToDictionary(id => id, id => patterns[id]),
            runAtUtc, barDurationNanoseconds, bars.Count == 0 ? null : bars[0].TimestampNanoseconds,
            bars.Count == 0 ? null : bars[^1].TimestampNanoseconds, bars.Count, attempts,
            runner.Timeframes.Timeframes.ChartSeconds, [.. runner.Timeframes.StepSeconds]);
    }
}

/// <summary>One results file per strategy, next to the strategies file, written atomically.</summary>
internal sealed class StrategyResultStore(string folder)
{
    private string PathOf(Guid strategyId) => Path.Combine(folder, "Results", strategyId.ToString("N") + ".json");

    internal void Save(StrategyRunResult result)
    {
        string path = PathOf(result.StrategyId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(result, StrategyDefinitionStore.Options));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal StrategyRunResult? Load(Guid strategyId)
    {
        string path = PathOf(strategyId);
        if (!File.Exists(path)) return null;
        var result = JsonSerializer.Deserialize<StrategyRunResult>(File.ReadAllText(path), StrategyDefinitionStore.Options);
        if (result == null || result.SchemaVersion != StrategyRunResult.CurrentSchema || result.StrategyId != strategyId ||
            result.Attempts.IsDefault || result.Patterns == null)
            throw new InvalidDataException("Résultats de stratégie invalides ou incompatibles.");
        return result;
    }

    /// <summary>Removes the saved results; a strategy never run (no results folder yet) has nothing to remove.</summary>
    internal void Delete(Guid strategyId)
    {
        string path = PathOf(strategyId);
        if (File.Exists(path)) File.Delete(path);
    }
}
