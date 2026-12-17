using BacktestApp.Controls;
using BacktestApp.Strategy;
using DatasetToolTest.TestInfrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static TestUnit_DatasetTool.BackTestApp.Strategy.StrategyRunnerTests;

namespace TestUnit_DatasetTool.BackTestApp.Strategy;

/// <summary>
/// Phase 17: configurations written before the unification (strategies, results, chart files) are read as they
/// were, behave the same and are never rewritten differently.
/// </summary>
public sealed class PriceActionCompatibilityTests
{
    // A strategy exactly as the Strategy Builder wrote it before local patterns and construction kinds.
    private const string Legacy = @"{""id"":""11111111-1111-1111-1111-111111111111"",""name"":""Ancienne"",""description"":"""",""steps"":[{""id"":""22222222-2222-2222-2222-222222222222"",""name"":""A"",""description"":"""",""patternId"":null,""mode"":""OnBarClose"",""signal"":""State"",""validation"":{""id"":""b3b33943-3173-42e8-a828-66a8302ca407"",""comparison"":{""left"":{""kind"":""Price"",""left"":null,""right"":null,""number"":0,""nanoseconds"":0,""zone"":null,""offset"":0,""price"":{""kind"":""Close"",""left"":null,""right"":null,""reference"":null,""fromN"":false,""offset"":0,""value"":0,""parameterName"":""""},""date"":null,""day"":null,""occurrence"":null,""drawingId"":null,""field"":""BarTime"",""live"":false,""extension"":""None""},""operator"":""\u003E"",""right"":{""kind"":""Constant"",""left"":null,""right"":null,""number"":100,""nanoseconds"":0,""zone"":null,""offset"":0,""price"":null,""date"":null,""day"":null,""occurrence"":null,""drawingId"":null,""field"":""BarTime"",""live"":false,""extension"":""None""}},""children"":[],""useOr"":false,""negated"":false},""invalidation"":{""id"":""59484d51-a0e8-4e9d-8ca2-4fe031bd228c"",""comparison"":null,""children"":[],""useOr"":false,""negated"":false},""timeout"":{""kind"":""Unlimited"",""value"":0},""persistent"":false,""conflict"":""InvalidationFirst""}],""position"":null,""markers"":""All""}";

    [Fact]
    public void ALegacyStrategy_IsReadAsAStrategy_KeepsItsFingerprint_AndRunsUnchanged()
    {
        var compact = new JsonSerializerOptions(StrategyDefinitionStore.Options) { WriteIndented = false };
        var strategy = JsonSerializer.Deserialize<StrategyDocument>(Legacy, StrategyDefinitionStore.Options)!;
        Assert.Equal(StrategyConstructionKind.Strategy, strategy.Kind);
        Assert.Null(strategy.Construction);
        Assert.Empty(strategy.Locals);
        Assert.Equal(Legacy, JsonSerializer.Serialize(strategy, compact));      // Written back byte for byte.

        // Results saved before the change are not reported as stale.
        string before = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            JsonSerializer.Deserialize<StrategyDocument>(Legacy, StrategyDefinitionStore.Options)!, StrategyDefinitionStore.Options))));
        Assert.Equal(before, StrategyRunResult.Fingerprint(strategy));
        var bars = Closes(99, 101, 99, 102, 98, 103);
        var runner = Run(bars, strategy, []);
        var result = StrategyRunResult.From(runner, new Dictionary<Guid, DateTimeOffset>(), Minute, DateTimeOffset.UnixEpoch);
        Assert.Null(result.Staleness(strategy, new Dictionary<Guid, DateTimeOffset>()));
        Assert.Equal(3, runner.Attempts.Count(a => a.Outcome == StrategyAttemptOutcome.Completed));

        // Through the store: loaded, saved again, identical.
        using var data = new TemporaryBinaryDataset();
        var store = new StrategyDefinitionStore(data.DirectoryPath);
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "{\"schemaVersion\":1,\"strategies\":[" + Legacy + "]}");
        var loaded = Assert.Single(store.LoadAll());
        store.Save(loaded);
        Assert.Equal(Legacy, JsonSerializer.Serialize(Assert.Single(store.LoadAll()), compact));
        Assert.Empty(new StrategyChartIndicators(store, new PatternDefinitionStore(data.DirectoryPath)).All);
    }

    [Fact]
    public void TheVersionedPatternLibrary_LoadsEntirely_AndEveryPatternIsStillAnIndicator()
    {
        string file = Path.Combine(FindRoot(), "Patterns", "PriceAction", "price-action-workspaces.json");
        using var data = new TemporaryBinaryDataset();
        var store = new PatternDefinitionStore(data.DirectoryPath);
        string target = Path.Combine(data.DirectoryPath, "Patterns", "price-action-workspaces.json");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target);
        var entries = store.LoadAll();
        Assert.Equal(118, entries.Count);
        Assert.All(entries, entry => PatternDocument.Load(entry));
        Assert.Equal(118, store.Catalog(out int invalid).Count);
        Assert.Equal(0, invalid);
        Assert.All(entries.Take(10), entry => store.LoadIndicator(entry.Id));
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Patterns", "PriceAction", "price-action-workspaces.json")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
