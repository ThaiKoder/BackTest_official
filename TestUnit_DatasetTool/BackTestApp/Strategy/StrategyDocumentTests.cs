using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using System.Text.Json;
using static BacktestApp.Controls.PatternTermKind;
using F = BacktestApp.Strategy.StrategyObjectField;
using STK = BacktestApp.Strategy.StrategyTermKind;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

public sealed class StrategyDocumentTests
{
    private static PatternDocument Pattern(string name, bool line = false)
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var n = doc.Sequence.Candles.Single().Id;
        var rule = PatternRule.Group([new(Guid.NewGuid(), new(n, new(Close), ">", new(Open)), [])]);
        var drawing = new PatternRectangle(Guid.NewGuid(), line ? RectangleAnchors.Top : RectangleAnchors.Left, 0, 1,
            new(n, CandleCharacteristic.High), new(line ? Guid.Empty : n, CandleCharacteristic.Low));
        if (line) drawing = drawing with { Options = new() { Kind = PatternDrawingKind.HorizontalLine, Style = new(ShowFill: false) } };
        return doc with { Name = name, Conditions = rule, Sequence = PatternDocument.Link(doc.Sequence, rule), Rectangles = [drawing] };
    }

    private static StrategyCondition Cmp(StrategyTerm left, string op, StrategyTerm right) =>
        StrategyCondition.Leaf(new StrategyComparison(left, op, right));

    // Session window 09:30 → 11:00 New York, then a FVG-like pattern, then a return into its zone.
    private static (StrategyDocument Strategy, Dictionary<Guid, PatternDocument> Patterns) Sample()
    {
        var zone = Pattern("Zone");
        var patterns = new Dictionary<Guid, PatternDocument> { [zone.Sequence.Id] = zone };
        var clock = StrategyTerm.Read(STK.TimeOfDayOf, StrategyTerm.CloseOf(), StrategyTime.NewYork);
        var session = StrategyStep.New("Séance") with
        {
            Validation = StrategyCondition.All(
                Cmp(clock, ">=", StrategyTerm.Clock(9, 30, StrategyTime.NewYork)),
                Cmp(clock, "<", StrategyTerm.Clock(11, 0, StrategyTime.NewYork))),
            Persistent = true
        };
        var detection = StrategyStep.New("Détection") with
        {
            PatternId = zone.Sequence.Id, Signal = StrategySignalKind.Event,
            Timeout = new(StrategyTimeoutKind.Duration, 30 * 60_000_000_000L)
        };
        var retained = StrategyTerm.FromStep(detection.Id, zone.Sequence.Id);
        var drawing = zone.Rectangles[0].Id;
        var retest = StrategyStep.New("Retour") with
        {
            Validation = Cmp(StrategyTerm.Of(new PatternTerm(Low)), "<=", StrategyTerm.Object(retained, drawing, F.Top)),
            Invalidation = Cmp(StrategyTerm.Of(new PatternTerm(Close)), "<", StrategyTerm.Binary(STK.Subtract,
                StrategyTerm.Object(retained, drawing, F.Bottom),
                StrategyTerm.Binary(STK.Multiply, StrategyTerm.Const(10), new StrategyTerm(STK.TickSize)))),
            Timeout = new(StrategyTimeoutKind.Bars, 10)
        };
        var strategy = StrategyDocument.New("Retour en zone") with { Steps = [session, detection, retest] };
        return (strategy, patterns);
    }

    [Fact]
    public void ValidStrategy_HasNoDiagnostic_AndListsItsPatterns()
    {
        var (strategy, patterns) = Sample();
        Assert.Empty(strategy.Diagnose(patterns, new PatternPresetLibrary()));
        Assert.Equal(patterns.Keys, strategy.PatternIds());
        Assert.Equal([strategy.Steps[2]], strategy.StepsReferring(strategy.Steps[1].Id));
    }

    [Fact]
    public void ReorderingAndDeletingSteps_AreReportedInsteadOfRepaired()
    {
        var (strategy, patterns) = Sample();
        var presets = new PatternPresetLibrary();
        var retest = strategy.Steps[2];

        var moved = strategy.MoveStep(retest.Id, 0);
        Assert.Equal(retest.Id, moved.Steps[0].Id);
        var diagnostics = moved.Diagnose(patterns, presets);
        Assert.NotEmpty(diagnostics);
        Assert.All(diagnostics, d => Assert.Equal(retest.Id, d.StepId));
        Assert.Contains(diagnostics, d => d.Message.Contains("placée après"));
        // Moving it back restores a valid strategy: nothing was rewritten.
        Assert.Empty(moved.MoveStep(retest.Id, 2).Diagnose(patterns, presets));

        var deleted = strategy.RemoveStep(strategy.Steps[1].Id);
        Assert.Equal(2, deleted.Steps.Length);
        Assert.Contains(deleted.Diagnose(patterns, presets), d => d.StepId == retest.Id && d.Message.Contains("supprimée"));
        Assert.Equal(strategy.Steps[1].Id, deleted.Steps[1].Validation.Comparison!.Right.Occurrence!.StepId);
    }

    [Fact]
    public void MissingPatternsDrawingsAndInvalidSettings_AreDiagnosed()
    {
        var (strategy, patterns) = Sample();
        var presets = new PatternPresetLibrary();
        string[] Messages(StrategyDocument s, IReadOnlyDictionary<Guid, PatternDocument> p) =>
            s.Diagnose(p, presets).Select(d => d.Message).ToArray();

        var withoutPatterns = Messages(strategy, new Dictionary<Guid, PatternDocument>());
        Assert.Contains(withoutPatterns, m => m.Contains("Pattern déclencheur introuvable"));
        Assert.Contains(withoutPatterns, m => m.Contains("Pattern référencé introuvable"));

        var detection = strategy.Steps[1];
        Assert.Contains(Messages(strategy.ReplaceStep(detection with { Mode = StrategyEvaluationMode.OnBarOpen }), patterns),
            m => m.Contains("confirmé à la clôture"));
        Assert.Contains(Messages(strategy.ReplaceStep(detection with { Timeout = new(StrategyTimeoutKind.Bars, 0) }), patterns),
            m => m.Contains("strictement positif"));
        var open = strategy.ReplaceStep(strategy.Steps[2] with { Mode = StrategyEvaluationMode.OnBarOpen });
        Assert.Contains(Messages(open, patterns), m => m.StartsWith("Validation ·") && m.Contains("ouverture"));
        Assert.Contains(Messages(strategy with { Name = " " }, patterns), m => m == "Nommez la stratégie.");
        Assert.Contains(Messages(strategy.AddStep(StrategyStep.New("Vide")), patterns), m => m.Contains("Ajoutez une condition"));
        Assert.Contains(Messages(StrategyDocument.New("Vide"), patterns), m => m.Contains("au moins une étape"));

        var lineOnRectangle = strategy.ReplaceStep(strategy.Steps[2] with
        {
            Invalidation = Cmp(StrategyTerm.Const(1), "==", StrategyTerm.Object(
                StrategyTerm.FromStep(detection.Id, detection.PatternId!.Value), patterns.Values.Single().Rectangles[0].Id, F.Price1))
        });
        Assert.Contains(Messages(lineOnRectangle, patterns), m => m.StartsWith("Invalidation ·") && m.Contains("ligne"));
    }

    [Fact]
    public void Duplicate_GivesNewIdentifiers_AndKeepsReferencesBetweenItsOwnSteps()
    {
        var (strategy, patterns) = Sample();
        var copy = strategy.Duplicate("Copie");
        Assert.NotEqual(strategy.Id, copy.Id);
        Assert.Equal("Copie", copy.Name);
        Assert.Empty(copy.Steps.Select(s => s.Id).Intersect(strategy.Steps.Select(s => s.Id)));
        var reference = copy.Steps[2].Validation.Comparison!.Right.Occurrence!;
        Assert.Equal(copy.Steps[1].Id, reference.StepId);
        Assert.Equal(patterns.Keys.Single(), reference.PatternId);
        Assert.Empty(copy.Diagnose(patterns, new PatternPresetLibrary()));
        Assert.Equal(strategy.Steps[2].Validation.Comparison!.Right.Occurrence!.StepId, strategy.Steps[1].Id);
    }

    [Fact]
    public void Store_RoundTripsEveryField_AndReplacesAtomically()
    {
        using var data = new TemporaryDirectory();
        var store = new StrategyDefinitionStore(data.Path);
        var (strategy, patterns) = Sample();
        var extra = StrategyStep.New("Calendrier") with
        {
            Description = "Lundi, après une date",
            Mode = StrategyEvaluationMode.OnTime,
            Signal = StrategySignalKind.Event,
            Conflict = StrategyConflictPolicy.ValidationFirst,
            Validation = StrategyCondition.Any(
                Cmp(StrategyTerm.Read(STK.DayOfWeekOf, StrategyTerm.Now(), StrategyTime.NewYork), "==", StrategyTerm.On(DayOfWeek.Monday)),
                Cmp(StrategyTerm.Read(STK.DateOf, StrategyTerm.Now(), StrategyTime.Utc), ">=",
                    StrategyTerm.OnDate(new DateOnly(2026, 3, 9), StrategyTime.Utc)).Not(),
                Cmp(StrategyTerm.Binary(STK.Subtract, StrategyTerm.Now(), StrategyTerm.StepTime(strategy.Steps[0].Id)), ">",
                    StrategyTerm.During(TimeSpan.FromMinutes(5)))),
            Invalidation = Cmp(StrategyTerm.LineAt(new(patterns.Keys.Single(), Back: 1), Guid.NewGuid(), StrategyTerm.Now(),
                live: true, extension: StrategyLineExtension.Both), ">", StrategyTerm.AtOccurrence(
                    new(patterns.Keys.Single()), new PatternTerm(High, FromN: true, Offset: 2))),
            Timeout = new(StrategyTimeoutKind.Until, StrategyTerm.At(new DateTimeOffset(2026, 3, 10, 0, 0, 0, TimeSpan.Zero)).Nanoseconds)
        };
        strategy = strategy.AddStep(extra) with { Description = "Exemple" };
        store.Save(strategy);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(store.FilePath)!, "*.tmp"));

        var loaded = Assert.Single(new StrategyDefinitionStore(data.Path).LoadAll());
        Assert.Equal(JsonSerializer.Serialize(strategy, StrategyDefinitionStore.Options),
            JsonSerializer.Serialize(loaded, StrategyDefinitionStore.Options));
        Assert.Equal(strategy.Steps.Select(s => s.Id), loaded.Steps.Select(s => s.Id));
        Assert.Equal(extra.Timeout, loaded.Steps[3].Timeout);
        Assert.Equal(strategy.Steps[2].Validation.Describe(id => id.ToString()),
            loaded.Steps[2].Validation.Describe(id => id.ToString()));
        string json = File.ReadAllText(store.FilePath);
        Assert.Contains("\"schemaVersion\": 1", json);
        Assert.Contains("\"OnBarClose\"", json);
        Assert.Contains("\"America/New_York\"", json);

        var renamed = loaded with { Name = "Renommée" };
        store.Save(renamed);
        store.Save(strategy.Duplicate("Autre"));
        Assert.Equal(["Autre", "Renommée"], store.LoadAll().Select(s => s.Name));
        Assert.True(store.Delete(renamed.Id));
        Assert.False(store.Delete(renamed.Id));
        Assert.Equal("Autre", Assert.Single(store.LoadAll()).Name);
    }

    [Fact]
    public void Store_RefusesCorruptedOrIncompatibleFiles()
    {
        using var data = new TemporaryDirectory();
        var store = new StrategyDefinitionStore(data.Path);
        Assert.Empty(store.LoadAll());
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "{\"schemaVersion\": 2, \"strategies\": []}");
        Assert.Throws<InvalidDataException>(() => store.LoadAll());
        File.WriteAllText(store.FilePath, "{\"schemaVersion\": 1, \"strategies\": [{\"id\": \"00000000-0000-0000-0000-000000000000\", \"name\": \"x\", \"description\": \"\", \"steps\": []}]}");
        Assert.Throws<InvalidDataException>(() => store.LoadAll());
        File.WriteAllText(store.FilePath, "{");
        Assert.True(StrategyDefinitionStore.IsStorageError(Record.Exception(() => store.LoadAll())!));
    }

    [Fact]
    public void LocalTimes_AreConvertedWithTheirExplicitZone_AndDaylightSavingGapsAreRefused()
    {
        Assert.Equal(StrategyTerm.At(new DateTimeOffset(2026, 3, 9, 13, 30, 0, TimeSpan.Zero)).Nanoseconds,
            StrategyTime.FromLocal(new DateTime(2026, 3, 9, 9, 30, 0), StrategyTime.NewYork));
        Assert.Equal(StrategyTerm.At(new DateTimeOffset(2026, 3, 6, 14, 30, 0, TimeSpan.Zero)).Nanoseconds,
            StrategyTime.FromLocal(new DateTime(2026, 3, 6, 9, 30, 0), StrategyTime.NewYork));
        Assert.Equal(StrategyTerm.At(new DateTimeOffset(2026, 3, 6, 9, 30, 0, TimeSpan.Zero)).Nanoseconds,
            StrategyTime.FromLocal(new DateTime(2026, 3, 6, 9, 30, 0), StrategyTime.Utc));
        Assert.Contains("inexistante", Assert.Throws<InvalidOperationException>(() =>
            StrategyTime.FromLocal(new DateTime(2026, 3, 8, 2, 30, 0), StrategyTime.NewYork)).Message);
        Assert.Contains("ambiguë", Assert.Throws<InvalidOperationException>(() =>
            StrategyTime.FromLocal(new DateTime(2026, 11, 1, 1, 30, 0), StrategyTime.NewYork)).Message);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "strategy-store-" + Guid.NewGuid().ToString("N"));
        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, true);
        }
    }
}
