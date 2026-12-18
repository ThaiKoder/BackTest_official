using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BacktestApp.Strategy;

/// <summary>
/// Change of one candle computed by the automatic alignment of the scenario, expressed with the Deltas of the
/// geometry solver in price units: <see cref="DeltaY"/> translates the candle, <see cref="DeltaBody"/> changes the
/// body length (its base stays), <see cref="DeltaUpperWick"/> and <see cref="DeltaLowerWick"/> change each wick.
/// It is recomputed from the definition at every build and never saved: the manual retouches of the former
/// preview were removed (refonte §21).
/// </summary>
internal sealed record StrategyCandleEdit(int BarsAgo, decimal DeltaY = 0, decimal DeltaBody = 0,
    decimal DeltaUpperWick = 0, decimal DeltaLowerWick = 0)
{
    internal bool IsEmpty => DeltaY == 0 && DeltaBody == 0 && DeltaUpperWick == 0 && DeltaLowerWick == 0;
}

/// <summary>
/// What the automatic alignment did to a step to illustrate its comparisons: a translation of all its candles and
/// targeted Deltas. Never saved; shown by « ⇅ » in the step header.
/// </summary>
internal sealed record StrategyStepAdjustment(Guid StepId, decimal ShiftY = 0, ImmutableArray<StrategyCandleEdit> Candles = default)
{
    internal ImmutableArray<StrategyCandleEdit> Edits => Candles.IsDefault ? [] : Candles;

    internal StrategyCandleEdit Edit(int barsAgo) => Edits.FirstOrDefault(e => e.BarsAgo == barsAgo) ?? new(barsAgo);

    internal StrategyStepAdjustment WithEdit(StrategyCandleEdit edit) => this with
    {
        Candles = Edits.RemoveAll(e => e.BarsAgo == edit.BarsAgo) is var rest && edit.IsEmpty ? rest : rest.Add(edit)
    };

    internal bool IsDefault => ShiftY == 0 && Edits.IsEmpty;
}

/// <summary>
/// Graphic placement of one step on the scenario chart. <see cref="StartNanoseconds"/> is the illustrative open
/// time of its oldest candle (null: placed automatically after the previous step); <see cref="ShiftY"/> translates
/// every candle of the step, as dragging its header does. Neither value is a trading condition. Layouts saved by
/// the former preview also held per-candle retouches, a lock and illustrative candles: those properties are no
/// longer read and are dropped at the next save (refonte §21, migration without loss of any business data).
/// </summary>
internal sealed record StrategyStepLayout(Guid StepId, long? StartNanoseconds = null, decimal ShiftY = 0)
{
    internal bool IsDefault => StartNanoseconds == null && ShiftY == 0;
}

/// <summary>How the time axis of the scenario chart is drawn. Business timestamps never change.</summary>
internal enum StrategyTimeAxisMode
{
    /// <summary>Widths are proportional to durations: an M15 candle is fifteen times wider than an M1 candle.</summary>
    Proportional,
    /// <summary>Every candle takes one slot and waiting periods shrink to a single slot.</summary>
    Compressed
}

/// <summary>
/// Which comparisons the chart draws: all, those of the selected step, none, or those reading the selected
/// candle. A filter only hides drawings, never conditions.
/// </summary>
internal enum StrategyComparisonFilter { All, SelectedStep, None, SelectedCandle }

/// <summary>
/// Display preferences of the scenario chart, saved with the layout. <see cref="ManualOnly"/> turns off the
/// automatic alignment of the steps on their inter-step comparisons; <see cref="Grid"/> hides the
/// decorative price grid (axes and data stay).
/// </summary>
internal sealed record StrategyScenarioView(StrategyTimeAxisMode TimeAxis = StrategyTimeAxisMode.Proportional,
    bool Detailed = true, decimal PriceOffset = 0, StrategyComparisonFilter Comparisons = StrategyComparisonFilter.All,
    bool ManualOnly = false, bool Grid = true);

/// <summary>
/// Graphic layout of a strategy, kept apart from <see cref="StrategyDocument"/>: it is saved in its own
/// file, it is never read by the engine and it does not take part in the fingerprint of results.
/// Steps are identified by their stable identifier, never by their displayed number.
/// </summary>
internal sealed record StrategyScenarioLayout(Guid StrategyId, ImmutableArray<StrategyStepLayout> Steps = default,
    StrategyScenarioView? View = null)
{
    internal static StrategyScenarioLayout For(Guid strategyId) => new(strategyId, [], new());

    internal ImmutableArray<StrategyStepLayout> StepLayouts => Steps.IsDefault ? [] : Steps;

    internal StrategyScenarioView Display => View ?? new();

    internal StrategyStepLayout Step(Guid stepId) => StepLayouts.FirstOrDefault(s => s.StepId == stepId) ?? new(stepId);

    internal StrategyScenarioLayout With(StrategyStepLayout step) => this with
    {
        Steps = StepLayouts.RemoveAll(s => s.StepId == step.StepId) is var rest && step.IsDefault ? rest : rest.Add(step)
    };

    internal StrategyScenarioLayout Without(Guid stepId) => this with { Steps = StepLayouts.RemoveAll(s => s.StepId == stepId) };

    /// <summary>Copy for a duplicated strategy or step: layouts follow the new identifiers.</summary>
    internal StrategyScenarioLayout Remap(Guid strategyId, IReadOnlyDictionary<Guid, Guid> steps) => new(strategyId,
        StepLayouts.Where(s => steps.ContainsKey(s.StepId)).Select(s => s with { StepId = steps[s.StepId] }).ToImmutableArray(), View);

    /// <summary>Same layout without uninitialised arrays (records created with their default values), ready to serialise.</summary>
    internal StrategyScenarioLayout Normalized() => this with { Steps = StepLayouts, View = Display };

    /// <summary>Layout restricted to the steps that still exist (presentation of deleted steps is dropped).</summary>
    internal StrategyScenarioLayout Prune(StrategyDocument strategy) => this with
    {
        Steps = StepLayouts.Where(s => strategy.IndexOf(s.StepId) >= 0).ToImmutableArray()
    };
}

/// <summary>
/// Saves scenario layouts next to the strategy library, in their own file, with the conventions of
/// <see cref="StrategyDefinitionStore"/> (schema version, enums by name, atomic replacement). A
/// strategy without layout gets one generated from its configuration; an unreadable layout file never
/// prevents the strategies from loading.
/// </summary>
internal sealed class StrategyScenarioLayoutStore
{
    private const int SchemaVersion = 1;

    private sealed class Library
    {
        public required int SchemaVersion { get; init; }
        public required List<StrategyScenarioLayout> Layouts { get; init; }
    }

    internal string FilePath { get; }

    internal StrategyScenarioLayoutStore(string strategyFilePath) =>
        FilePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(strategyFilePath))!, "strategy-layouts.json");

    private List<StrategyScenarioLayout> Read()
    {
        if (!File.Exists(FilePath)) return [];
        var library = JsonSerializer.Deserialize<Library>(File.ReadAllText(FilePath), StrategyDefinitionStore.Options);
        if (library?.SchemaVersion != SchemaVersion || library.Layouts == null || library.Layouts.Any(l => l == null || l.StrategyId == Guid.Empty))
            throw new InvalidDataException("Fichier de disposition des scénarios invalide ou incompatible.");
        return library.Layouts;
    }

    /// <summary>The saved layout of a strategy, or an empty one (automatic placement).</summary>
    internal StrategyScenarioLayout Load(Guid strategyId)
    {
        try { return Read().FirstOrDefault(l => l.StrategyId == strategyId) ?? StrategyScenarioLayout.For(strategyId); }
        catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error)) { return StrategyScenarioLayout.For(strategyId); }
    }

    internal void Save(StrategyScenarioLayout layout)
    {
        var layouts = Read();
        layouts.RemoveAll(l => l.StrategyId == layout.StrategyId);
        layouts.Add(layout);
        Write(layouts);
    }

    internal void Delete(Guid strategyId)
    {
        if (!File.Exists(FilePath)) return;
        var layouts = Read();
        if (layouts.RemoveAll(l => l.StrategyId == strategyId) > 0) Write(layouts);
    }

    private void Write(List<StrategyScenarioLayout> layouts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Library
                {
                    SchemaVersion = SchemaVersion, Layouts = layouts.Select(l => l.Normalized()).ToList()
                },
                StrategyDefinitionStore.Options));
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
