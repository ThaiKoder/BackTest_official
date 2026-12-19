using BacktestApp.Controls;
using BacktestApp.Timeframes;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

namespace BacktestApp.Strategy;

/// <summary>How long an active step may wait before the attempt expires (measured in simulated time).</summary>
internal enum StrategyTimeoutKind
{
    Unlimited,
    /// <summary>A number of closed bars after the activation of the step.</summary>
    Bars,
    /// <summary>A duration of simulated time after the activation of the step.</summary>
    Duration,
    /// <summary>A fixed UTC instant.</summary>
    Until
}

/// <summary>Maximum wait of a step. <see cref="Value"/> is a bar count, a duration in ns or a UTC instant in ns.</summary>
internal sealed record StrategyTimeout(StrategyTimeoutKind Kind = StrategyTimeoutKind.Unlimited, long Value = 0)
{
    internal static readonly StrategyTimeout Unlimited = new();

    internal string? Problem() => Kind switch
    {
        StrategyTimeoutKind.Unlimited => null,
        StrategyTimeoutKind.Bars or StrategyTimeoutKind.Duration when Value <= 0 => "Le délai doit être strictement positif.",
        StrategyTimeoutKind.Until when Value < 0 => "Date limite antérieure à 1970.",
        StrategyTimeoutKind.Bars or StrategyTimeoutKind.Duration or StrategyTimeoutKind.Until => null,
        _ => "Type de délai inconnu."
    };

    internal string Describe() => Kind switch
    {
        StrategyTimeoutKind.Bars => $"{Value} bougie(s)",
        StrategyTimeoutKind.Duration => StrategyTime.FormatDuration(Value),
        StrategyTimeoutKind.Until => $"jusqu'au {StrategyTime.FormatUtc(Value)}",
        _ => "illimité"
    };
}

/// <summary>Which outcome wins when the validation and the invalidation of a step are true at the same instant.</summary>
internal enum StrategyConflictPolicy
{
    /// <summary>V1 default: the attempt is invalidated.</summary>
    InvalidationFirst,
    ValidationFirst
}

/// <summary>
/// One step of the ordered sequence. A step that names a pattern is validated by a
/// detection of that pattern (an event confirmed at the close) for which
/// <see cref="Validation"/> also holds, and retains the occurrence for the following
/// steps. A step without pattern is validated by <see cref="Validation"/> alone, read
/// as an event (it becomes true) or as a state (it is true). <see cref="Invalidation"/>
/// ends the attempt; an empty condition never does. A persistent step requires its
/// validation to stay true until the position is executed.
/// <para>
/// <see cref="Timeframe"/> is the timeframe (seconds) in which the step is evaluated:
/// its N, its opening and close instants and its delay in bars. Null means the chart's
/// timeframe, resolved once when an execution starts and then frozen (strategies saved
/// before multi-timeframe support). <see cref="PatternTimeframe"/> is the timeframe in
/// which the trigger pattern is detected; null inherits the step's.
/// </para>
/// </summary>
internal sealed record StrategyStep(
    Guid Id,
    string Name,
    string Description,
    Guid? PatternId,
    StrategyEvaluationMode Mode,
    StrategySignalKind Signal,
    StrategyCondition Validation,
    StrategyCondition Invalidation,
    StrategyTimeout Timeout,
    bool Persistent = false,
    StrategyConflictPolicy Conflict = StrategyConflictPolicy.InvalidationFirst,
    // Not written when unset: strategies without timeframe keep their file content and fingerprint.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Timeframe = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PatternTimeframe = null)
{
    internal static StrategyStep New(string name) => new(Guid.NewGuid(), name, "", null,
        StrategyEvaluationMode.OnBarClose, StrategySignalKind.State, StrategyCondition.None(),
        StrategyCondition.None(), StrategyTimeout.Unlimited);

    internal StrategyStepInfo Info => new(Id, Name, PatternId);
}

internal enum StrategyDirection { Long, Short }

internal enum StrategyEntryKind
{
    /// <summary>Market order at the open of the bar that follows the last validation.</summary>
    MarketNextOpen,
    /// <summary>Limit order at <see cref="StrategyPositionPlan.EntryPrice"/>, computed at the last validation.</summary>
    Limit
}

/// <summary>
/// How a position is built once every step is validated. Prices are strategy
/// expressions evaluated at the last validation (references to the steps and their
/// occurrences included). Without a take profit expression, the take profit is
/// placed at <see cref="RiskReward"/> times the risk from the actual entry price.
/// Prices are aligned on the instrument's tick grid.
/// </summary>
internal sealed record StrategyPositionPlan(
    StrategyDirection Direction,
    StrategyEntryKind Entry,
    StrategyTerm? EntryPrice,
    StrategyTerm StopLoss,
    StrategyTerm? TakeProfit,
    decimal? RiskReward = null,
    int Quantity = 1,
    decimal? MinimumRiskReward = null,
    int? LimitExpiryBars = null)
{
    internal IEnumerable<StrategyTerm> Terms() =>
        new[] { EntryPrice, StopLoss, TakeProfit }.OfType<StrategyTerm>();
}

/// <summary>Which attempts the chart and the journal show, by result (display setting saved with the strategy).</summary>
[Flags]
internal enum StrategyMarkerFilter
{
    None = 0,
    InProgress = 1,
    Invalid = 2,
    Completed = 4,
    TakeProfit = 8,
    StopLoss = 16,
    Other = 32,
    All = InProgress | Invalid | Completed | TakeProfit | StopLoss | Other
}

/// <summary>A problem that prevents a strategy from being executed, attached to a step when it concerns one.</summary>
internal sealed record StrategyDiagnostic(Guid? StepId, string Message);

/// <summary>What a construction of the Strategy Builder is meant to be (§14–17).</summary>
internal enum StrategyConstructionKind
{
    /// <summary>Not classified yet: it can still become a pattern or a strategy without starting again.</summary>
    Draft,
    /// <summary>A standalone pattern: one group of candles published in the pattern library.</summary>
    Pattern,
    /// <summary>A strategy (the meaning of every document saved before the construction kinds).</summary>
    Strategy
}

/// <summary>
/// A pattern owned by a strategy (§120, decision Q1): the same <see cref="PatternDocument"/> as a pattern of the
/// library (candles with their directions, conditions with ≈, presets, rectangles and lines), stored inside the
/// strategy in the library's own format and never published unless asked. A step uses it through
/// <see cref="StrategyStep.PatternId"/> exactly like a saved pattern, so detection, references and the scenario
/// chart are the same; the library and the other strategies never see it.
/// </summary>
internal sealed record StrategyLocalPattern(Guid Id, string Name, string Json)
{
    /// <summary>The library pattern it was opened from, updated when the construction is saved; null for an independent one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StrategyPatternOrigin? Origin { get; init; }

    /// <summary>Whether the content changed since it was opened from, or saved to, the library.</summary>
    internal bool IsChanged => Origin != null && Origin.Content != StrategyPatternOrigin.Hash(Json);

    internal static StrategyLocalPattern From(PatternDocument pattern) => new(pattern.Sequence.Id, pattern.Name, pattern.ToJson());

    internal PatternDocument Document() =>
        PatternDocument.Load(new SavedPatternDefinition(Id, Name, "", Json, DateTimeOffset.UnixEpoch));
}

/// <summary>Library pattern a local one was opened from: its identifier, its version then, and a hash of the local content.</summary>
internal sealed record StrategyPatternOrigin(Guid Id, DateTimeOffset Version, string Content)
{
    internal static string Hash(string json) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)));
}

/// <summary>
/// A named strategy: an ordered list of steps, each referring only to saved or local patterns
/// and to the steps placed before it. Every edit returns a new document; identifiers
/// stay stable so that references and journals survive renames and moves.
/// <para>
/// <see cref="LocalPatterns"/>, <see cref="Construction"/> and <see cref="Workspace"/> are not written when unset, so
/// strategies saved before them keep their file content and the fingerprint of their results.
/// </para>
/// <para>
/// <see cref="Workspace"/> holds the free part of a construction (refonte §6–7): candle objects no step uses yet and
/// the groups. The engine never reads it and it does not take part in the fingerprint of results.
/// </para>
/// </summary>
internal sealed record StrategyDocument(Guid Id, string Name, string Description, ImmutableArray<StrategyStep> Steps,
    StrategyPositionPlan? Position = null,
    StrategyMarkerFilter Markers = StrategyMarkerFilter.All,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<StrategyLocalPattern> LocalPatterns = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StrategyConstructionKind? Construction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StrategyWorkspace? Workspace = null)
{
    internal static StrategyDocument New(string name) => new(Guid.NewGuid(), name, "", []);

    /// <summary>The workspace, empty when none was saved.</summary>
    internal StrategyWorkspace Space => Workspace ?? StrategyWorkspace.Empty;

    /// <summary>Whether <paramref name="element"/> still exists in this construction.</summary>
    internal bool Contains(StrategyElementRef element) => element.Kind switch
    {
        StrategyElementKind.Candles => IsLocalPattern(element.Id) &&
            (Space.ObjectList.Contains(element.Id) || Steps.Any(s => s.PatternId == element.Id)),
        StrategyElementKind.Step => IndexOf(element.Id) >= 0,
        StrategyElementKind.Comparison => element.Owner is Guid owner && Steps.FirstOrDefault(s => s.Id == owner) is { } step &&
            step.Validation.Nodes().Concat(step.Invalidation.Nodes()).Any(n => n.Id == element.Id && n.Comparison != null),
        StrategyElementKind.Position => Position != null,
        StrategyElementKind.Group => Space.Group(element.Id) != null,
        StrategyElementKind.Candle or StrategyElementKind.Drawing => element.Owner is Guid ownerId &&
            (Space.ObjectList.Contains(ownerId) || IndexOf(ownerId) >= 0 || IsLocalPattern(ownerId)),
        _ => false
    };

    /// <summary>Kind of the construction: documents saved before construction kinds are strategies.</summary>
    internal StrategyConstructionKind Kind => Construction ?? StrategyConstructionKind.Strategy;

    internal ImmutableArray<StrategyLocalPattern> Locals => LocalPatterns.IsDefault ? [] : LocalPatterns;

    /// <summary>Adds or replaces a local pattern (same identifier).</summary>
    internal StrategyDocument WithLocalPattern(PatternDocument pattern)
    {
        var local = StrategyLocalPattern.From(pattern);
        local = local with { Origin = Locals.FirstOrDefault(p => p.Id == local.Id)?.Origin };
        var list = Locals.RemoveAll(p => p.Id == local.Id).Add(local);
        return this with { LocalPatterns = list };
    }

    /// <summary>Links a local pattern, with its present content, to the library pattern it was opened from or saved to.</summary>
    internal StrategyDocument WithOrigin(Guid localId, Guid libraryId, DateTimeOffset version) => this with
    {
        LocalPatterns = Locals.Select(l => l.Id == localId
            ? l with { Origin = new(libraryId, version, StrategyPatternOrigin.Hash(l.Json)) } : l).ToImmutableArray()
    };

    /// <summary>Removes the local patterns no step, no reference and no free object uses any more (never one still used).</summary>
    internal StrategyDocument WithoutUnusedLocalPatterns()
    {
        var used = PatternIds().Concat(Space.ObjectList).ToHashSet();
        var kept = Locals.Where(p => used.Contains(p.Id)).ToImmutableArray();
        return kept.Length == Locals.Length ? this : this with { LocalPatterns = kept.IsEmpty ? default : kept };
    }

    internal bool IsLocalPattern(Guid id) => Locals.Any(p => p.Id == id);

    /// <summary>
    /// The saved patterns completed by the local ones (a local pattern is found by its identifier like a saved
    /// one). A local pattern that cannot be read is left out and reported in <paramref name="problems"/>.
    /// </summary>
    internal IReadOnlyDictionary<Guid, PatternDocument> WithLocalPatterns(IReadOnlyDictionary<Guid, PatternDocument> patterns,
        List<StrategyDiagnostic>? problems = null)
    {
        if (Locals.IsEmpty) return patterns;
        var merged = new Dictionary<Guid, PatternDocument>(patterns);
        foreach (var local in Locals)
        {
            try { merged[local.Id] = local.Document(); }
            catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error))
            {
                problems?.Add(new(null, $"Pattern local « {local.Name} » illisible : {error.Message}"));
            }
        }
        return merged;
    }

    internal int IndexOf(Guid stepId)
    {
        for (int i = 0; i < Steps.Length; i++)
            if (Steps[i].Id == stepId) return i;
        return -1;
    }

    internal StrategyDocument AddStep(StrategyStep step) => this with { Steps = Steps.Add(step) };

    internal StrategyDocument ReplaceStep(StrategyStep step)
    {
        int index = IndexOf(step.Id);
        if (index < 0) throw new InvalidOperationException("Étape introuvable.");
        return this with { Steps = Steps.SetItem(index, step) };
    }

    /// <summary>Removes a step. References to it are kept and reported by <see cref="Diagnose"/>, never rewritten.</summary>
    internal StrategyDocument RemoveStep(Guid stepId) => this with { Steps = Steps.RemoveAll(step => step.Id == stepId) };

    /// <summary>
    /// Inserts an independent copy of a step right after it, with a new identifier. Its conditions keep
    /// their references to earlier steps (still valid: they precede the copy); nothing refers to the copy.
    /// </summary>
    internal StrategyDocument DuplicateStep(Guid stepId, out StrategyStep copy)
    {
        int index = IndexOf(stepId);
        if (index < 0) throw new InvalidOperationException("Étape introuvable.");
        var original = Steps[index];
        StrategyCondition Fresh(StrategyCondition node) => node with
        {
            Id = Guid.NewGuid(), Children = node.Children.Select(Fresh).ToImmutableArray()
        };
        copy = original with
        {
            Id = Guid.NewGuid(), Name = original.Name + " (copie)",
            Validation = Fresh(original.Validation), Invalidation = Fresh(original.Invalidation)
        };
        return this with { Steps = Steps.Insert(index + 1, copy) };
    }

    internal StrategyDocument MoveStep(Guid stepId, int newIndex)
    {
        int index = IndexOf(stepId);
        if (index < 0) throw new InvalidOperationException("Étape introuvable.");
        newIndex = Math.Clamp(newIndex, 0, Steps.Length - 1);
        var step = Steps[index];
        return this with { Steps = Steps.RemoveAt(index).Insert(newIndex, step) };
    }

    /// <summary>Steps whose conditions refer to <paramref name="stepId"/>.</summary>
    /// <summary>Whether the position plan refers to <paramref name="stepId"/>.</summary>
    internal bool PositionRefers(Guid stepId) => Position?.Terms().SelectMany(t => t.Nodes())
        .Any(t => t.Occurrence is { Selector: StrategyOccurrenceSelector.Step } r && r.StepId == stepId) == true;

    internal IEnumerable<StrategyStep> StepsReferring(Guid stepId)
    {
        var timed = TimingLinks().Where(l => l.ReferenceStepId == stepId).Select(l => l.StepId).ToHashSet();
        return Steps.Where(step => timed.Contains(step.Id) ||
            Terms(step).Any(term => term.Occurrence is { Selector: StrategyOccurrenceSelector.Step } reference &&
                reference.StepId == stepId));
    }

    /// <summary>
    /// Steps whose local pattern constrains a candle relatively to a candle of another step (a saved pattern never
    /// depends on a candle outside it). A pattern without temporal constraint is not even read.
    /// </summary>
    internal IEnumerable<(Guid StepId, Guid ReferenceStepId)> TimingLinks()
    {
        if (!Locals.Any(l => l.Json.Contains("\"relation\"", StringComparison.Ordinal))) return [];
        var patterns = WithLocalPatterns(new Dictionary<Guid, PatternDocument>());
        var links = new List<(Guid, Guid)>();
        for (int i = 0; i < Steps.Length; i++)
            if (Steps[i].PatternId is Guid id && patterns.TryGetValue(id, out var pattern))
                foreach (var candle in CandleTimingRules.External(pattern.Sequence))
                    if (TimingReference(patterns, i, candle.Timing!.Relation!.CandleId) is { } found) links.Add((Steps[i].Id, found.Step.Id));
        return links.Distinct();
    }

    /// <summary>The closest step before <paramref name="stepIndex"/> whose pattern holds the candle, with its position; null when none does.</summary>
    internal (StrategyStep Step, int BarsAgo)? TimingReference(IReadOnlyDictionary<Guid, PatternDocument> patterns, int stepIndex, Guid candleId)
    {
        for (int i = stepIndex - 1; i >= 0; i--)
            if (Steps[i].PatternId is Guid id && patterns.TryGetValue(id, out var pattern) &&
                pattern.Sequence.Candles.FirstOrDefault(c => c.Id == candleId) is { } candle) return (Steps[i], candle.BarsAgo);
        return null;
    }

    /// <summary>Patterns used by the strategy, as triggers or as references.</summary>
    internal IEnumerable<Guid> PatternIds() => Steps.Select(step => step.PatternId).OfType<Guid>()
        .Concat(Steps.SelectMany(Terms).Concat(Position?.Terms().SelectMany(t => t.Nodes()) ?? [])
            .Select(term => term.Occurrence?.PatternId).OfType<Guid>())
        .Where(id => id != Guid.Empty).Distinct();

    internal bool ReferencesDrawing(Guid id) =>
        Steps.SelectMany(Terms).Concat(Position?.Terms().SelectMany(t => t.Nodes()) ?? []).Any(t => t.DrawingId == id);

    private static IEnumerable<StrategyTerm> Terms(StrategyStep step) =>
        step.Validation.Comparisons().Concat(step.Invalidation.Comparisons())
            .SelectMany(comparison => comparison.Left.Nodes().Concat(comparison.Right.Nodes()));

    /// <summary>
    /// Independent copy with new identifiers for the strategy and its steps; references
    /// between steps follow the new identifiers.
    /// </summary>
    internal StrategyDocument Duplicate(string name)
    {
        var ids = Steps.ToDictionary(step => step.Id, _ => Guid.NewGuid());
        StrategyTerm Remap(StrategyTerm term) => term.MapReferences(reference =>
            reference.Selector == StrategyOccurrenceSelector.Step && ids.TryGetValue(reference.StepId, out var id)
                ? reference with { StepId = id } : reference);
        return this with
        {
            Id = Guid.NewGuid(), Name = name,
            Position = Position is { } plan ? plan with
            {
                EntryPrice = plan.EntryPrice is { } entry ? Remap(entry) : null,
                StopLoss = Remap(plan.StopLoss),
                TakeProfit = plan.TakeProfit is { } target ? Remap(target) : null
            } : null,
            Steps = Steps.Select(step => step with
            {
                Id = ids[step.Id], Validation = step.Validation.Map(Remap), Invalidation = step.Invalidation.Map(Remap)
            }).ToImmutableArray(),
            // Groups of the workspace follow the new step identifiers.
            Workspace = Workspace is { } space ? space with
            {
                Groups = space.GroupList.Select(g => g with
                {
                    Id = Guid.NewGuid(),
                    Members = g.Members.Select(m => m.Kind == StrategyElementKind.Step && ids.TryGetValue(m.Id, out var id) ? m with { Id = id } : m)
                        .ToImmutableArray()
                }).ToImmutableArray()
            } : null
        };
    }

    /// <summary>
    /// Every problem that prevents execution: missing names, missing or invalid
    /// patterns, drawings and steps, type errors, data unavailable in the chosen mode,
    /// references to a later or deleted step and invalid delays. Nothing is repaired.
    /// With <paramref name="timeframes"/> (the base and chart timeframes of an execution),
    /// every timeframe chosen by a step, a pattern or a source must exist in the dataset:
    /// an unavailable timeframe is reported, never replaced by another one.
    /// </summary>
    internal IReadOnlyList<StrategyDiagnostic> Diagnose(IReadOnlyDictionary<Guid, PatternDocument> patterns,
        PatternPresetLibrary presets, StrategyTimeframes? timeframes = null)
    {
        var problems = new List<StrategyDiagnostic>();
        patterns = WithLocalPatterns(patterns, problems);
        if (Locals.Select(p => p.Id).Distinct().Count() != Locals.Length)
            problems.Add(new(null, "Identifiants de patterns locaux dupliqués."));
        if (string.IsNullOrWhiteSpace(Name)) problems.Add(new(null, "Nommez la stratégie."));
        if (Steps.IsEmpty) problems.Add(new(null, "Ajoutez au moins une étape."));
        if (Steps.Select(step => step.Id).Distinct().Count() != Steps.Length)
            problems.Add(new(null, "Identifiants d'étapes dupliqués."));
        var earlier = new List<StrategyStepInfo>();
        foreach (var step in Steps)
        {
            void Report(string message) => problems.Add(new(step.Id, message));
            if (string.IsNullOrWhiteSpace(step.Name)) Report("Nommez l'étape.");
            if (!Enum.IsDefined(step.Mode) || !Enum.IsDefined(step.Signal) || !Enum.IsDefined(step.Conflict))
                Report("Paramètre d'étape inconnu.");
            if (step.PatternId is Guid patternId)
            {
                if (!patterns.ContainsKey(patternId))
                    Report("Pattern déclencheur introuvable : il a été supprimé ou n'est plus valide.");
                else
                    foreach (var candle in CandleTimingRules.External(patterns[patternId].Sequence))
                        if (TimingReference(patterns, IndexOf(step.Id), candle.Timing!.Relation!.CandleId) == null)
                            Report($"Contrainte temporelle de {candle.ReferenceLabel} : la bougie de référence est supprimée ou " +
                                "n'appartient pas à une étape précédente.");
                if (step.Mode != StrategyEvaluationMode.OnBarClose)
                    Report("Un pattern est confirmé à la clôture : choisissez le mode « clôture ».");
                if (step.Signal != StrategySignalKind.Event)
                    Report("Une détection de pattern est un événement.");
            }
            else if (step.Validation.IsEmpty)
                Report("Ajoutez une condition de validation ou un pattern déclencheur.");
            if (step.Persistent && step.Validation.IsEmpty)
                Report("Une étape persistante doit avoir une condition de validation à maintenir.");
            if (step.Timeout.Problem() is string timeout) Report(timeout);
            if (step.Timeframe is <= 0 || step.PatternTimeframe is <= 0) Report("Timeframe invalide.");
            if (step.PatternTimeframe != null && step.PatternId == null)
                Report("Un timeframe de pattern suppose un pattern déclencheur.");
            int? stepTimeframe = step.Timeframe is > 0 ? step.Timeframe : timeframes?.ChartSeconds;
            if (timeframes != null)
            {
                if (step.Timeframe is null or > 0)
                    Availability(timeframes, timeframes.Step(step), "Timeframe de l'étape", Report);
                if (step.PatternId != null && step.PatternTimeframe is > 0)
                    Availability(timeframes, timeframes.Pattern(step), "Timeframe du pattern", Report);
                foreach (int seconds in SourceTimeframes(Terms(step))) Availability(timeframes, seconds, "Timeframe de source", Report);
            }
            var scope = new StrategyReferenceScope(patterns, earlier.ToArray());
            Check(step.Validation, "Validation");
            Check(step.Invalidation, "Invalidation");
            earlier.Add(step.Info);

            void Check(StrategyCondition condition, string part)
            {
                foreach (var node in condition.Nodes())
                {
                    if (node.Comparison is not { } comparison) continue;
                    try { StrategyExpressionEvaluator.Check(comparison, presets, step.Mode, scope, stepTimeframe); }
                    catch (Exception error) when (error is InvalidOperationException or ArgumentException or KeyNotFoundException)
                    {
                        Report($"{part} · {error.Message}");
                    }
                }
            }
        }
        if (Position is { } plan)
        {
            DiagnosePosition(plan, patterns, presets, earlier, problems);
            if (timeframes != null)
                foreach (int seconds in SourceTimeframes(plan.Terms().SelectMany(t => t.Nodes())))
                    Availability(timeframes, seconds, "Position · Timeframe de source", message => problems.Add(new(null, message)));
        }
        return problems;
    }

    /// <summary>Timeframes chosen explicitly by sources and occurrence references.</summary>
    private static IEnumerable<int> SourceTimeframes(IEnumerable<StrategyTerm> nodes) => nodes
        .SelectMany(node => new[] { node.Timeframe, node.Occurrence?.Timeframe }).OfType<int>().Where(s => s > 0).Distinct();

    private static void Availability(StrategyTimeframes timeframes, int seconds, string label, Action<string> report)
    {
        var availability = timeframes.Availability(seconds);
        if (!availability.IsAvailable) report($"{label} {TimeframeCatalog.Label(seconds)} indisponible : {availability.Reason}");
    }

    private static void DiagnosePosition(StrategyPositionPlan plan, IReadOnlyDictionary<Guid, PatternDocument> patterns,
        PatternPresetLibrary presets, IReadOnlyList<StrategyStepInfo> steps, List<StrategyDiagnostic> problems)
    {
        void Report(string message) => problems.Add(new(null, "Position · " + message));
        if (!Enum.IsDefined(plan.Direction) || !Enum.IsDefined(plan.Entry)) Report("Paramètre inconnu.");
        if (plan.Quantity <= 0) Report("La quantité doit être un entier strictement positif.");
        if (plan.Entry == StrategyEntryKind.Limit && plan.EntryPrice == null) Report("Indiquez le prix de l'ordre limite.");
        if (plan.Entry == StrategyEntryKind.MarketNextOpen && plan.EntryPrice != null)
            Report("Un ordre au marché n'a pas de prix d'entrée calculé.");
        if (plan.TakeProfit == null && plan.RiskReward is not > 0)
            Report("Indiquez un take profit ou un RR strictement positif.");
        if (plan.TakeProfit != null && plan.RiskReward != null) Report("Choisissez le take profit ou le RR, pas les deux.");
        if (plan.MinimumRiskReward is <= 0) Report("Le RR minimum doit être strictement positif.");
        if (plan.LimitExpiryBars is <= 0) Report("L'expiration de l'ordre limite doit être strictement positive.");
        if (plan.LimitExpiryBars != null && plan.Entry != StrategyEntryKind.Limit) Report("L'expiration ne concerne qu'un ordre limite.");
        var scope = new StrategyReferenceScope(patterns, steps);
        foreach (var (term, label) in new[] { (plan.EntryPrice, "Entrée"), (plan.StopLoss, "Stop loss"), (plan.TakeProfit, "Take profit") })
        {
            if (term == null) continue;
            try
            {
                var type = StrategyExpressionEvaluator.TypeOf(term, presets);
                if (type.Kind != StrategyValueKind.Number) Report($"{label} : un prix est attendu.");
                foreach (var node in term.Nodes()) StrategyExpressionEvaluator.CheckReference(node, scope);
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or KeyNotFoundException)
            {
                Report($"{label} : {error.Message}");
            }
        }
    }
}
