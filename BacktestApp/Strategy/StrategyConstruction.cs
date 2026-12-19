using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

namespace BacktestApp.Strategy;

/// <summary>
/// What an element of a construction is (refonte §8, §24). A future object adds a value here and registers its
/// <see cref="StrategyElementDescriptor"/>: selection, contextual actions, grouping and deletion read the
/// capabilities, never the concrete kind.
/// </summary>
internal enum StrategyElementKind
{
    /// <summary>A group of candles (a local pattern of the construction), free or owned by a step.</summary>
    Candles,
    /// <summary>A step of the construction.</summary>
    Step,
    /// <summary>A comparison of a step (<see cref="StrategyElementRef.Owner"/> is the step).</summary>
    Comparison,
    /// <summary>The position plan of the construction.</summary>
    Position,
    /// <summary>A group of the workspace: local pattern or local strategy.</summary>
    Group,
    /// <summary>A rectangle or line of a local pattern (<see cref="StrategyElementRef.Owner"/> is the pattern).</summary>
    Drawing,
    /// <summary>One candle, identified independently of its index in the drawn sequence.</summary>
    Candle
}

/// <summary>Stable designation of a selectable element: its kind, its identifier and, when needed, its owner.</summary>
internal readonly record struct StrategyElementRef(StrategyElementKind Kind, Guid Id, Guid? Owner = null)
{
    internal static StrategyElementRef Candles(Guid patternId) => new(StrategyElementKind.Candles, patternId);
    internal static StrategyElementRef Candle(Guid candleId, Guid owner) => new(StrategyElementKind.Candle, candleId, owner);
    internal static StrategyElementRef Step(Guid stepId) => new(StrategyElementKind.Step, stepId);
    internal static StrategyElementRef Group(Guid groupId) => new(StrategyElementKind.Group, groupId);
    internal static StrategyElementRef Comparison(Guid conditionId, Guid stepId) => new(StrategyElementKind.Comparison, conditionId, stepId);
    internal static readonly StrategyElementRef Position = new(StrategyElementKind.Position, Guid.Empty);
}

/// <summary>What an element allows (refonte §24). Actions offered to the user depend on these flags only.</summary>
[Flags]
internal enum StrategyElementCapabilities
{
    None = 0,
    Select = 1,
    Move = 2,
    Duplicate = 4,
    Delete = 8,
    Dissociate = 16,
    Edit = 32,
    /// <summary>May become (part of) a pattern.</summary>
    Pattern = 64,
    /// <summary>May become (part of) a step.</summary>
    Step = 128,
    /// <summary>May become (part of) a strategy.</summary>
    Strategy = 256,
    /// <summary>May be saved in the existing preset libraries.</summary>
    Preset = 512
}

/// <summary>How an element kind behaves: its capabilities in a given construction and a readable label.</summary>
internal sealed record StrategyElementDescriptor(string Label,
    Func<StrategyDocument, StrategyElementRef, StrategyElementCapabilities> Capabilities);

/// <summary>
/// Registry of the element kinds (refonte §24). Each kind declares its capabilities once; a new kind of object only
/// registers a descriptor, the selection, the contextual bar, the menus and the grouping need no change.
/// </summary>
internal static class StrategyElements
{
    private const StrategyElementCapabilities Common =
        StrategyElementCapabilities.Select | StrategyElementCapabilities.Move | StrategyElementCapabilities.Duplicate |
        StrategyElementCapabilities.Delete;

    private static readonly Dictionary<StrategyElementKind, StrategyElementDescriptor> Descriptors = new()
    {
        [StrategyElementKind.Candles] = new("Bougies", (document, element) => Common | StrategyElementCapabilities.Edit |
            (document.Space.OwnerStep(document, element.Id) == null
                ? StrategyElementCapabilities.Pattern | StrategyElementCapabilities.Step | StrategyElementCapabilities.Preset
                : StrategyElementCapabilities.None)),
        [StrategyElementKind.Step] = new("Étape", (_, _) => Common | StrategyElementCapabilities.Edit |
            StrategyElementCapabilities.Dissociate | StrategyElementCapabilities.Strategy),
        [StrategyElementKind.Comparison] = new("Comparaison", (_, _) =>
            StrategyElementCapabilities.Select | StrategyElementCapabilities.Delete | StrategyElementCapabilities.Edit |
            StrategyElementCapabilities.Strategy),
        [StrategyElementKind.Candle] = new("Bougie", (document, element) =>
            StrategyElementCapabilities.Select | (element.Owner is Guid id && document.Space.ObjectList.Contains(id) &&
                document.Space.GroupOf(StrategyElementRef.Candles(id)) == null
                ? StrategyElementCapabilities.Pattern | StrategyElementCapabilities.Step : StrategyElementCapabilities.None)),
        [StrategyElementKind.Position] = new("Position", (_, _) =>
            StrategyElementCapabilities.Select | StrategyElementCapabilities.Delete | StrategyElementCapabilities.Edit |
            StrategyElementCapabilities.Strategy),
        [StrategyElementKind.Group] = new("Groupe", (document, element) =>
            document.Space.Group(element.Id) is not { } group ? StrategyElementCapabilities.None
            : Common | StrategyElementCapabilities.Dissociate | StrategyElementCapabilities.Preset | (group.Kind switch
            {
                StrategyGroupKind.Pattern when group.Members.FirstOrDefault() is var m &&
                    document.Space.OwnerStep(document, m.Id) == null => StrategyElementCapabilities.Pattern | StrategyElementCapabilities.Step,
                _ => StrategyElementCapabilities.None
            })),
        [StrategyElementKind.Drawing] = new("Dessin", (_, _) => StrategyElementCapabilities.Select)
    };

    internal static StrategyElementDescriptor Describe(StrategyElementKind kind) => Descriptors[kind];

    /// <summary>Registers (or replaces) the descriptor of a kind of element.</summary>
    internal static void Register(StrategyElementKind kind, StrategyElementDescriptor descriptor) => Descriptors[kind] = descriptor;

    internal static StrategyElementCapabilities Capabilities(StrategyDocument document, StrategyElementRef element) =>
        document.Contains(element) ? Describe(element.Kind).Capabilities(document, element) : StrategyElementCapabilities.None;

    /// <summary>Whether every selected element has <paramref name="capability"/> (false for an empty selection).</summary>
    internal static bool All(StrategyDocument document, IEnumerable<StrategyElementRef> elements, StrategyElementCapabilities capability)
    {
        bool any = false;
        foreach (var element in elements)
        {
            any = true;
            if (!Capabilities(document, element).HasFlag(capability)) return false;
        }
        return any;
    }
}

internal enum StrategyGroupKind
{
    /// <summary>A local pattern: candles joined into one pattern of the construction.</summary>
    Pattern,
    /// <summary>A local strategy: steps (and the position) of the construction, in their execution order.</summary>
    Strategy
}

/// <summary>An original object of a pattern group: its identifier, its name and its candles, so that it can be dissociated.</summary>
internal sealed record StrategyGroupPart(Guid ObjectId, string Name, ImmutableArray<Guid> Candles);

/// <summary>
/// A group of the workspace, drawn with a discreet outline and name; its members keep their own place on the
/// chart. A pattern group has one member, the local pattern it forms, and remembers its parts.
/// </summary>
internal sealed record StrategyConstructionGroup(Guid Id, StrategyGroupKind Kind, string Name,
    ImmutableArray<StrategyElementRef> Members,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<StrategyGroupPart> Parts = default)
{
    internal ImmutableArray<StrategyGroupPart> PartList => Parts.IsDefault ? [] : Parts;
}

/// <summary>
/// The free part of a construction (refonte §6–7): candle objects that no step uses yet (their local patterns
/// stay in <see cref="StrategyDocument.LocalPatterns"/>) and the groups. The engine never reads it.
/// </summary>
internal sealed record StrategyWorkspace(ImmutableArray<Guid> Objects = default, ImmutableArray<StrategyConstructionGroup> Groups = default)
{
    internal static readonly StrategyWorkspace Empty = new([], []);

    internal ImmutableArray<Guid> ObjectList => Objects.IsDefault ? [] : Objects;
    internal ImmutableArray<StrategyConstructionGroup> GroupList => Groups.IsDefault ? [] : Groups;
    internal bool IsEmpty => ObjectList.IsEmpty && GroupList.IsEmpty;

    internal StrategyConstructionGroup? Group(Guid id) => GroupList.FirstOrDefault(g => g.Id == id);

    internal StrategyStep? OwnerStep(StrategyDocument document, Guid patternId) => document.Steps.FirstOrDefault(s => s.PatternId == patternId);

    internal StrategyConstructionGroup? GroupOf(StrategyElementRef element) => GroupList.FirstOrDefault(g => g.Members.Contains(element));

    internal StrategyWorkspace WithGroup(StrategyConstructionGroup group) =>
        this with { Groups = GroupList.RemoveAll(g => g.Id == group.Id).Add(group) };

    internal StrategyWorkspace WithoutGroup(Guid id) => this with { Groups = GroupList.RemoveAll(g => g.Id == id) };

    /// <summary>
    /// The containing element (refonte §13): candles → their pattern group or their step; a pattern group → the step
    /// using its pattern; a step or the position → its strategy group; a comparison → its step.
    /// </summary>
    internal StrategyElementRef? ParentOf(StrategyDocument document, StrategyElementRef element)
    {
        switch (element.Kind)
        {
            case StrategyElementKind.Candles:
                if (GroupOf(element) is { } pattern) return StrategyElementRef.Group(pattern.Id);
                return OwnerStep(document, element.Id) is { } owner ? StrategyElementRef.Step(owner.Id) : null;
            case StrategyElementKind.Group when Group(element.Id) is { Kind: StrategyGroupKind.Pattern } group:
                return group.Members.FirstOrDefault() is var member && OwnerStep(document, member.Id) is { } step
                    ? StrategyElementRef.Step(step.Id) : null;
            case StrategyElementKind.Step or StrategyElementKind.Position:
                return GroupOf(element) is { } strategy ? StrategyElementRef.Group(strategy.Id) : null;
            case StrategyElementKind.Comparison when element.Owner is Guid stepId:
                return StrategyElementRef.Step(stepId);
            case StrategyElementKind.Candle or StrategyElementKind.Drawing when element.Owner is Guid patternId:
                return document.IndexOf(patternId) >= 0 ? StrategyElementRef.Step(patternId) : StrategyElementRef.Candles(patternId);
            default:
                return null;
        }
    }

    /// <summary>The element and its containers, innermost first. Stops on a cycle (reported by <see cref="Problems"/>).</summary>
    internal IReadOnlyList<StrategyElementRef> Chain(StrategyDocument document, StrategyElementRef element)
    {
        var chain = new List<StrategyElementRef> { element };
        var seen = new HashSet<StrategyElementRef> { element };
        while (ParentOf(document, chain[^1]) is { } parent && seen.Add(parent)) chain.Add(parent);
        return chain;
    }

    /// <summary>
    /// Every structural problem: unknown members, an element in two groups of the same kind, a pattern group whose
    /// member is not a candle object, a strategy group holding something else than steps and the position, cycles.
    /// Nothing is repaired.
    /// </summary>
    internal IReadOnlyList<string> Problems(StrategyDocument document)
    {
        var problems = new List<string>();
        foreach (var id in ObjectList)
            if (!document.IsLocalPattern(id)) problems.Add("Objet de bougies sans pattern local.");
            else if (OwnerStep(document, id) != null) problems.Add("Un objet libre est aussi utilisé par une étape.");
        if (ObjectList.Distinct().Count() != ObjectList.Length) problems.Add("Objet de bougies déclaré deux fois.");
        if (GroupList.Select(g => g.Id).Distinct().Count() != GroupList.Length) problems.Add("Identifiants de groupes dupliqués.");
        foreach (var group in GroupList)
        {
            if (string.IsNullOrWhiteSpace(group.Name)) problems.Add("Groupe sans nom.");
            if (group.Members.IsDefaultOrEmpty) { problems.Add($"Groupe « {group.Name} » vide."); continue; }
            foreach (var member in group.Members)
                if (!document.Contains(member)) problems.Add($"Groupe « {group.Name} » : élément introuvable.");
            if (group.Kind == StrategyGroupKind.Pattern &&
                (group.Members.Length != 1 || group.Members[0].Kind != StrategyElementKind.Candles))
                problems.Add($"Le pattern « {group.Name} » doit former un seul objet de bougies.");
            if (group.Kind == StrategyGroupKind.Strategy &&
                group.Members.Any(m => m.Kind is not (StrategyElementKind.Step or StrategyElementKind.Position)))
                problems.Add($"La stratégie « {group.Name} » ne contient que des étapes et la position.");
            foreach (var member in group.Members)
            {
                if (member == StrategyElementRef.Group(group.Id)) problems.Add($"Le groupe « {group.Name} » se contient lui-même.");
                if (GroupList.Count(g => g.Kind == group.Kind && g.Members.Contains(member)) > 1)
                    problems.Add($"Un élément appartient à deux groupes du même type (« {group.Name} »).");
            }
        }
        // A cycle would make the chain of containers endless.
        foreach (var group in GroupList)
        {
            var element = StrategyElementRef.Group(group.Id);
            var seen = new HashSet<StrategyElementRef> { element };
            for (var parent = ParentOf(document, element); parent is { } p; parent = ParentOf(document, p))
                if (!seen.Add(p)) { problems.Add($"Référence circulaire autour du groupe « {group.Name} »."); break; }
        }
        return problems.Distinct().ToArray();
    }
}

/// <summary>
/// Selection of a construction (refonte §8): individual, additive (Ctrl), by rectangle, cleared, a whole group or,
/// after entering it (double click), its components. Generic over <see cref="StrategyElementRef"/>: no rule
/// depends on a concrete kind.
/// </summary>
internal sealed record StrategySelection(ImmutableArray<StrategyElementRef> Items, StrategyElementRef? Focus = null)
{
    internal static readonly StrategySelection Empty = new(ImmutableArray<StrategyElementRef>.Empty);

    internal bool IsEmpty => Items.IsDefaultOrEmpty;
    internal bool Contains(StrategyElementRef element) => !Items.IsDefault && Items.Contains(element);

    /// <summary>
    /// The element a click on <paramref name="hit"/> designates: the outermost container, or, inside the entered
    /// group, its direct component on the way to the hit.
    /// </summary>
    internal StrategyElementRef Target(StrategyDocument document, StrategyElementRef hit)
    {
        var chain = document.Space.Chain(document, hit);
        if (Focus is { } focus)
        {
            int index = -1;
            for (int i = 0; i < chain.Count; i++) if (chain[i] == focus) { index = i; break; }
            if (index > 0) return chain[index - 1];
            if (index == 0) return hit;
        }
        return chain[^1];
    }

    /// <summary>A click: alone it replaces the selection, with Ctrl it adds or removes the target.</summary>
    internal StrategySelection Click(StrategyDocument document, StrategyElementRef hit, bool additive, bool direct = false)
    {
        var target = direct ? hit : Target(document, hit);
        if (!StrategyElements.Capabilities(document, target).HasFlag(StrategyElementCapabilities.Select)) return this;
        if (!additive) return this with { Items = [target] };
        var items = Items.IsDefault ? [] : Items;
        return this with { Items = items.Contains(target) ? items.Remove(target) : items.Add(target) };
    }

    /// <summary>Rectangle selection: the targets of every element inside, added to the selection with Ctrl.</summary>
    internal StrategySelection Rectangle(StrategyDocument document, IEnumerable<StrategyElementRef> inside, bool additive, bool direct = false)
    {
        var items = additive && !Items.IsDefault ? Items.ToList() : [];
        foreach (var target in inside.Select(e => direct ? e : Target(document, e)).Distinct())
            if (!items.Contains(target) && StrategyElements.Capabilities(document, target).HasFlag(StrategyElementCapabilities.Select))
                items.Add(target);
        return this with { Items = [.. items] };
    }

    /// <summary>Double click on a group: its components become selectable one by one.</summary>
    internal StrategySelection Enter(StrategyElementRef group) => new([], group);

    /// <summary>Leaves the entered group (Échap or a click outside it).</summary>
    internal StrategySelection Leave() => Empty;

    internal StrategySelection Clear() => this with { Items = [] };

    /// <summary>The same selection without the elements that no longer exist (after undo, delete or dissociation).</summary>
    internal StrategySelection Prune(StrategyDocument document) => new(
        (Items.IsDefault ? [] : Items).Where(document.Contains).ToImmutableArray(),
        Focus is { } focus && document.Contains(focus) ? focus : null);
}

/// <summary>A reference an element needs that the selection does not contain (refonte §23).</summary>
internal sealed record StrategyDependency(StrategyElementRef Element, StrategyElementRef Missing, string Reason);

/// <summary>Result of a construction command: the new document and what to publish in the existing preset libraries.</summary>
internal sealed record StrategyConstructionResult(StrategyDocument Document, ImmutableArray<string> Problems,
    PatternDocument? PatternPreset = null, StrategyDocument? StrategyPreset = null, StrategyElementRef? Created = null)
{
    internal bool Succeeded => Problems.IsEmpty;

    internal static StrategyConstructionResult Refused(StrategyDocument document, params string[] problems) => new(document, [.. problems]);
}

/// <summary>Options of « Créer un pattern » and « Créer une stratégie » (refonte §10, §12): two independent choices.</summary>
internal sealed record StrategyCreationOptions(string Name, bool Regroup, bool SaveAsPreset)
{
    internal string? Problem => !Regroup && !SaveAsPreset ? "Choisissez de regrouper, d'enregistrer, ou les deux."
        : string.IsNullOrWhiteSpace(Name) ? "Donnez un nom." : null;
}

/// <summary>
/// Pure commands of the free construction (refonte §9–14, §23): candle objects, groups, creation of patterns,
/// steps and strategies from a selection, dissociation, duplication and deletion. Every command returns a new
/// document; nothing is invented (no condition, trigger or position) and nothing is removed silently: a command that
/// would lose or invalidate a rule is refused with its reasons. Presets are returned to the caller, which writes
/// them to the existing libraries; the construction never shares identifiers with them.
/// </summary>
internal static class StrategyConstructionEditor
{
    // ───────────── candle objects ─────────────

    /// <summary>A free candle object: one Both candle N, like a new pattern of Price Action Studio.</summary>
    internal static StrategyConstructionResult AddCandles(StrategyDocument document, string name, int previousCandles = 0)
    {
        var pattern = PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = name };
        if (previousCandles > 0) pattern = pattern with { Sequence = pattern.Sequence.Resize(previousCandles) };
        var space = document.Space;
        var updated = document.WithLocalPattern(pattern) with
        {
            Workspace = space with { Objects = space.ObjectList.Add(pattern.Sequence.Id) }
        };
        return new(updated, [], Created: StrategyElementRef.Candles(pattern.Sequence.Id));
    }

    // Keep individual candles as references until confirmation. Partition a private document into
    // chronological runs so the existing commands never consume unselected candles.
    internal static StrategyConstructionResult FromSelection(StrategyDocument source, IReadOnlyList<StrategyElementRef> selection,
        Func<Guid, long> startOf, bool regroup,
        Func<StrategyDocument, IReadOnlyList<StrategyElementRef>, Func<Guid, long>, StrategyConstructionResult> create)
    {
        var candles = selection.Where(e => e.Kind == StrategyElementKind.Candle).GroupBy(e => e.Owner).ToArray();
        if (candles.Length == 0) return create(source, selection, startOf);
        var document = source;
        var items = selection.Where(e => e.Kind != StrategyElementKind.Candle).ToList();
        var patterns = source.WithLocalPatterns(new Dictionary<Guid, PatternDocument>());
        var starts = new Dictionary<Guid, long>();
        foreach (var group in candles)
        {
            if (group.Key is not Guid id || !source.Space.ObjectList.Contains(id) ||
                !patterns.TryGetValue(id, out var pattern) || source.Space.GroupOf(StrategyElementRef.Candles(id)) != null)
                return StrategyConstructionResult.Refused(source, "Sélectionnez le groupe ou dissociez-le avant de séparer ses bougies.");
            var selected = group.Select(e => e.Id).ToHashSet();
            var sequence = pattern.Sequence.Candles.OrderByDescending(c => c.BarsAgo).Select(c => c.Id).ToArray();
            if (!selected.IsSubsetOf(sequence)) return StrategyConstructionResult.Refused(source, "Une bougie sélectionnée est introuvable.");
            var whole = StrategyElementRef.Candles(id);
            if (items.Contains(whole)) continue;
            if (selected.Count == sequence.Length) { items.Add(whole); continue; }
            var parts = new List<StrategyGroupPart>();
            for (int first = 0; first < sequence.Length;)
            {
                bool include = selected.Contains(sequence[first]);
                int end = first + 1;
                while (end < sequence.Length && selected.Contains(sequence[end]) == include) end++;
                var partId = first == 0 ? id : Guid.NewGuid();
                parts.Add(new(partId, pattern.Name, [.. sequence[first..end]]));
                starts[partId] = startOf(id);
                if (include) items.Add(StrategyElementRef.Candles(partId));
                first = end;
            }
            try
            {
                var pieces = StrategyPatternJoin.Split(pattern, parts);
                var objects = document.Space.ObjectList;
                int index = objects.IndexOf(id);
                document = document with { Workspace = document.Space with
                {
                    Objects = objects.RemoveAt(index).InsertRange(index, parts.Select(p => p.ObjectId))
                }};
                foreach (var piece in pieces) document = document.WithLocalPattern(piece);
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.IO.InvalidDataException)
            {
                return StrategyConstructionResult.Refused(source, error.Message);
            }
        }
        var result = create(document, items, id => starts.TryGetValue(id, out long start) ? start : startOf(id));
        return regroup && result.Succeeded ? result : result with { Document = source };
    }

    // ───────────── dependencies ─────────────

    /// <summary>
    /// What the selected elements need and the selection lacks: the step of a selected comparison, the earlier steps
    /// read by a step, a comparison or the position. Elements inside a selected container count as selected.
    /// </summary>
    internal static IReadOnlyList<StrategyDependency> Dependencies(StrategyDocument document, IEnumerable<StrategyElementRef> selection)
    {
        var selected = Expand(document, selection);
        var stepsSelected = selected.Where(e => e.Kind == StrategyElementKind.Step).Select(e => e.Id).ToHashSet();
        var result = new List<StrategyDependency>();
        var timings = document.TimingLinks().ToArray();
        void Need(StrategyElementRef element, Guid stepId, string reason)
        {
            if (stepsSelected.Contains(stepId) || document.IndexOf(stepId) < 0) return;
            var missing = StrategyElementRef.Step(stepId);
            if (!result.Any(d => d.Element == element && d.Missing == missing)) result.Add(new(element, missing, reason));
        }
        foreach (var element in selected)
        {
            switch (element.Kind)
            {
                case StrategyElementKind.Step when document.Steps.FirstOrDefault(s => s.Id == element.Id) is { } step:
                    foreach (var referred in ReferredSteps(step.Validation).Concat(ReferredSteps(step.Invalidation)))
                        if (referred != step.Id) Need(element, referred, $"« {step.Name} » lit « {NameOf(document, referred)} »");
                    foreach (var (_, referred) in timings.Where(l => l.StepId == step.Id))
                        Need(element, referred, $"une heure de « {step.Name} » dépend d'une bougie de « {NameOf(document, referred)} »");
                    break;
                // A comparison of a selected step is covered by its step.
                case StrategyElementKind.Comparison when element.Owner is Guid owner && !stepsSelected.Contains(owner):
                    Need(element, owner, $"la comparaison appartient à « {NameOf(document, owner)} »");
                    if (FindStep(document, owner) is { } holder &&
                        holder.Validation.Nodes().Concat(holder.Invalidation.Nodes()).FirstOrDefault(n => n.Id == element.Id) is { Comparison: { } c })
                        foreach (var referred in ReferredSteps(c))
                            if (referred != owner) Need(element, referred, $"la comparaison lit « {NameOf(document, referred)} »");
                    break;
                case StrategyElementKind.Position when document.Position is { } plan:
                    foreach (var referred in plan.Terms().SelectMany(t => t.Nodes()).Select(StepOf).OfType<Guid>().Distinct())
                        Need(element, referred, $"la position lit « {NameOf(document, referred)} »");
                    break;
            }
        }
        return result;
    }

    /// <summary>The selection completed by its missing dependencies, repeated until nothing is missing (§23, explicit inclusion).</summary>
    internal static ImmutableArray<StrategyElementRef> IncludeDependencies(StrategyDocument document, IEnumerable<StrategyElementRef> selection)
    {
        var items = selection.ToList();
        for (int guard = 0; guard <= document.Steps.Length; guard++)
        {
            var missing = Dependencies(document, items).Select(d => d.Missing).Where(m => !items.Contains(m)).Distinct().ToArray();
            if (missing.Length == 0) break;
            items.AddRange(missing);
        }
        return [.. items];
    }

    /// <summary>The selected elements and everything inside a selected container.</summary>
    internal static IReadOnlyList<StrategyElementRef> Expand(StrategyDocument document, IEnumerable<StrategyElementRef> selection)
    {
        var result = new List<StrategyElementRef>();
        void Add(StrategyElementRef element)
        {
            if (result.Contains(element)) return;
            result.Add(element);
            switch (element.Kind)
            {
                case StrategyElementKind.Group when document.Space.Group(element.Id) is { } group:
                    foreach (var member in group.Members) Add(member);
                    break;
                case StrategyElementKind.Step when FindStep(document, element.Id) is { } step:
                    if (step.PatternId is Guid pid && document.IsLocalPattern(pid))
                    {
                        var candles = StrategyElementRef.Candles(pid);
                        if (document.Space.GroupOf(candles) is { Kind: StrategyGroupKind.Pattern } pattern) Add(StrategyElementRef.Group(pattern.Id));
                        else Add(candles);
                    }
                    foreach (var node in step.Validation.Nodes().Concat(step.Invalidation.Nodes()).Where(n => n.Comparison != null))
                        Add(StrategyElementRef.Comparison(node.Id, step.Id));
                    break;
            }
        }
        foreach (var element in selection) Add(element);
        return result;
    }

    private static IEnumerable<Guid> ReferredSteps(StrategyCondition condition) =>
        condition.Comparisons().SelectMany(ReferredSteps);

    private static IEnumerable<Guid> ReferredSteps(StrategyComparison comparison) =>
        comparison.Left.Nodes().Concat(comparison.Right.Nodes()).Select(StepOf).OfType<Guid>().Distinct();

    private static Guid? StepOf(StrategyTerm term) =>
        term.Occurrence is { Selector: StrategyOccurrenceSelector.Step } reference ? reference.StepId : null;

    private static StrategyStep? FindStep(StrategyDocument document, Guid id) => document.Steps.FirstOrDefault(s => s.Id == id);

    private static string NameOf(StrategyDocument document, Guid stepId) => FindStep(document, stepId)?.Name ?? "étape supprimée";

    // ───────────── patterns ─────────────

    /// <summary>
    /// The free candle objects of the selection (a pattern group counts as its object), oldest first by
    /// <paramref name="startOf"/> (the illustrative start on the chart). Anything else is reported.
    /// </summary>
    private static List<Guid> FreeObjects(StrategyDocument document, IEnumerable<StrategyElementRef> selection,
        Func<Guid, long> startOf, List<string> problems)
    {
        var objects = new List<Guid>();
        foreach (var element in selection)
        {
            Guid? id = element.Kind switch
            {
                StrategyElementKind.Candles => element.Id,
                StrategyElementKind.Group when document.Space.Group(element.Id) is { Kind: StrategyGroupKind.Pattern } g => g.Members[0].Id,
                _ => null
            };
            if (id is not Guid pid)
            {
                problems.Add($"{StrategyElements.Describe(element.Kind).Label} : seules des bougies libres peuvent former un pattern.");
                continue;
            }
            if (!document.Space.ObjectList.Contains(pid))
            {
                problems.Add("Ces bougies appartiennent déjà à une étape : dissociez d'abord l'étape.");
                continue;
            }
            if (!objects.Contains(pid)) objects.Add(pid);
        }
        if (objects.Count == 0 && problems.Count == 0) problems.Add("Sélectionnez des bougies.");
        return objects.OrderBy(startOf).ToList();
    }

    /// <summary>
    /// « Créer un pattern » (refonte §10): the selected candle objects form one local pattern (regroup) and/or a preset
    /// of the pattern library (save), independently. Several objects are joined in time order into one contiguous
    /// pattern; their conditions are kept and stay true of the same candles.
    /// </summary>
    internal static StrategyConstructionResult CreatePattern(StrategyDocument document, IEnumerable<StrategyElementRef> selection,
        StrategyCreationOptions options, Func<Guid, long> startOf)
    {
        if (options.Problem is string invalid) return StrategyConstructionResult.Refused(document, invalid);
        var problems = new List<string>();
        var objects = FreeObjects(document, selection, startOf, problems);
        if (problems.Count > 0) return StrategyConstructionResult.Refused(document, [.. problems]);
        var patterns = document.WithLocalPatterns(new Dictionary<Guid, PatternDocument>());
        PatternDocument pattern;
        ImmutableArray<StrategyGroupPart> parts;
        try { (pattern, parts) = Join(document, objects.Select(id => patterns[id]).ToArray(), options.Name.Trim()); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.IO.InvalidDataException)
        {
            return StrategyConstructionResult.Refused(document, error.Message);
        }
        var updated = document;
        StrategyElementRef? created = null;
        if (options.Regroup)
        {
            updated = ReplaceObjects(document, objects, pattern);
            var group = new StrategyConstructionGroup(Guid.NewGuid(), StrategyGroupKind.Pattern, options.Name.Trim(),
                [StrategyElementRef.Candles(pattern.Sequence.Id)], parts);
            updated = updated with { Workspace = updated.Space.WithGroup(group) };
            created = StrategyElementRef.Group(group.Id);
        }
        // The preset is an independent copy: new identifiers, so later local changes never alter it.
        var preset = options.SaveAsPreset ? pattern.Duplicate(options.Name.Trim()) : null;
        return new(updated, [], preset, null, created);
    }

    /// <summary>The pattern of one object, or the objects joined in time order (one object keeps its identifiers).</summary>
    private static (PatternDocument Pattern, ImmutableArray<StrategyGroupPart> Parts) Join(StrategyDocument document,
        PatternDocument[] objects, string name)
    {
        var parts = objects.Select(o => new StrategyGroupPart(o.Sequence.Id, o.Name,
            o.Sequence.Candles.Select(c => c.Id).ToImmutableArray())).ToImmutableArray();
        if (objects.Length == 1)
        {
            var single = objects[0] with { Name = name };
            single.Validate();
            return (single, parts);
        }
        return (StrategyPatternJoin.Join(objects, name), parts);
    }

    /// <summary>The construction where <paramref name="objects"/> are replaced by <paramref name="pattern"/> (same place in the list).</summary>
    private static StrategyDocument ReplaceObjects(StrategyDocument document, IReadOnlyList<Guid> objects, PatternDocument pattern)
    {
        var space = document.Space;
        int index = space.ObjectList.IndexOf(objects[0]);
        var list = space.ObjectList.RemoveAll(objects.Contains);
        list = list.Insert(Math.Clamp(index, 0, list.Length), pattern.Sequence.Id);
        var groups = space.GroupList.Where(g => !(g.Kind == StrategyGroupKind.Pattern && objects.Contains(g.Members[0].Id)))
            .ToImmutableArray();
        var locals = document.Locals.RemoveAll(l => objects.Contains(l.Id) && l.Id != pattern.Sequence.Id);
        return (document with { LocalPatterns = locals }).WithLocalPattern(pattern) with
        {
            Workspace = space with { Objects = list, Groups = groups }
        };
    }

    // ───────────── steps ─────────────

    /// <summary>
    /// « Créer une étape » (refonte §11): the selected candle objects (several are joined into one pattern, kept as a
    /// pattern group so that the step can be dissociated) become the trigger pattern of a new step, inserted after
    /// <paramref name="after"/> (null: last). The step is validated by a detection of that pattern at the close, as
    /// every pattern step; no other condition is created. No strategy is needed.
    /// </summary>
    internal static StrategyConstructionResult CreateStep(StrategyDocument document, IEnumerable<StrategyElementRef> selection,
        string name, Func<Guid, long> startOf, Guid? after = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return StrategyConstructionResult.Refused(document, "Donnez un nom.");
        var problems = new List<string>();
        var objects = FreeObjects(document, selection, startOf, problems);
        if (problems.Count > 0) return StrategyConstructionResult.Refused(document, [.. problems]);
        var updated = document;
        Guid patternId;
        if (objects.Count == 1) patternId = objects[0];
        else
        {
            var joined = CreatePattern(document, selection, new(name, true, false), startOf);
            if (!joined.Succeeded) return joined;
            updated = joined.Document;
            patternId = updated.Space.Group(joined.Created!.Value.Id)!.Members[0].Id;
        }
        var step = StrategyStep.New(name.Trim()) with
        {
            PatternId = patternId, Signal = StrategySignalKind.Event, Mode = StrategyEvaluationMode.OnBarClose
        };
        int index = after is Guid previous && updated.IndexOf(previous) is >= 0 and var i ? i + 1 : updated.Steps.Length;
        updated = updated with
        {
            Steps = updated.Steps.Insert(index, step),
            Workspace = updated.Space with { Objects = updated.Space.ObjectList.Remove(patternId) }
        };
        return new(updated, [], Created: StrategyElementRef.Step(step.Id));
    }

    // ───────────── strategies ─────────────

    /// <summary>
    /// « Créer une stratégie » (refonte §12): the selected steps (in execution order) and, when selected, the position
    /// form a local strategy (regroup) and/or a preset of the strategy library (save). Free candles are not steps:
    /// they are reported, or turned into one step each when <paramref name="structureObjects"/> is explicitly chosen.
    /// Missing dependencies refuse the creation. A preset must pass the engine's own diagnostic.
    /// </summary>
    internal static StrategyConstructionResult CreateStrategy(StrategyDocument document, IEnumerable<StrategyElementRef> selection,
        StrategyCreationOptions options, IReadOnlyDictionary<Guid, PatternDocument> patterns, PatternPresetLibrary presets,
        Func<Guid, long> startOf, bool structureObjects = false)
    {
        if (options.Problem is string invalid) return StrategyConstructionResult.Refused(document, invalid);
        var items = Expand(document, selection).ToList();
        var free = items.Where(e => e.Kind == StrategyElementKind.Candles && document.Space.ObjectList.Contains(e.Id))
            .Select(e => e.Id).OrderBy(startOf).ToList();
        foreach (var group in items.Where(e => e.Kind == StrategyElementKind.Group).Select(e => document.Space.Group(e.Id)))
            if (group is { Kind: StrategyGroupKind.Pattern } && document.Space.ObjectList.Contains(group.Members[0].Id) &&
                !free.Contains(group.Members[0].Id)) free.Add(group.Members[0].Id);
        var updated = document;
        if (free.Count > 0)
        {
            if (!structureObjects)
                return StrategyConstructionResult.Refused(document,
                    $"{free.Count} objet(s) de bougies ne sont pas des étapes : créez d'abord les étapes, ou choisissez « une étape par objet ».");
            foreach (var id in free)
            {
                var name = updated.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id].Name;
                var step = CreateStep(updated, [StrategyElementRef.Candles(id)], string.IsNullOrWhiteSpace(name) ? "Étape" : name, startOf);
                if (!step.Succeeded) return StrategyConstructionResult.Refused(document, [.. step.Problems]);
                updated = step.Document;
                items.Add(step.Created!.Value);
            }
        }
        var steps = updated.Steps.Where(s => items.Contains(StrategyElementRef.Step(s.Id))).ToArray();
        bool position = items.Contains(StrategyElementRef.Position) && updated.Position != null;
        if (steps.Length == 0) return StrategyConstructionResult.Refused(document, "Sélectionnez au moins une étape.");
        var members = steps.Select(s => StrategyElementRef.Step(s.Id)).ToList();
        if (position) members.Add(StrategyElementRef.Position);
        var missing = Dependencies(updated, members);
        if (missing.Count > 0)
            return StrategyConstructionResult.Refused(document, missing.Select(d => $"Dépendance manquante : {d.Reason}.").Distinct().ToArray());
        var problems = new List<string>();
        StrategyDocument? preset = null;
        if (options.SaveAsPreset)
        {
            preset = Extract(updated, steps, position, options.Name.Trim()).Duplicate(options.Name.Trim()) with
            {
                Construction = StrategyConstructionKind.Strategy
            };
            problems.AddRange(preset.Diagnose(patterns, presets).Select(d => "Preset non exécutable : " + d.Message));
        }
        if (problems.Count > 0) return StrategyConstructionResult.Refused(document, [.. problems]);
        StrategyElementRef? created = null;
        if (options.Regroup)
        {
            var space = updated.Space;
            // A step belongs to one local strategy: it leaves its former one.
            var groups = space.GroupList.Select(g => g.Kind == StrategyGroupKind.Strategy
                ? g with { Members = g.Members.RemoveAll(members.Contains) } : g).Where(g => !g.Members.IsEmpty).ToImmutableArray();
            var group = new StrategyConstructionGroup(Guid.NewGuid(), StrategyGroupKind.Strategy, options.Name.Trim(), [.. members]);
            updated = updated with { Workspace = (space with { Groups = groups }).WithGroup(group) };
            created = StrategyElementRef.Group(group.Id);
        }
        return new(options.Regroup ? updated : document, [], null, preset, created);
    }

    /// <summary>
    /// The strategy formed by <paramref name="steps"/> (their order kept) and, when asked, the position, with the
    /// local patterns they use. Identifiers are those of the construction: call <see cref="StrategyDocument.Duplicate"/>
    /// for an independent preset.
    /// </summary>
    internal static StrategyDocument Extract(StrategyDocument document, IReadOnlyList<StrategyStep> steps, bool position, string name)
    {
        var extracted = new StrategyDocument(document.Id, name, document.Description, [.. steps],
            position ? document.Position : null, document.Markers, document.LocalPatterns, StrategyConstructionKind.Strategy);
        return extracted.WithoutUnusedLocalPatterns() with { Workspace = null };
    }

    /// <summary>The executable strategy of a local strategy group.</summary>
    internal static StrategyDocument? Extract(StrategyDocument document, Guid groupId)
    {
        if (document.Space.Group(groupId) is not { Kind: StrategyGroupKind.Strategy } group) return null;
        var steps = document.Steps.Where(s => group.Members.Contains(StrategyElementRef.Step(s.Id))).ToArray();
        return Extract(document, steps, group.Members.Contains(StrategyElementRef.Position), group.Name);
    }

    /// <summary>
    /// « Enregistrer dans les presets » of a local group (refonte §14): a pattern group gives a pattern preset, a strategy
    /// group a strategy preset, each an independent copy (new identifiers) under the group's name. The construction is
    /// not changed; a strategy that cannot run is refused with its diagnostic.
    /// </summary>
    internal static StrategyConstructionResult PublishGroup(StrategyDocument document, Guid groupId,
        IReadOnlyDictionary<Guid, PatternDocument> patterns, PatternPresetLibrary presets)
    {
        switch (document.Space.Group(groupId))
        {
            case { Kind: StrategyGroupKind.Pattern } group
                when document.WithLocalPatterns(new Dictionary<Guid, PatternDocument>()).TryGetValue(group.Members[0].Id, out var pattern):
                return new(document, [], pattern.Duplicate(group.Name));
            case { Kind: StrategyGroupKind.Strategy } group when Extract(document, groupId) is { } strategy:
                var preset = strategy.Duplicate(group.Name) with { Construction = StrategyConstructionKind.Strategy };
                var problems = preset.Diagnose(patterns, presets).Select(d => "Preset non exécutable : " + d.Message).ToArray();
                return problems.Length > 0 ? StrategyConstructionResult.Refused(document, problems) : new(document, [], null, preset);
            default:
                return StrategyConstructionResult.Refused(document, "Sélectionnez un groupe pattern ou stratégie.");
        }
    }

    // ───────────── dissociation, duplication, deletion ─────────────

    /// <summary>
    /// « Dissocier » (refonte §13): a strategy group releases its steps; a step releases its candles as a free object
    /// (refused while its own conditions, another step or the position would lose it); a pattern group made of several
    /// objects is split back into them (refused while a condition reads candles of two parts). Relations that stay
    /// valid are kept; what prevents the dissociation is listed and nothing is changed.
    /// </summary>
    internal static StrategyConstructionResult Dissociate(StrategyDocument document, StrategyElementRef element)
    {
        var space = document.Space;
        switch (element.Kind)
        {
            case StrategyElementKind.Group when space.Group(element.Id) is { Kind: StrategyGroupKind.Strategy }:
                return new(document with { Workspace = space.WithoutGroup(element.Id) }, []);
            case StrategyElementKind.Group when space.Group(element.Id) is { Kind: StrategyGroupKind.Pattern } pattern:
                return Split(document, pattern);
            case StrategyElementKind.Step when FindStep(document, element.Id) is { } step:
            {
                var problems = new List<string>();
                if (!step.Validation.IsEmpty || !step.Invalidation.IsEmpty)
                    problems.Add($"« {step.Name} » a ses propres conditions : elles seraient perdues. Supprimez-les ou gardez l'étape.");
                var readers = document.StepsReferring(step.Id).Where(s => s.Id != step.Id).Select(s => s.Name).ToList();
                if (document.PositionRefers(step.Id)) readers.Add("position");
                if (readers.Count > 0) problems.Add($"« {step.Name} » est lue par : {string.Join(", ", readers)}.");
                if (step.PatternId is not Guid pid || !document.IsLocalPattern(pid))
                    problems.Add($"« {step.Name} » n'a pas de bougies locales à libérer.");
                if (problems.Count > 0) return StrategyConstructionResult.Refused(document, [.. problems]);
                var groups = space.GroupList.Select(g => g with { Members = g.Members.Remove(element) })
                    .Where(g => !g.Members.IsEmpty).ToImmutableArray();
                var updated = document.RemoveStep(step.Id) with
                {
                    Workspace = space with { Objects = space.ObjectList.Add(step.PatternId!.Value), Groups = groups }
                };
                return new(updated, [], Created: StrategyElementRef.Candles(step.PatternId!.Value));
            }
            default:
                return StrategyConstructionResult.Refused(document, "Cet élément ne se dissocie pas.");
        }
    }

    private static StrategyConstructionResult Split(StrategyDocument document, StrategyConstructionGroup group)
    {
        var space = document.Space;
        Guid pid = group.Members[0].Id;
        if (space.OwnerStep(document, pid) is { } owner)
            return StrategyConstructionResult.Refused(document, $"Le pattern est utilisé par « {owner.Name} » : dissociez d'abord l'étape.");
        if (group.PartList.Length <= 1)
            return new(document with { Workspace = space.WithoutGroup(group.Id) }, [], Created: StrategyElementRef.Candles(pid));
        var pattern = document.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[pid];
        IReadOnlyList<PatternDocument> pieces;
        try { pieces = StrategyPatternJoin.Split(pattern, group.PartList); }
        catch (InvalidOperationException error) { return StrategyConstructionResult.Refused(document, error.Message); }
        int index = space.ObjectList.IndexOf(pid);
        var objects = space.ObjectList.Remove(pid).InsertRange(Math.Max(0, index), pieces.Select(p => p.Sequence.Id));
        var updated = document with { LocalPatterns = document.Locals.RemoveAll(l => l.Id == pid) };
        foreach (var piece in pieces) updated = updated.WithLocalPattern(piece);
        return new(updated with { Workspace = space.WithoutGroup(group.Id) with { Objects = objects } }, []);
    }

    /// <summary>
    /// « Dupliquer » (refonte §13): an independent copy with new identifiers, placed after the original. Copies of
    /// several steps keep the references between them; a comparison is never copied alone.
    /// </summary>
    internal static StrategyConstructionResult Duplicate(StrategyDocument document, StrategyElementRef element,
        out IReadOnlyDictionary<Guid, Guid> copies)
    {
        var map = new Dictionary<Guid, Guid>();
        copies = map;
        var space = document.Space;
        var patterns = document.WithLocalPatterns(new Dictionary<Guid, PatternDocument>());
        switch (element.Kind)
        {
            case StrategyElementKind.Candles when space.ObjectList.Contains(element.Id):
            {
                var copy = patterns[element.Id].Duplicate(patterns[element.Id].Name + " (copie)");
                map[element.Id] = copy.Sequence.Id;
                var updated = document.WithLocalPattern(copy) with
                {
                    Workspace = space with { Objects = space.ObjectList.Insert(space.ObjectList.IndexOf(element.Id) + 1, copy.Sequence.Id) }
                };
                return new(updated, [], Created: StrategyElementRef.Candles(copy.Sequence.Id));
            }
            case StrategyElementKind.Group when space.Group(element.Id) is { Kind: StrategyGroupKind.Pattern } group &&
                space.ObjectList.Contains(group.Members[0].Id):
            {
                var original = patterns[group.Members[0].Id];
                var copy = original.Duplicate(original.Name);
                var candles = original.Sequence.Candles.Zip(copy.Sequence.Candles).ToDictionary(p => p.First.Id, p => p.Second.Id);
                map[original.Sequence.Id] = copy.Sequence.Id;
                var duplicate = new StrategyConstructionGroup(Guid.NewGuid(), StrategyGroupKind.Pattern, group.Name + " (copie)",
                    [StrategyElementRef.Candles(copy.Sequence.Id)],
                    group.PartList.Select(p => p with { ObjectId = Guid.NewGuid(), Candles = p.Candles.Select(c => candles[c]).ToImmutableArray() })
                        .ToImmutableArray());
                map[group.Id] = duplicate.Id;
                var updated = document.WithLocalPattern(copy) with
                {
                    Workspace = (space with { Objects = space.ObjectList.Insert(space.ObjectList.IndexOf(original.Sequence.Id) + 1, copy.Sequence.Id) })
                        .WithGroup(duplicate)
                };
                return new(updated, [], Created: StrategyElementRef.Group(duplicate.Id));
            }
            case StrategyElementKind.Step when document.IndexOf(element.Id) >= 0:
                return DuplicateSteps(document, [element.Id], null, map);
            case StrategyElementKind.Group when space.Group(element.Id) is { Kind: StrategyGroupKind.Strategy } strategy:
                return DuplicateSteps(document, strategy.Members.Where(m => m.Kind == StrategyElementKind.Step).Select(m => m.Id).ToArray(),
                    strategy, map);
            default:
                return StrategyConstructionResult.Refused(document, "Cet élément ne se duplique pas seul.");
        }
    }

    private static StrategyConstructionResult DuplicateSteps(StrategyDocument document, IReadOnlyList<Guid> stepIds,
        StrategyConstructionGroup? group, Dictionary<Guid, Guid> map)
    {
        var patterns = document.WithLocalPatterns(new Dictionary<Guid, PatternDocument>());
        var originals = document.Steps.Where(s => stepIds.Contains(s.Id)).ToArray();
        foreach (var step in originals) map[step.Id] = Guid.NewGuid();
        var locals = new List<PatternDocument>();
        var candles = new Dictionary<Guid, Guid>();
        StrategyTerm Remap(StrategyTerm term) => term.MapReferences(reference =>
            reference.Selector == StrategyOccurrenceSelector.Step && map.TryGetValue(reference.StepId, out var id)
                ? reference with { StepId = id, PatternId = map.GetValueOrDefault(reference.PatternId, reference.PatternId) } : reference);
        StrategyCondition Fresh(StrategyCondition node) => node with
        {
            Id = Guid.NewGuid(), Children = node.Children.Select(Fresh).ToImmutableArray()
        };
        // Local patterns are copied first, so that references to their occurrences follow the copies.
        foreach (var step in originals)
            if (step.PatternId is Guid pid && document.IsLocalPattern(pid) && patterns.TryGetValue(pid, out var pattern))
            {
                var copy = pattern.Duplicate(pattern.Name);
                map[pid] = copy.Sequence.Id;
                locals.Add(copy);
                foreach (var (before, after) in pattern.Sequence.Candles.Zip(copy.Sequence.Candles)) candles[before.Id] = after.Id;
            }
        var copies = originals.Select(step => step with
        {
            Id = map[step.Id], Name = step.Name + " (copie)",
            PatternId = step.PatternId is Guid p ? map.GetValueOrDefault(p, p) : null,
            Validation = Fresh(step.Validation.Map(Remap)), Invalidation = Fresh(step.Invalidation.Map(Remap))
        }).ToArray();
        int index = originals.Max(s => document.IndexOf(s.Id)) + 1;
        var updated = document with { Steps = document.Steps.InsertRange(index, copies) };
        // A temporal reference between two copied steps follows the copies; one to another step keeps its candle.
        foreach (var local in locals)
            updated = updated.WithLocalPattern(local with
            {
                Sequence = local.Sequence with { Candles = CandleTimingRules.Remap(local.Sequence.Candles, candles) }
            });
        StrategyElementRef created = StrategyElementRef.Step(copies[0].Id);
        if (group != null)
        {
            var duplicate = new StrategyConstructionGroup(Guid.NewGuid(), StrategyGroupKind.Strategy, group.Name + " (copie)",
                copies.Select(c => StrategyElementRef.Step(c.Id)).ToImmutableArray());
            map[group.Id] = duplicate.Id;
            updated = updated with { Workspace = updated.Space.WithGroup(duplicate) };
            created = StrategyElementRef.Group(duplicate.Id);
        }
        return new(updated, [], Created: created);
    }

    /// <summary>
    /// « Supprimer »: the element and what it contains. References to a deleted step are kept and reported by the
    /// diagnostic, never rewritten (same rule as the step list). Groups that become empty disappear.
    /// </summary>
    internal static StrategyConstructionResult Delete(StrategyDocument document, IEnumerable<StrategyElementRef> elements)
    {
        var updated = document;
        foreach (var element in elements.Distinct().ToArray())
        {
            var space = updated.Space;
            switch (element.Kind)
            {
                case StrategyElementKind.Candles when space.ObjectList.Contains(element.Id):
                    updated = updated with
                    {
                        LocalPatterns = updated.Locals.RemoveAll(l => l.Id == element.Id),
                        Workspace = space with
                        {
                            Objects = space.ObjectList.Remove(element.Id),
                            Groups = space.GroupList.Where(g => !g.Members.Contains(element)).ToImmutableArray()
                        }
                    };
                    break;
                case StrategyElementKind.Step:
                    updated = updated.RemoveStep(element.Id) with
                    {
                        Workspace = space with
                        {
                            Groups = space.GroupList.Select(g => g with { Members = g.Members.Remove(element) })
                                .Where(g => !g.Members.IsEmpty).ToImmutableArray()
                        }
                    };
                    break;
                case StrategyElementKind.Comparison when element.Owner is Guid owner && FindStep(updated, owner) is { } step:
                    updated = updated.ReplaceStep(step with
                    {
                        Validation = step.Validation.Id == element.Id ? StrategyCondition.None() : step.Validation.Remove(element.Id),
                        Invalidation = step.Invalidation.Id == element.Id ? StrategyCondition.None() : step.Invalidation.Remove(element.Id)
                    });
                    break;
                case StrategyElementKind.Position:
                    updated = updated with
                    {
                        Position = null,
                        Workspace = space with
                        {
                            Groups = space.GroupList.Select(g => g with { Members = g.Members.Remove(element) })
                                .Where(g => !g.Members.IsEmpty).ToImmutableArray()
                        }
                    };
                    break;
                case StrategyElementKind.Group when space.Group(element.Id) is { } group:
                    updated = Delete(updated with { Workspace = space.WithoutGroup(group.Id) }, group.Members).Document;
                    break;
            }
        }
        // Local patterns of deleted steps are no longer used; free objects are kept.
        return new(updated.WithoutUnusedLocalPatterns(), []);
    }
}

/// <summary>
/// Joins candle objects into one contiguous pattern and splits it back (refonte §10, §13). Candles keep their
/// identifiers, so conditions anchored on a candle stay on it; references counted from N are shifted by the
/// candles added after their object. Drawings of a moved object, preset clashes and conditions spanning two parts
/// are refused rather than rewritten.
/// </summary>
internal static class StrategyPatternJoin
{
    /// <param name="parts">Objects, oldest first.</param>
    internal static PatternDocument Join(IReadOnlyList<PatternDocument> parts, string name)
    {
        if (parts.Count == 0) throw new ArgumentException("Aucun objet.");
        var presets = new Dictionary<Guid, PatternPreset>();
        foreach (var preset in parts.SelectMany(p => p.Presets))
        {
            if (presets.TryGetValue(preset.Id, out var known) && known != preset)
                throw new InvalidOperationException($"Les presets « {preset.Name} » des objets diffèrent : harmonisez-les avant de regrouper.");
            presets[preset.Id] = preset;
        }
        int total = parts.Sum(p => p.Sequence.Candles.Count);
        var candles = new List<CandlePreviewConfiguration>();
        var roots = new List<PatternRule>();
        int after = total;
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            after -= part.Sequence.Candles.Count;
            int shift = after;
            if (shift > 0 && !part.Rectangles.IsEmpty)
                throw new InvalidOperationException($"« {part.Name} » a des rectangles ou des lignes : seul l'objet le plus récent peut en porter.");
            candles.AddRange(part.Sequence.Candles.Select(c => c with { BarsAgo = c.BarsAgo + shift }));
            if (!part.Conditions.Leaves().Any()) continue;
            roots.Add(Shift(part.Conditions, shift));
        }
        var root = roots.Count == 1 && roots[0].Comparison == null ? roots[0] : PatternRule.Group([.. roots]);
        var sequence = new CandleSequencePreview(Guid.NewGuid(), total - 1, candles.OrderByDescending(c => c.BarsAgo).ToArray());
        var joined = parts[^1] with
        {
            Name = name, Presets = presets.Values.ToArray(), Conditions = root, Sequence = PatternDocument.Link(sequence, root)
        };
        joined.Validate();
        return joined;
    }

    /// <summary>Terms counted from N move with the candles; terms relative to their candle do not.</summary>
    private static PatternRule Shift(PatternRule rule, int shift) => shift == 0 ? rule : rule with
    {
        Comparison = rule.Comparison is { } c ? c with { Left = Shift(c.Left, shift), Right = Shift(c.Right, shift) } : null,
        Children = rule.Children.Select(child => Shift(child, shift)).ToImmutableArray()
    };

    private static PatternTerm Shift(PatternTerm term, int shift) => term with
    {
        Offset = term.FromN ? term.Offset + shift : term.Offset,
        Left = term.Left == null ? null : Shift(term.Left, shift),
        Right = term.Right == null ? null : Shift(term.Right, shift)
    };

    /// <summary>
    /// The objects a joined pattern was made of, with their own candles and identifiers. Each condition subtree goes
    /// back to the object whose candles it reads, with its AND/OR/NOT structure; a subtree reading candles of two
    /// objects refuses the split.
    /// </summary>
    internal static IReadOnlyList<PatternDocument> Split(PatternDocument pattern, IReadOnlyList<StrategyGroupPart> parts)
    {
        var byId = pattern.Sequence.Candles.ToDictionary(c => c.Id);
        var all = parts.SelectMany(p => p.Candles).ToArray();
        if (all.Length != byId.Count || all.Distinct().Count() != all.Length || all.Any(id => !byId.ContainsKey(id)))
            throw new InvalidOperationException("Les bougies du pattern ont changé depuis le regroupement : dissociation impossible.");
        if (!pattern.Rectangles.IsEmpty)
            throw new InvalidOperationException("Le pattern porte des rectangles ou des lignes : retirez-les avant de dissocier.");
        var partOf = parts.SelectMany((p, i) => p.Candles.Select(c => (c, i))).ToDictionary(x => x.c, x => x.i);
        var partAt = pattern.Sequence.Candles.ToDictionary(c => c.BarsAgo, c => partOf[c.Id]);
        var library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);

        // Objects read by a subtree: the owner candle of each comparison and every candle its prices read.
        HashSet<int> Reads(PatternRule rule)
        {
            var result = new HashSet<int>();
            foreach (var comparison in rule.Comparisons())
            {
                int ownerBars = byId[comparison.CandleId].BarsAgo;
                result.Add(partOf[comparison.CandleId]);
                foreach (var term in comparison.Terms().Where(t => t.Kind is PatternTermKind.Open or PatternTermKind.High or
                             PatternTermKind.Low or PatternTermKind.Close or PatternTermKind.Preset))
                    result.Add(partAt.GetValueOrDefault(term.FromN ? term.Offset : ownerBars + term.Offset, -1));
            }
            return result;
        }
        var roots = new List<PatternRule>[parts.Count];
        for (int i = 0; i < parts.Count; i++) roots[i] = [];
        var spanning = new List<string>();
        void Place(PatternRule rule)
        {
            var reads = Reads(rule);
            if (reads.Count == 0) return;
            if (reads.Count == 1 && reads.Single() >= 0) { roots[reads.Single()].Add(rule); return; }
            // Only a plain AND can be split between objects: an OR or a NOT would change its meaning.
            if (rule.Comparison == null && !rule.UseOr && !rule.Negated) { foreach (var child in rule.Children) Place(child); return; }
            spanning.Add(rule.Comparison?.Describe(library) ?? string.Join(" ; ", rule.Comparisons().Select(c => c.Describe(library))));
        }
        Place(pattern.Conditions);
        if (spanning.Count > 0)
            throw new InvalidOperationException("Ces conditions lisent des bougies de plusieurs objets : supprimez-les ou gardez le pattern — "
                + string.Join(" ; ", spanning.Distinct()));
        var result = new List<PatternDocument>();
        for (int i = 0; i < parts.Count; i++)
        {
            int shift = byId[parts[i].Candles[^1]].BarsAgo;
            var candles = parts[i].Candles.Select(id => byId[id] with { BarsAgo = byId[id].BarsAgo - shift })
                .OrderByDescending(c => c.BarsAgo).ToArray();
            var rules = roots[i].Select(r => Shift(r, -shift)).ToList();
            var root = rules.Count == 1 && rules[0].Comparison == null ? rules[0] : PatternRule.Group([.. rules]);
            var sequence = new CandleSequencePreview(parts[i].ObjectId, candles.Length - 1, candles);
            var piece = pattern with { Name = parts[i].Name, Conditions = root, Sequence = PatternDocument.Link(sequence, root) };
            piece.Validate();
            result.Add(piece);
        }
        return result;
    }
}

/// <summary>Graphic and manual editing of a comparison share these rules (refonte §19).</summary>
internal static class StrategyComparisonEditing
{
    /// <summary>The operator that keeps the meaning when both sides are swapped.</summary>
    internal static string Mirror(string op) => op switch
    {
        ">" => "<",
        ">=" => "<=",
        "<" => ">",
        "<=" => ">=",
        var same => same
    };

    /// <summary>Left and right swapped, the operator mirrored: the comparison means the same thing.</summary>
    internal static StrategyComparison Swap(StrategyComparison comparison) =>
        new(comparison.Right, Mirror(comparison.Operator), comparison.Left);
}
