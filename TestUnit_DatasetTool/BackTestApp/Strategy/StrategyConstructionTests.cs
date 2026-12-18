using BacktestApp.Controls;
using BacktestApp.Strategy;
using DatasetToolTest.TestInfrastructure;
using System.Collections.Immutable;
using System.Text.Json;
using static BacktestApp.Controls.PatternTermKind;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

/// <summary>
/// Free construction of the Strategy Builder (refonte §6–14, §23–24, §27): candle objects, generic selection,
/// groups, creation of patterns, steps and strategies from a selection, dependencies, dissociation, duplication,
/// deletion and persistence. Pure model, no interface.
/// </summary>
public sealed class StrategyConstructionTests
{
    private static readonly PatternPresetLibrary Presets = new();
    private static readonly Dictionary<Guid, PatternDocument> NoPatterns = [];

    private static string Json(StrategyDocument strategy) => JsonSerializer.Serialize(strategy, StrategyDefinitionStore.Options);

    private static StrategyDocument Empty() => StrategyDocument.New("Construction") with { Construction = StrategyConstructionKind.Draft };

    /// <summary>A construction with free candle objects (oldest first) and the order of their illustrative starts.</summary>
    private static (StrategyDocument Document, Guid[] Objects, Func<Guid, long> Start) WithObjects(params int[] previousCandles)
    {
        var document = Empty();
        var ids = new List<Guid>();
        foreach (int count in previousCandles)
        {
            var added = StrategyConstructionEditor.AddCandles(document, $"Objet {ids.Count + 1}", count);
            Assert.True(added.Succeeded);
            document = added.Document;
            ids.Add(added.Created!.Value.Id);
        }
        var order = ids.ToArray();
        return (document, order, id => Array.IndexOf(order, id));
    }

    private static PatternDocument Pattern(StrategyDocument document, Guid id) =>
        document.WithLocalPatterns(NoPatterns)[id];

    /// <summary>Adds a condition to a local pattern, anchored on its candle <paramref name="barsAgo"/>.</summary>
    private static StrategyDocument WithCondition(StrategyDocument document, Guid id, int barsAgo, PatternTerm left, string op, PatternTerm right)
    {
        var pattern = Pattern(document, id);
        var candle = pattern.Sequence.Candles.Single(c => c.BarsAgo == barsAgo);
        var rule = new PatternRule(Guid.NewGuid(), new PatternComparison(candle.Id, left, op, right), []);
        var root = pattern.Conditions with { Children = pattern.Conditions.Children.Add(rule) };
        return document.WithLocalPattern(pattern with { Conditions = root, Sequence = PatternDocument.Link(pattern.Sequence, root) });
    }

    private static StrategyElementRef C(Guid id) => StrategyElementRef.Candles(id);

    // ───────────── objects and persistence ─────────────

    [Fact]
    public void ANewConstruction_HoldsFreeCandles_WithoutStep_AndIsSavedAndRestoredIncomplete()
    {
        var (document, objects, _) = WithObjects(0, 2);
        Assert.Empty(document.Steps);
        Assert.Equal(objects, document.Space.ObjectList);
        Assert.Empty(document.Space.Problems(document));
        Assert.Equal(2, Pattern(document, objects[1]).Sequence.PreviousCandleCount);
        // Incomplete: not executable, but nothing prevents saving it.
        Assert.NotEmpty(document.Diagnose(NoPatterns, Presets));
        // Free objects are kept by the clean-up of unused local patterns.
        Assert.Equal(2, document.WithoutUnusedLocalPatterns().Locals.Length);

        using var data = new TemporaryBinaryDataset();
        var store = new StrategyDefinitionStore(data.DirectoryPath);
        store.Save(document);
        var reloaded = Assert.Single(store.LoadAll());
        Assert.Equal(Json(document), Json(reloaded));
        Assert.Equal(objects, reloaded.Space.ObjectList);
    }

    [Fact]
    public void Constructions_AreSavedApartFromStrategyPresets_AndMigratedOnceFromTheExistingLibrary()
    {
        using var data = new TemporaryBinaryDataset();
        var presets = new StrategyDefinitionStore(data.DirectoryPath);
        var older = StrategyDocument.New("Ancienne") with { Steps = [When("A", CloseAbove(100))] };
        var draft = Empty();
        presets.Save(older);
        presets.Save(draft);
        string before = File.ReadAllText(presets.FilePath);

        // Refonte §27: the first time, every existing document becomes a construction with the same identifier
        // (layouts and results follow); the presets file is not touched.
        var constructions = presets.Constructions();
        Assert.NotEqual(presets.FilePath, constructions.FilePath);
        Assert.Equal(presets.LoadAll().Select(Json), constructions.LoadAll().Select(Json));
        Assert.Equal(before, File.ReadAllText(presets.FilePath));

        // Afterwards the two libraries are independent: no second migration, no write-through.
        constructions.Delete(older.Id);
        constructions.Save(draft with { Name = "Renommée" });
        Assert.Equal(["Renommée"], presets.Constructions().LoadAll().Select(s => s.Name));
        Assert.Equal(before, File.ReadAllText(presets.FilePath));
        presets.Save(StrategyDocument.New("Preset"));
        Assert.Single(presets.Constructions().LoadAll());

        // An unreadable library is never hidden behind an empty construction file.
        using var damaged = new TemporaryBinaryDataset();
        var broken = new StrategyDefinitionStore(damaged.DirectoryPath);
        Directory.CreateDirectory(Path.GetDirectoryName(broken.FilePath)!);
        File.WriteAllText(broken.FilePath, "{");
        Assert.False(File.Exists(broken.Constructions().FilePath));

        // A new installation: the empty construction file is written at once, so later presets are not migrated.
        var fresh = new StrategyDefinitionStore(Path.Combine(damaged.DirectoryPath, "vide"));
        Assert.Empty(fresh.Constructions().LoadAll());
        fresh.Save(StrategyDocument.New("Preset publié"));
        Assert.Empty(fresh.Constructions().LoadAll());
    }

    [Fact]
    public void ADocumentWithoutWorkspace_KeepsItsFile_AndTheWorkspaceNeverChangesTheFingerprint()
    {
        var strategy = StrategyDocument.New("Ancienne") with { Steps = [When("A", CloseAbove(100))] };
        Assert.DoesNotContain("workspace", Json(strategy));
        var (withObject, _, _) = WithObjects(0);
        var same = strategy with { Workspace = new([Guid.NewGuid()], []) };
        Assert.Equal(StrategyRunResult.Fingerprint(strategy), StrategyRunResult.Fingerprint(same));
        Assert.Contains("workspace", Json(withObject));
    }

    // ───────────── selection ─────────────

    [Fact]
    public void Selection_IsSingle_AdditiveWithCtrl_ByRectangle_AndCleared()
    {
        var (document, objects, _) = WithObjects(0, 0, 0);
        var selection = StrategySelection.Empty.Click(document, C(objects[0]), additive: false);
        Assert.Equal([C(objects[0])], selection.Items);
        selection = selection.Click(document, C(objects[1]), additive: false);
        Assert.Equal([C(objects[1])], selection.Items);
        selection = selection.Click(document, C(objects[2]), additive: true);
        Assert.Equal([C(objects[1]), C(objects[2])], selection.Items);
        selection = selection.Click(document, C(objects[1]), additive: true); // Ctrl on a selected element removes it.
        Assert.Equal([C(objects[2])], selection.Items);

        var rectangle = StrategySelection.Empty.Rectangle(document, [C(objects[0]), C(objects[1])], additive: false);
        Assert.Equal([C(objects[0]), C(objects[1])], rectangle.Items);
        Assert.Equal(3, rectangle.Rectangle(document, [C(objects[2])], additive: true).Items.Length);
        Assert.True(rectangle.Clear().IsEmpty);
    }

    [Fact]
    public void AClickSelectsTheWholeGroup_AndAfterEnteringIt_ItsComponents()
    {
        var (document, objects, start) = WithObjects(0, 1);
        var step = StrategyConstructionEditor.CreateStep(document, [C(objects[0])], "Signal", start);
        document = step.Document;
        Guid stepId = step.Created!.Value.Id;
        var strategy = StrategyConstructionEditor.CreateStrategy(document, [StrategyElementRef.Step(stepId)],
            new("Locale", true, false), NoPatterns, Presets, start);
        document = strategy.Document;
        var group = strategy.Created!.Value;

        // Candles of the step → the step → the local strategy: a click selects the outermost container.
        Assert.Equal(group, StrategySelection.Empty.Click(document, C(objects[0]), false).Items.Single());
        var inside = StrategySelection.Empty.Enter(group);
        Assert.Equal(StrategyElementRef.Step(stepId), inside.Click(document, C(objects[0]), false).Items.Single());
        var deeper = StrategySelection.Empty.Enter(StrategyElementRef.Step(stepId));
        Assert.Equal(C(objects[0]), deeper.Click(document, C(objects[0]), false).Items.Single());

        // Objects and groups of several kinds together.
        var mixed = StrategySelection.Empty.Click(document, group, false).Click(document, C(objects[1]), true);
        Assert.Equal([group, C(objects[1])], mixed.Items);
        Assert.True(mixed.Leave().IsEmpty);
    }

    [Fact]
    public void Capabilities_DecideWhatIsSelectableAndOffered_AndANewKindOnlyRegistersADescriptor()
    {
        var (document, objects, _) = WithObjects(0);
        var drawing = new StrategyElementRef(StrategyElementKind.Drawing, Guid.NewGuid(), objects[0]);
        Assert.True(StrategyElements.All(document, [C(objects[0])], StrategyElementCapabilities.Pattern));
        Assert.False(StrategyElements.All(document, [drawing], StrategyElementCapabilities.Pattern));
        Assert.False(StrategyElements.All(document, [], StrategyElementCapabilities.Pattern));

        // A kind's behaviour comes from its descriptor alone: the selection follows it without other change.
        var original = StrategyElements.Describe(StrategyElementKind.Drawing);
        try
        {
            StrategyElements.Register(StrategyElementKind.Drawing, new("Futur", (_, _) => StrategyElementCapabilities.None));
            var selection = StrategySelection.Empty.Enter(C(objects[0]));
            Assert.True(selection.Click(document, drawing, false).IsEmpty);
            StrategyElements.Register(StrategyElementKind.Drawing, new("Futur", (_, _) => StrategyElementCapabilities.Select));
            Assert.Equal(drawing, selection.Click(document, drawing, false).Items.Single());
        }
        finally { StrategyElements.Register(StrategyElementKind.Drawing, original); }
    }

    // ───────────── patterns ─────────────

    [Fact]
    public void CreatePattern_RegroupOnly_SaveOnly_Both_AndNeither()
    {
        var (document, objects, start) = WithObjects(1);
        string before = Json(document);

        var local = StrategyConstructionEditor.CreatePattern(document, [C(objects[0])], new("Pin bar", true, false), start);
        Assert.True(local.Succeeded);
        Assert.Null(local.PatternPreset); // Never published without asking.
        var group = local.Document.Space.Group(local.Created!.Value.Id)!;
        Assert.Equal((StrategyGroupKind.Pattern, "Pin bar"), (group.Kind, group.Name));
        Assert.Equal([C(objects[0])], group.Members); // Candles stay where they were: same object.
        Assert.Empty(local.Document.Space.Problems(local.Document));

        var preset = StrategyConstructionEditor.CreatePattern(document, [C(objects[0])], new("Pin bar", false, true), start);
        Assert.True(preset.Succeeded);
        Assert.Equal(before, Json(preset.Document)); // The construction is not reorganised.
        Assert.NotEqual(objects[0], preset.PatternPreset!.Sequence.Id);
        Assert.Empty(preset.PatternPreset.Sequence.Candles.Select(c => c.Id).Intersect(Pattern(document, objects[0]).Sequence.Candles.Select(c => c.Id)));

        var both = StrategyConstructionEditor.CreatePattern(document, [C(objects[0])], new("Pin bar", true, true), start);
        Assert.NotNull(both.PatternPreset);
        Assert.NotNull(both.Document.Space.Group(both.Created!.Value.Id));
        Assert.NotEqual(both.PatternPreset!.Sequence.Id, both.Document.Space.Group(both.Created!.Value.Id)!.Members[0].Id);

        var neither = StrategyConstructionEditor.CreatePattern(document, [C(objects[0])], new("Pin bar", false, false), start);
        Assert.False(neither.Succeeded);
        Assert.Same(document, neither.Document);
    }

    [Fact]
    public void JoiningObjects_KeepsCandleIdentitiesAndConditions_AndDissociatingRestoresThem()
    {
        var (document, objects, start) = WithObjects(1, 1);
        // Older object: relative comparison (N.Close > N.Open) and one counted from its own N (N-1.High).
        document = WithCondition(document, objects[0], 0, new PatternTerm(Close), ">", new PatternTerm(Open));
        document = WithCondition(document, objects[0], 0, new PatternTerm(High), ">", new PatternTerm(High, FromN: true, Offset: 1));
        document = WithCondition(document, objects[1], 0, new PatternTerm(Low), "<", new PatternTerm(Low, Offset: 1));
        var older = Pattern(document, objects[0]);
        var newer = Pattern(document, objects[1]);

        var result = StrategyConstructionEditor.CreatePattern(document, [C(objects[1]), C(objects[0])], new("Double", true, false), start);
        Assert.True(result.Succeeded, string.Join(" ", result.Problems));
        var group = result.Document.Space.Group(result.Created!.Value.Id)!;
        var joined = Pattern(result.Document, group.Members[0].Id);
        Assert.Equal(3, joined.Sequence.PreviousCandleCount);
        // Older candles are now N-3 and N-2; their identities stay, so conditions keep their anchors.
        Assert.Equal(older.Sequence.Candles.Concat(newer.Sequence.Candles).Select(c => c.Id), joined.Sequence.Candles.Select(c => c.Id));
        var fromN = joined.Conditions.Comparisons().Single(c => c.Right.FromN);
        Assert.Equal(3, fromN.Right.Offset); // Counted from the new N: shifted by the two candles added after.
        Assert.Equal(1, joined.Conditions.Comparisons().Single(c => c.Operator == "<").Right.Offset); // Relative: unchanged.
        Assert.Equal([group.Members[0].Id], result.Document.Space.ObjectList);
        Assert.DoesNotContain(result.Document.Locals, l => objects.Contains(l.Id));

        var split = StrategyConstructionEditor.Dissociate(result.Document, result.Created!.Value);
        Assert.True(split.Succeeded, string.Join(" ", split.Problems));
        Assert.Equal(objects, split.Document.Space.ObjectList);
        Assert.Empty(split.Document.Space.GroupList);
        foreach (var original in new[] { older, newer })
        {
            var back = Pattern(split.Document, original.Sequence.Id);
            Assert.Equal(JsonSerializer.Serialize(original.Sequence), JsonSerializer.Serialize(back.Sequence));
            Assert.Equal(JsonSerializer.Serialize(original.Conditions), JsonSerializer.Serialize(back.Conditions));
        }
    }

    [Fact]
    public void ADissociationThatWouldBreakACondition_IsRefusedAndChangesNothing()
    {
        var (document, objects, start) = WithObjects(0, 0);
        var joined = StrategyConstructionEditor.CreatePattern(document, [C(objects[0]), C(objects[1])], new("Paire", true, false), start).Document;
        var group = joined.Space.GroupList.Single();
        Guid pid = group.Members[0].Id;
        // A comparison between the two former objects: N.Close > N-1.High.
        joined = WithCondition(joined, pid, 0, new PatternTerm(Close), ">", new PatternTerm(High, Offset: 1));
        var refused = StrategyConstructionEditor.Dissociate(joined, StrategyElementRef.Group(group.Id));
        Assert.False(refused.Succeeded);
        Assert.Contains("plusieurs objets", refused.Problems.Single());
        Assert.Same(joined, refused.Document);
    }

    [Fact]
    public void IncompatibleGroupings_AndCycles_AreRejected()
    {
        var (document, objects, start) = WithObjects(0, 0);
        var step = StrategyConstructionEditor.CreateStep(document, [C(objects[0])], "E1", start);
        // Candles owned by a step, or a step, cannot form a pattern.
        Assert.False(StrategyConstructionEditor.CreatePattern(step.Document, [C(objects[0])], new("P", true, false), start).Succeeded);
        Assert.False(StrategyConstructionEditor.CreatePattern(step.Document, [step.Created!.Value], new("P", true, false), start).Succeeded);
        Assert.False(StrategyConstructionEditor.CreateStep(step.Document, [step.Created!.Value], "E2", start).Succeeded);

        // A group that contains itself, or a pattern that is not one candle object, is reported (never repaired).
        var self = Guid.NewGuid();
        var broken = document with
        {
            Workspace = document.Space.WithGroup(new(self, StrategyGroupKind.Strategy, "Boucle", [StrategyElementRef.Group(self)]))
                .WithGroup(new(Guid.NewGuid(), StrategyGroupKind.Pattern, "Deux", [C(objects[0]), C(objects[1])]))
        };
        var problems = broken.Space.Problems(broken);
        Assert.Contains(problems, p => p.Contains("se contient lui-même"));
        Assert.Contains(problems, p => p.Contains("un seul objet"));
        Assert.Contains(problems, p => p.Contains("que des étapes"));
    }

    // ───────────── steps ─────────────

    [Fact]
    public void CreateStep_FromFreeCandles_NeedsNoStrategy_AndInventsNoCondition()
    {
        var (document, objects, start) = WithObjects(1, 0);
        var result = StrategyConstructionEditor.CreateStep(document, [C(objects[0])], "Signal", start);
        Assert.True(result.Succeeded);
        var step = result.Document.Steps.Single();
        Assert.Equal((objects[0], StrategySignalKind.Event, StrategyEvaluationMode.OnBarClose), (step.PatternId!.Value, step.Signal, step.Mode));
        Assert.True(step.Validation.IsEmpty && step.Invalidation.IsEmpty);
        Assert.Null(result.Document.Position);
        Assert.Equal([objects[1]], result.Document.Space.ObjectList); // The candles now belong to the step.
        Assert.Empty(result.Document.Space.Problems(result.Document));
        Assert.Empty(result.Document.Diagnose(NoPatterns, Presets)); // An executable one-step strategy.

        // Inserted after a chosen step.
        var second = StrategyConstructionEditor.CreateStep(result.Document, [C(objects[1])], "Avant", start, after: null);
        var third = StrategyConstructionEditor.AddCandles(second.Document, "Objet 3");
        var inserted = StrategyConstructionEditor.CreateStep(third.Document, [third.Created!.Value], "Milieu", start, after: step.Id);
        Assert.Equal(["Signal", "Milieu", "Avant"], inserted.Document.Steps.Select(s => s.Name));
    }

    [Fact]
    public void AStepFromSeveralObjects_KeepsThemAsAPattern_AndDissociatingTheStepThenThePatternGivesThemBack()
    {
        var (document, objects, start) = WithObjects(0, 1);
        var result = StrategyConstructionEditor.CreateStep(document, [C(objects[0]), C(objects[1])], "Double", start);
        Assert.True(result.Succeeded, string.Join(" ", result.Problems));
        var step = result.Document.Steps.Single();
        var group = result.Document.Space.GroupList.Single();
        Assert.Equal(step.PatternId, group.Members[0].Id);
        Assert.Equal(StrategyElementRef.Step(step.Id), result.Document.Space.ParentOf(result.Document, StrategyElementRef.Group(group.Id)));
        Assert.Empty(result.Document.Space.ObjectList);

        // The pattern of a step is not dissociated while the step uses it.
        Assert.False(StrategyConstructionEditor.Dissociate(result.Document, StrategyElementRef.Group(group.Id)).Succeeded);
        var freed = StrategyConstructionEditor.Dissociate(result.Document, StrategyElementRef.Step(step.Id));
        Assert.True(freed.Succeeded);
        Assert.Empty(freed.Document.Steps);
        var split = StrategyConstructionEditor.Dissociate(freed.Document, StrategyElementRef.Group(group.Id));
        Assert.True(split.Succeeded);
        Assert.Equal(objects, split.Document.Space.ObjectList);
    }

    [Fact]
    public void DissociatingAStep_IsRefusedWhenItsConditionsOrItsReadersWouldBeLost()
    {
        var (document, objects, start) = WithObjects(0, 0);
        var first = StrategyConstructionEditor.CreateStep(document, [C(objects[0])], "E1", start);
        var e1 = first.Document.Steps[0];
        var second = StrategyConstructionEditor.CreateStep(first.Document, [C(objects[1])], "E2", start);
        var e2 = second.Document.Steps[1];
        var reads = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(e1.Id, e1.PatternId!.Value), new PatternTerm(High));
        var withReader = second.Document.ReplaceStep(e2 with { Validation = Cmp(P(Close), ">", reads) });

        var refused = StrategyConstructionEditor.Dissociate(withReader, StrategyElementRef.Step(e1.Id));
        Assert.Contains(refused.Problems, p => p.Contains("E2"));
        var ownConditions = StrategyConstructionEditor.Dissociate(withReader, StrategyElementRef.Step(e2.Id));
        Assert.Contains(ownConditions.Problems, p => p.Contains("propres conditions"));
        Assert.Same(withReader, ownConditions.Document);
    }

    // ───────────── strategies and dependencies ─────────────

    private static (StrategyDocument Document, StrategyStep First, StrategyStep Second, Func<Guid, long> Start) TwoSteps()
    {
        var (document, objects, start) = WithObjects(0, 0);
        document = StrategyConstructionEditor.CreateStep(document, [C(objects[0])], "E1", start).Document;
        document = StrategyConstructionEditor.CreateStep(document, [C(objects[1])], "E2", start).Document;
        var e1 = document.Steps[0];
        var e2 = document.Steps[1];
        var reads = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(e1.Id, e1.PatternId!.Value), new PatternTerm(High));
        e2 = e2 with { Validation = Cmp(P(Close), ">", reads) };
        document = document.ReplaceStep(e2);
        return (document, e1, e2, start);
    }

    [Fact]
    public void PublishGroup_SavesALocalGroupLater_AsAnIndependentPreset_WithoutChangingTheConstruction()
    {
        var (free, ids, start) = WithObjects(0, 1);
        var grouped = StrategyConstructionEditor.CreatePattern(free, [C(ids[0]), C(ids[1])], new("Double", true, false), start);
        Assert.True(grouped.Succeeded, string.Join(" ", grouped.Problems));
        var pattern = grouped.Document;
        var groupId = grouped.Created!.Value.Id;
        string before = Json(pattern);
        var published = StrategyConstructionEditor.PublishGroup(pattern, groupId, NoPatterns, Presets);
        Assert.True(published.Succeeded);
        Assert.Equal(before, Json(published.Document));
        Assert.Equal("Double", published.PatternPreset!.Name);
        Assert.NotEqual(pattern.Space.Group(groupId)!.Members[0].Id, published.PatternPreset.Sequence.Id);
        Assert.Null(published.StrategyPreset);

        var (document, e1, e2, steps) = TwoSteps();
        var local = StrategyConstructionEditor.CreateStrategy(document, [StrategyElementRef.Step(e1.Id), StrategyElementRef.Step(e2.Id)],
            new("Cassure", true, false), NoPatterns, Presets, steps);
        var strategy = StrategyConstructionEditor.PublishGroup(local.Document, local.Created!.Value.Id, NoPatterns, Presets);
        Assert.True(strategy.Succeeded, string.Join(" ", strategy.Problems));
        Assert.Equal(("Cassure", StrategyConstructionKind.Strategy), (strategy.StrategyPreset!.Name, strategy.StrategyPreset.Kind));
        Assert.Empty(strategy.StrategyPreset.Steps.Select(s => s.Id).Intersect(local.Document.Steps.Select(s => s.Id)));

        // A strategy group that cannot run is refused with its diagnostic; anything but a group is refused.
        var broken = local.Document.ReplaceStep(local.Document.Steps[1] with { Validation = Cmp(P(Close), ">", StrategyTerm.AtOccurrence(StrategyTerm.FromStep(Guid.NewGuid(), Guid.NewGuid()), new PatternTerm(High))) });
        var refused = StrategyConstructionEditor.PublishGroup(broken, local.Created!.Value.Id, NoPatterns, Presets);
        Assert.False(refused.Succeeded);
        Assert.All(refused.Problems, p => Assert.StartsWith("Preset non exécutable", p));
        Assert.Same(broken, refused.Document);
        Assert.False(StrategyConstructionEditor.PublishGroup(document, Guid.NewGuid(), NoPatterns, Presets).Succeeded);
    }

    [Fact]
    public void CreateStrategy_RegroupOnly_SaveOnly_Both_AndNeither()
    {
        var (document, e1, e2, start) = TwoSteps();
        var steps = new[] { StrategyElementRef.Step(e2.Id), StrategyElementRef.Step(e1.Id) };
        string before = Json(document);

        var local = StrategyConstructionEditor.CreateStrategy(document, steps, new("Cassure", true, false), NoPatterns, Presets, start);
        Assert.True(local.Succeeded, string.Join(" ", local.Problems));
        Assert.Null(local.StrategyPreset);
        var group = local.Document.Space.Group(local.Created!.Value.Id)!;
        Assert.Equal([StrategyElementRef.Step(e1.Id), StrategyElementRef.Step(e2.Id)], group.Members); // Execution order kept.
        Assert.Equal(["E1", "E2"], StrategyConstructionEditor.Extract(local.Document, group.Id)!.Steps.Select(s => s.Name));

        var preset = StrategyConstructionEditor.CreateStrategy(document, steps, new("Cassure", false, true), NoPatterns, Presets, start);
        Assert.True(preset.Succeeded, string.Join(" ", preset.Problems));
        Assert.Equal(before, Json(preset.Document));
        var saved = preset.StrategyPreset!;
        Assert.Equal((StrategyConstructionKind.Strategy, "Cassure"), (saved.Kind, saved.Name));
        Assert.NotEqual(document.Id, saved.Id);
        Assert.Empty(saved.Steps.Select(s => s.Id).Intersect(document.Steps.Select(s => s.Id))); // Independent identifiers.
        Assert.Null(saved.Workspace);
        Assert.Empty(saved.Diagnose(NoPatterns, Presets));
        // The reference between the two steps follows the new identifiers.
        var read = saved.Steps[1].Validation.Comparisons().Single().Right.Nodes().First(n => n.Occurrence != null).Occurrence!;
        Assert.Equal(saved.Steps[0].Id, read.StepId);

        var both = StrategyConstructionEditor.CreateStrategy(document, steps, new("Cassure", true, true), NoPatterns, Presets, start);
        Assert.NotNull(both.StrategyPreset);
        Assert.NotNull(both.Created);
        Assert.False(StrategyConstructionEditor.CreateStrategy(document, steps, new("Cassure", false, false), NoPatterns, Presets, start).Succeeded);
    }

    [Fact]
    public void AMissingDependency_IsNamed_RefusesTheCreation_AndCanBeIncludedExplicitly()
    {
        var (document, e1, e2, start) = TwoSteps();
        var only = new[] { StrategyElementRef.Step(e2.Id) };
        var dependency = Assert.Single(StrategyConstructionEditor.Dependencies(document, only));
        Assert.Equal(StrategyElementRef.Step(e1.Id), dependency.Missing);
        Assert.Contains("E1", dependency.Reason);

        var refused = StrategyConstructionEditor.CreateStrategy(document, only, new("S", true, true), NoPatterns, Presets, start);
        Assert.False(refused.Succeeded);
        Assert.Contains(refused.Problems, p => p.Contains("Dépendance manquante") && p.Contains("E1"));
        Assert.Same(document, refused.Document);

        var completed = StrategyConstructionEditor.IncludeDependencies(document, only);
        Assert.Contains(StrategyElementRef.Step(e1.Id), completed);
        Assert.True(StrategyConstructionEditor.CreateStrategy(document, completed, new("S", true, true), NoPatterns, Presets, start).Succeeded);

        // A comparison needs its step; a selected step brings its comparisons and candles.
        var comparison = StrategyElementRef.Comparison(e2.Validation.Nodes().First(n => n.Comparison != null).Id, e2.Id);
        Assert.Contains(StrategyConstructionEditor.Dependencies(document, [comparison]), d => d.Missing == StrategyElementRef.Step(e2.Id));
        var expanded = StrategyConstructionEditor.Expand(document, [StrategyElementRef.Step(e2.Id)]);
        Assert.Contains(comparison, expanded);
        Assert.Contains(C(e2.PatternId!.Value), expanded);

        // The position needs the steps it reads.
        var plan = new StrategyPositionPlan(StrategyDirection.Long, StrategyEntryKind.MarketNextOpen, null,
            StrategyTerm.AtOccurrence(StrategyTerm.FromStep(e1.Id, e1.PatternId!.Value), new PatternTerm(Low)), null, 2);
        var withPosition = document with { Position = plan };
        Assert.Contains(StrategyConstructionEditor.Dependencies(withPosition, [StrategyElementRef.Position, StrategyElementRef.Step(e2.Id)]),
            d => d.Missing == StrategyElementRef.Step(e1.Id));
    }

    [Fact]
    public void FreeCandlesAreNotSteps_UnlessTheUserChoosesOneStepPerObject()
    {
        var (document, objects, start) = WithObjects(0, 1);
        var selection = new[] { C(objects[1]), C(objects[0]) };
        var refused = StrategyConstructionEditor.CreateStrategy(document, selection, new("S", true, false), NoPatterns, Presets, start);
        Assert.False(refused.Succeeded);
        Assert.Contains("ne sont pas des étapes", refused.Problems.Single());

        var structured = StrategyConstructionEditor.CreateStrategy(document, selection, new("S", true, false), NoPatterns, Presets, start,
            structureObjects: true);
        Assert.True(structured.Succeeded, string.Join(" ", structured.Problems));
        Assert.Equal(["Objet 1", "Objet 2"], structured.Document.Steps.Select(s => s.Name)); // Time order.
        Assert.All(structured.Document.Steps, s => Assert.True(s.Validation.IsEmpty));
        Assert.Empty(structured.Document.Space.ObjectList);

        var presetOnly = StrategyConstructionEditor.CreateStrategy(document, selection, new("Copie", false, true),
            NoPatterns, Presets, start, structureObjects: true);
        Assert.True(presetOnly.Succeeded, string.Join(" ", presetOnly.Problems));
        Assert.Equal(2, presetOnly.StrategyPreset!.Steps.Length);
        Assert.Same(document, presetOnly.Document);
    }

    // ───────────── duplication and deletion ─────────────

    [Fact]
    public void DuplicatingGroups_GivesNewIdentifiers_RemapsInternalReferences_AndLeavesTheOriginal()
    {
        var (document, objects, start) = WithObjects(0, 0);
        var pattern = StrategyConstructionEditor.CreatePattern(document, [C(objects[0]), C(objects[1])], new("Paire", true, false), start);
        var copy = StrategyConstructionEditor.Duplicate(pattern.Document, pattern.Created!.Value, out var map);
        Assert.True(copy.Succeeded);
        var original = pattern.Document.Space.Group(pattern.Created!.Value.Id)!;
        var duplicate = copy.Document.Space.Group(copy.Created!.Value.Id)!;
        Assert.NotEqual(original.Members[0], duplicate.Members[0]);
        var copied = Pattern(copy.Document, duplicate.Members[0].Id);
        Assert.Equal(copied.Sequence.Candles.Select(c => c.Id), duplicate.PartList.SelectMany(p => p.Candles));
        Assert.Equal(Json(pattern.Document with { Workspace = null, LocalPatterns = default }),
            Json(copy.Document with { Workspace = null, LocalPatterns = default }));
        Assert.Empty(copy.Document.Space.Problems(copy.Document));
        // The copy can itself be dissociated.
        Assert.True(StrategyConstructionEditor.Dissociate(copy.Document, copy.Created!.Value).Succeeded);

        var (steps, e1, e2, s) = TwoSteps();
        var strategy = StrategyConstructionEditor.CreateStrategy(steps, [StrategyElementRef.Step(e1.Id), StrategyElementRef.Step(e2.Id)],
            new("S", true, false), NoPatterns, Presets, s);
        var twin = StrategyConstructionEditor.Duplicate(strategy.Document, strategy.Created!.Value, out var ids);
        Assert.True(twin.Succeeded);
        Assert.Equal(4, twin.Document.Steps.Length);
        var e2Copy = twin.Document.Steps.Single(x => x.Id == ids[e2.Id]);
        var read = e2Copy.Validation.Comparisons().Single().Right.Nodes().First(n => n.Occurrence != null).Occurrence!;
        Assert.Equal((ids[e1.Id], ids[e1.PatternId!.Value]), (read.StepId, read.PatternId));
        Assert.Empty(twin.Document.Diagnose(NoPatterns, Presets));
    }

    [Fact]
    public void Deleting_RemovesTheElementAndItsContents_AndReferencesToADeletedStepAreReportedNotRewritten()
    {
        var (document, e1, e2, start) = TwoSteps();
        var strategy = StrategyConstructionEditor.CreateStrategy(document, [StrategyElementRef.Step(e1.Id), StrategyElementRef.Step(e2.Id)],
            new("S", true, false), NoPatterns, Presets, start).Document;

        var withoutE1 = StrategyConstructionEditor.Delete(strategy, [StrategyElementRef.Step(e1.Id)]).Document;
        Assert.Equal(["E2"], withoutE1.Steps.Select(s => s.Name));
        Assert.Equal(e2.Validation, withoutE1.Steps[0].Validation); // Never rewritten.
        Assert.Contains(withoutE1.Diagnose(NoPatterns, Presets), d => d.StepId == e2.Id);
        // E2 still reads E1's pattern: its local pattern is kept (never removed while referenced).
        Assert.Contains(withoutE1.Locals, l => l.Id == e1.PatternId);
        Assert.Equal([StrategyElementRef.Step(e2.Id)], withoutE1.Space.GroupList.Single().Members);

        var comparison = StrategyElementRef.Comparison(e2.Validation.Nodes().First(n => n.Comparison != null).Id, e2.Id);
        Assert.True(StrategyConstructionEditor.Delete(strategy, [comparison]).Document.Steps[1].Validation.IsEmpty);

        var group = strategy.Space.GroupList.Single();
        var emptied = StrategyConstructionEditor.Delete(strategy, [StrategyElementRef.Group(group.Id)]).Document;
        Assert.Empty(emptied.Steps);
        Assert.Empty(emptied.Space.GroupList);
        Assert.Empty(emptied.Locals);
    }

    [Fact]
    public void TheSelection_DropsWhatNoLongerExists()
    {
        var (document, objects, _) = WithObjects(0, 0);
        var selection = new StrategySelection([C(objects[0]), C(objects[1])]);
        var deleted = StrategyConstructionEditor.Delete(document, [C(objects[0])]).Document;
        Assert.Equal([C(objects[1])], selection.Prune(deleted).Items);
    }

    // ───────────── comparisons ─────────────

    [Theory]
    [InlineData(">", "<")]
    [InlineData(">=", "<=")]
    [InlineData("<", ">")]
    [InlineData("<=", ">=")]
    [InlineData("==", "==")]
    [InlineData("!=", "!=")]
    public void SwappingOperands_MirrorsTheOperator_AndKeepsTheMeaning(string op, string mirrored)
    {
        var comparison = new StrategyComparison(P(Close), op, StrategyTerm.Const(100));
        var swapped = StrategyComparisonEditing.Swap(comparison);
        Assert.Equal((StrategyTerm.Const(100), mirrored, P(Close)), (swapped.Left, swapped.Operator, swapped.Right));
        Assert.Equal(comparison, StrategyComparisonEditing.Swap(swapped));
        foreach (var (l, r) in new[] { (99m, 100m), (100m, 100m), (101m, 100m) })
            Assert.Equal(StrategyScenario.Compare(l, op, r), StrategyScenario.Compare(r, mirrored, l));
    }

    [Fact]
    public void ReplacingOneComparison_KeepsTheAndOrNotStructure()
    {
        var a = Cmp(P(Close), ">", StrategyTerm.Const(1));
        var b = Cmp(P(Open), "<", StrategyTerm.Const(2));
        var root = StrategyCondition.All(StrategyCondition.Any(a, b.Not()), CloseAbove(3));
        var changed = root.Replace(a with { Comparison = StrategyComparisonEditing.Swap(a.Comparison!) });
        Assert.Equal(root.Nodes().Select(n => (n.Id, n.UseOr, n.Negated)), changed.Nodes().Select(n => (n.Id, n.UseOr, n.Negated)));
        Assert.Equal("<", changed.Nodes().Single(n => n.Id == a.Id).Comparison!.Operator);
    }
}
