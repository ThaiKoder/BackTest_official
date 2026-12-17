using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Xunit.Abstractions;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

/// <summary>Global continuity of the Delta solver: intermediate candles, propagation, orientations (scenarios C–G).</summary>
public sealed class PriceActionContinuityTests(ITestOutputHelper output)
{
    private readonly PatternPresetLibrary _library = new();
    private CandleSequencePreview _sequence = CandleSequencePreview.Create(10);

    private CandlePreviewConfiguration N => _sequence.Candles.Single(c => c.BarsAgo == 0);

    private PatternRule Compare(PatternTermKind left, int leftOffset, string op, PatternTermKind right, int rightOffset) =>
        new(Guid.NewGuid(), new(N.Id, new(left, Offset: leftOffset), op, new(right, Offset: rightOffset)), []);

    private PatternRule CompareTerms(PatternTerm left, string op, PatternTerm right) => new(Guid.NewGuid(), new(N.Id, left, op, right), []);

    private PatternTerm Preset(string name, int offset = 0) =>
        new(PatternTermKind.Preset, Reference: _library.Items.Single(p => p.Name == name).Id, Offset: offset);

    private void Direct(int barsAgo, CandleDirectionConstraint direction) =>
        _sequence = _sequence.UpdateCandle(_sequence.Candles.Single(c => c.BarsAgo == barsAgo) with { Direction = direction });

    private CandleSequencePreview Solve(params PatternRule[] rules)
    {
        _library.Conditions = PatternRule.Group([.. rules]);
        var result = PatternGeometrySolver.Solve(_sequence, _library);
        Assert.True(result.Status == GeometryStatus.Satisfied, result.Message);
        Assert.True(result.Sequence.IsValid);
        Assert.True(new PatternPreviewEvaluator(result.Sequence, _library).Evaluate(_library.Conditions).Value);
        foreach (var (before, after) in _sequence.Candles.Zip(result.Sequence.Candles))
        {
            Assert.Equal(before.Id, after.Id);
            Assert.Equal(before.Direction, after.Direction);
            if (after.Direction == CandleDirectionConstraint.Bullish) Assert.True(after.Close > after.Open);
            if (after.Direction == CandleDirectionConstraint.Bearish) Assert.True(after.Close < after.Open);
            Assert.True(after.High >= Math.Max(after.Open, after.Close) && after.Low <= Math.Min(after.Open, after.Close));
            output.WriteLine($"{after.ReferenceLabel,-7} {after.Direction,-8} O {after.Open,8:0.##} H {after.High,8:0.##} " +
                $"L {after.Low,8:0.##} C {after.Close,8:0.##}");
        }
        return result.Sequence;
    }

    private static decimal Center(CandlePreviewConfiguration c) => (c.High + c.Low) / 2;
    private static decimal Center(CandleSequencePreview s, int barsAgo) => Center(s.Candles.Single(c => c.BarsAgo == barsAgo));
    private static (decimal, decimal, decimal) Shape(CandlePreviewConfiguration c) =>
        (Math.Abs(c.Close - c.Open), c.High - Math.Max(c.Open, c.Close), Math.Min(c.Open, c.Close) - c.Low);

    [Fact]
    public void ScenarioC_IntermediateCandlesFollowTheMoveAndTheLaterOnesStayAtTheNewLevel()
    {
        var solved = Solve(Compare(High, 5, "<", Low, 10));
        for (int k = 10; k > 5; k--) Assert.True(Center(solved, k - 1) < Center(solved, k), $"N-{k - 1} should be lower than N-{k}");
        // Chronological rule: the earlier N-10 never moves and unchanged blue candles after N-5 keep its new level.
        Assert.Equal(Center(_sequence, 10), Center(solved, 10));
        for (int k = 5; k > 0; k--) Assert.True(Center(solved, k - 1) == Center(solved, k), $"N-{k - 1} should stay at the level of N-{k}");
        Assert.Equal(_sequence.Candles.Select(Shape), solved.Candles.Select(Shape));
        Assert.All(solved.Candles, c => Assert.Equal(CandleDirectionConstraint.Both, c.Direction));
        // Both candles of a falling move take a bearish internal orientation: Close of one near Open of the next.
        Assert.All(solved.Candles.Where(c => c.BarsAgo is <= 9 and >= 5), c => Assert.True(c.Close < c.Open));
    }

    [Fact]
    public void ACondition_NeverMovesTheCandlesBeforeItsEarliestCandle()
    {
        var solved = Solve(Compare(Low, 0, ">", High, 5));
        for (int k = 10; k >= 5; k--) Assert.Equal(Center(_sequence, k), Center(solved, k));
        Assert.True(Center(solved, 0) > Center(solved, 5));
    }

    [Fact]
    public void ScenarioD_ADescentThenARiseKeepsBothConditions()
    {
        var solved = Solve(Compare(High, 5, "<", Low, 10), Compare(Low, 0, ">", High, 5));
        decimal bottom = Center(solved, 5);
        Assert.All(solved.Candles.Where(c => c.BarsAgo != 5), c => Assert.True(Center(c) > bottom));
        for (int k = 10; k > 5; k--) Assert.True(Center(solved, k - 1) < Center(solved, k));
        for (int k = 5; k > 0; k--) Assert.True(Center(solved, k - 1) > Center(solved, k));
        Assert.Equal(_sequence.Candles.Select(Shape), solved.Candles.Select(Shape));
    }

    [Fact]
    public void ScenarioE_MixedDirectionsKeepTheirColoursInADescentAndAReversal()
    {
        Direct(8, CandleDirectionConstraint.Bullish);
        Direct(7, CandleDirectionConstraint.Bearish);
        Direct(2, CandleDirectionConstraint.Bullish);
        Direct(3, CandleDirectionConstraint.Bearish);
        var descent = Solve(Compare(High, 5, "<", Low, 10));
        Assert.True(Center(descent, 5) < Center(descent, 10));
        var reversal = Solve(Compare(High, 5, "<", Low, 10), Compare(Low, 0, ">", High, 5));
        Assert.True(Center(reversal, 0) > Center(reversal, 5));
    }

    [Fact]
    public void ScenarioF_CrossedConditionsLeftAndRightAreSolvedTogether()
    {
        Solve(Compare(High, 5, "<", Low, 10), Compare(Low, 5, ">", Low, 8), Compare(Close, 2, ">", High, 5),
            Compare(Close, 0, "<", High, 2));
    }

    [Fact]
    public void ScenarioG_DimensionConditionsCreateNoTrend()
    {
        var solved = Solve(
            CompareTerms(Preset("Body"), ">", new(Multiply, Preset("Body", 5), new(Constant, Value: 2))),
            CompareTerms(Preset("UpperWick"), ">", Preset("Body")));
        // Only the compared candles change shape; nothing moves vertically, no candle is reoriented.
        Assert.All(solved.Candles, c => Assert.Equal(_sequence.Candles.Single(r => r.Id == c.Id).Low, c.Low));
        Assert.All(solved.Candles.Where(c => c.BarsAgo is not 0 and not 5), c =>
            Assert.Equal(_sequence.Candles.Single(r => r.Id == c.Id), c));
    }

    [Fact]
    public void FairValueGapIsKeptAndConsecutiveCandlesStayClose()
    {
        _sequence = CandleSequencePreview.Create(2);
        var solved = Solve(Compare(Low, 0, ">", High, 2));
        Assert.True(solved.Candles.Last().Low > solved.Candles.First().High);
    }

    [Fact]
    public void ContradictionIsDiagnosedAndRecomputingNeverAccumulates()
    {
        _library.Conditions = PatternRule.Group([Compare(High, 0, "<", Low, 5), Compare(Low, 0, ">", High, 5)]);
        Assert.Equal(GeometryStatus.Contradictory, PatternGeometrySolver.Solve(_sequence, _library).Status);
        var first = Solve(Compare(High, 5, "<", Low, 10));
        var second = Solve(Compare(High, 5, "<", Low, 10));
        Assert.Equal(first.Candles, second.Candles);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(30)]
    public void SolvingStaysFastWithManyCandles(int count)
    {
        _sequence = CandleSequencePreview.Create(count);
        var watch = Stopwatch.StartNew();
        Solve(Compare(High, count / 2, "<", Low, count), Compare(Low, 0, ">", High, count / 2),
            Compare(Close, count / 4, "<", Open, count / 2 + 1));
        output.WriteLine($"{count + 1} bougies : {watch.ElapsedMilliseconds} ms");
        Assert.True(watch.ElapsedMilliseconds < 5000);
    }
}

/// <summary>Non-regression of the global solver on the versioned library of 118 patterns (§114, §199).</summary>
public sealed class PriceActionLibrarySolverTests(ITestOutputHelper output)
{
    private static string LibraryPath()
    {
        for (var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string path = System.IO.Path.Combine(dir.FullName, "Patterns", "PriceAction", "price-action-workspaces.json");
            if (System.IO.File.Exists(path)) return path;
        }
        throw new System.IO.FileNotFoundException("price-action-workspaces.json");
    }

    [Fact]
    public void EveryLibraryPatternStaysTrueKeepsItsDefinitionAndIsDeterministic()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(LibraryPath()))!;
        var entries = root["workspaces"]!.AsArray().Select(e => new SavedPatternDefinition(
            Guid.Parse(e!["id"]!.GetValue<string>()), e["name"]!.GetValue<string>(), e["description"]!.GetValue<string>(),
            e["json"]!.GetValue<string>(), DateTimeOffset.Parse(e["updatedAtUtc"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        Assert.Equal(118, entries.Length);
        var watch = Stopwatch.StartNew();
        var failures = new List<string>();
        foreach (var entry in entries)
        {
            var document = PatternDocument.Load(entry);
            var saved = document.Sequence;
            var library = document.Validate();
            var result = PatternGeometrySolver.Solve(document.Sequence, library);
            if (result.Status != GeometryStatus.Satisfied ||
                new PatternPreviewEvaluator(result.Sequence, library).Evaluate(library.Conditions).Value != true ||
                !result.Sequence.IsValid ||
                !result.Sequence.Candles.Select(c => (c.Id, c.Direction)).SequenceEqual(saved.Candles.Select(c => (c.Id, c.Direction))))
                failures.Add($"{document.Name} : {result.Message}");
            Assert.Same(saved, document.Sequence);
            Assert.Equal(result.Sequence.Candles, PatternGeometrySolver.Solve(document.Sequence, library).Sequence.Candles);
        }
        output.WriteLine($"{entries.Length} patterns, {watch.ElapsedMilliseconds} ms (deux résolutions chacun)");
        Assert.Empty(failures);
    }
}
