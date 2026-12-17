using BacktestApp.Controls;
using BacktestApp.Strategy;
using DatasetToolTest.TestInfrastructure;
using System.Text.Json;
using static BacktestApp.Controls.PatternTermKind;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

/// <summary>Patterns owned by a strategy (decision Q1) and construction kinds (§14–17): model, persistence, engine.</summary>
public sealed class StrategyLocalPatternTests
{
    private static string Json(StrategyDocument strategy) => JsonSerializer.Serialize(strategy, StrategyDefinitionStore.Options);

    private static readonly decimal[] Path = [100, 101, 100.5m, 102, 101, 103, 102.5m, 104];

    [Fact]
    public void StrategiesSavedBeforeLocalPatterns_KeepTheirFileContentAndAreStrategies()
    {
        var strategy = StrategyDocument.New("Ancienne") with { Steps = [When("A", CloseAbove(100))] };
        string json = Json(strategy);
        Assert.DoesNotContain("localPatterns", json);
        Assert.DoesNotContain("construction", json);
        var read = JsonSerializer.Deserialize<StrategyDocument>(json, StrategyDefinitionStore.Options)!;
        Assert.Equal(StrategyConstructionKind.Strategy, read.Kind);
        Assert.Empty(read.Locals);
        Assert.Equal(json, Json(read));
        Assert.Empty(read.WithoutUnusedLocalPatterns().Locals);
    }

    [Fact]
    public void ALocalPattern_IsDetectedExactlyLikeTheSameSavedPattern_AndNeverReachesTheLibrary()
    {
        var pattern = Bullish("Signal");
        var step = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var shared = StrategyDocument.New("Bibliothèque") with { Steps = [step, When("Suite", CloseAbove(101))] };
        var local = shared.WithLocalPattern(pattern) with { Construction = StrategyConstructionKind.Strategy };

        Assert.Empty(local.Diagnose(new Dictionary<Guid, PatternDocument>(), new PatternPresetLibrary()));
        Assert.NotEmpty(shared.Diagnose(new Dictionary<Guid, PatternDocument>(), new PatternPresetLibrary())); // Missing pattern.

        var bars = Closes(Path);
        var withLibrary = Run(bars, shared, [pattern]);
        var withLocal = Run(bars, local, []);
        Assert.NotEmpty(withLocal.Attempts);
        Assert.Equal(JsonSerializer.Serialize(withLibrary.Attempts), JsonSerializer.Serialize(withLocal.Attempts));

        using var data = new TemporaryBinaryDataset();
        var store = new StrategyDefinitionStore(data.DirectoryPath);
        store.Save(local);
        var reloaded = Assert.Single(store.LoadAll());
        Assert.Equal(Json(local), Json(reloaded));
        Assert.Equal(StrategyConstructionKind.Strategy, reloaded.Construction);
        var resolved = reloaded.WithLocalPatterns(new Dictionary<Guid, PatternDocument>());
        Assert.Equal(pattern.Conditions.Comparisons().Count(), resolved[pattern.Sequence.Id].Conditions.Comparisons().Count());
        Assert.Empty(new PatternDefinitionStore(data.DirectoryPath).LoadAll());
    }

    [Fact]
    public void AnUnreadableLocalPattern_IsReportedAndNeverRun()
    {
        var pattern = Bullish("Signal");
        var step = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var strategy = (StrategyDocument.New("Abîmée") with { Steps = [step] }).WithLocalPattern(pattern);
        var broken = strategy with { LocalPatterns = [strategy.Locals[0] with { Json = "{" }] };
        var problems = broken.Diagnose(new Dictionary<Guid, PatternDocument>(), new PatternPresetLibrary());
        Assert.Contains(problems, p => p.Message.Contains("illisible"));
        Assert.Contains(problems, p => p.Message.Contains("introuvable"));
        Assert.Throws<InvalidOperationException>(() => Run(Closes(Path), broken, []));
    }

    [Fact]
    public void UnusedLocalPatternsAreDropped_UsedOnesKept_AndTheSameIdentifierIsReplaced()
    {
        var used = Bullish("Utilisé");
        var unused = Bullish("Inutile");
        var step = StrategyStep.New("Pattern") with { PatternId = used.Sequence.Id, Signal = StrategySignalKind.Event };
        var strategy = (StrategyDocument.New("Ménage") with { Steps = [step] }).WithLocalPattern(used).WithLocalPattern(unused);
        Assert.Equal(2, strategy.Locals.Length);
        var cleaned = strategy.WithoutUnusedLocalPatterns();
        Assert.Equal(used.Sequence.Id, Assert.Single(cleaned.Locals).Id);

        var renamed = cleaned.WithLocalPattern(used with { Name = "Renommé" });
        Assert.Equal("Renommé", Assert.Single(renamed.Locals).Name);
        Assert.Throws<InvalidDataException>(() => cleaned.WithLocalPattern(used with { Name = "" }));
    }

    [Fact]
    public void AReferenceToALocalPatternOccurrence_IsCheckedLikeAnyOccurrence()
    {
        var pattern = Bullish("Signal");
        var first = StrategyStep.New("Pattern") with { PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event };
        var high = StrategyTerm.AtOccurrence(StrategyTerm.FromStep(first.Id, pattern.Sequence.Id), new PatternTerm(High));
        var second = When("Cassure", Cmp(P(High), ">", high));
        var strategy = (StrategyDocument.New("Références") with { Steps = [first, second] }).WithLocalPattern(pattern);
        Assert.Empty(strategy.Diagnose(new Dictionary<Guid, PatternDocument>(), new PatternPresetLibrary()));
        var scenario = StrategyScenario.Build(strategy, StrategyScenarioLayout.For(strategy.Id), new Dictionary<Guid, PatternDocument>(), new PatternPresetLibrary());
        Assert.Equal(StrategyScenarioStepKind.Pattern, scenario.Step(first.Id)!.Kind);
        Assert.True(Assert.Single(scenario.Links).Holds);
        // The local pattern's rectangle is drawn and comparable like a saved pattern's (§100–104).
        var drawing = Assert.Single(scenario.Objects);
        Assert.Equal(pattern.Rectangles[0].Id, drawing.DrawingId);
        Assert.Equal(first.Id, drawing.StepId);
    }
}
