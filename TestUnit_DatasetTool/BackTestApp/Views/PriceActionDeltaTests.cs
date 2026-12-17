using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PriceActionDeltaTests
{
    private readonly PatternPresetLibrary _library = new();
    private CandleSequencePreview _reference = CandleSequencePreview.Create(2);

    private PatternTerm Ref(string name, int offset = 0) =>
        new(Preset, Reference: _library.Items.Single(p => p.Name == name).Id, Offset: offset);

    private PatternRule Compare(PatternTerm left, string op, PatternTerm right) =>
        new(Guid.NewGuid(), new(_reference.Candles.Last().Id, left, op, right), []);

    private CandleSequencePreview Solve(params PatternRule[] rules)
    {
        _library.Conditions = PatternRule.Group([.. rules]);
        var result = PatternGeometrySolver.Solve(_reference, _library);
        Assert.True(result.Status == GeometryStatus.Satisfied, result.Message);
        Assert.True(result.Sequence.IsValid);
        Assert.True(new PatternPreviewEvaluator(result.Sequence, _library).Evaluate(_library.Conditions).Value);
        foreach (var c in result.Sequence.Candles)
        {
            var (body, upper, lower) = Shape(c);
            Assert.Equal(c.High - c.Low, body + upper + lower);
            Assert.True(body >= 0 && upper >= 0 && lower >= 0);
        }
        return result.Sequence;
    }

    private static (decimal Body, decimal Upper, decimal Lower) Shape(CandlePreviewConfiguration c) =>
        (Math.Abs(c.Close - c.Open), c.High - Math.Max(c.Open, c.Close), Math.Min(c.Open, c.Close) - c.Low);

    [Theory]
    [InlineData(CandleDirectionConstraint.Bullish, "<")]
    [InlineData(CandleDirectionConstraint.Bearish, ">")]
    [InlineData(CandleDirectionConstraint.Bullish, "==")]
    public void TranslateOnlyTheOwner(CandleDirectionConstraint direction, string op)
    {
        foreach (var c in _reference.Candles)
            _reference = _reference.UpdateCandle(c with { Direction = direction });
        var kind = direction == CandleDirectionConstraint.Bearish ? Low : High;
        var solved = Solve(Compare(new(kind), op, new(kind, Offset: 1)));
        Assert.Equal(_reference.Candles.Take(2), solved.Candles.Take(2));
        var a = _reference.Candles.Last();
        var b = solved.Candles.Last();
        decimal dy = b.Open - a.Open;
        Assert.NotEqual(0m, dy);
        Assert.Equal((dy, dy, dy), (b.Close - a.Close, b.High - a.High, b.Low - a.Low));
        Assert.Equal(direction, b.Direction);
        if (op != "==") Assert.True(Math.Abs(b.High - solved.Candles[1].High) >= 5);
    }

    [Theory]
    [InlineData("Body", 16, 15, 15)]
    [InlineData("UpperWick", 10, 21, 15)]
    [InlineData("LowerWick", 10, 15, 21)]
    [InlineData("Range", 11.5, 17.25, 17.25)]
    public void GrowTheComparedDimensionOrScaleTheRange(string name, double body, double upper, double lower)
    {
        var solved = Solve(Compare(Ref(name), ">", Ref(name, 1)));
        Assert.Equal(((decimal)body, (decimal)upper, (decimal)lower), Shape(solved.Candles.Last()));
        Assert.Equal(_reference.Candles.Last().Open, solved.Candles.Last().Open);
        Assert.Equal(_reference.Candles.Take(2), solved.Candles.Take(2));
    }

    [Fact]
    public void IntraCandleChangesAndExactValuesPreserveIndependentDimensions()
    {
        var twice = new PatternTerm(Multiply, Ref("Body"), new(Constant, Value: 2));
        Assert.Equal((10m, 15m, 20m), Shape(Solve(Compare(Ref("LowerWick"), ">=", twice)).Candles.Last()));
        Assert.Equal((10m, 21m, 15m), Shape(Solve(Compare(Ref("UpperWick"), ">", Ref("LowerWick"))).Candles.Last()));
        Assert.Equal((0m, 15m, 15m), Shape(Solve(Compare(Ref("Body"), "==", new(Constant))).Candles.Last()));
        Assert.Equal((10m, 0m, 15m), Shape(Solve(Compare(Ref("UpperWick"), "==", new(Constant))).Candles.Last()));
        Assert.Equal((10m, 15m, 0m), Shape(Solve(Compare(Ref("LowerWick"), "==", new(Constant))).Candles.Last()));
        var tiny = Compare(Ref("UpperWick"), "==", new(Constant, Value: 0.1m));
        var exact = Compare(Ref("Body"), "==", new(Multiply, Ref("Body", 1), new(Percent, Value: 101)));
        Assert.Equal((10.1m, 0.1m, 15m), Shape(Solve(tiny, exact).Candles.Last()));
        var doji = Compare(Ref("Body"), "<=", new(Multiply, Ref("Range"), new(Percent, Value: 5)));
        var shape = Shape(Solve(doji).Candles.Last());
        Assert.True(shape.Body <= 1.58m);
        Assert.Equal((15m, 15m), (shape.Upper, shape.Lower));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void InclusionExpandsOuterBarProportionally(int outer, int inner)
    {
        var solved = Solve(Compare(new(High, Offset: outer), ">", new(High, Offset: inner)),
            Compare(new(Low, Offset: outer), "<", new(Low, Offset: inner)));
        var big = solved.Candles.Single(c => c.BarsAgo == outer);
        var small = solved.Candles.Single(c => c.BarsAgo == inner);
        Assert.Equal((10m, 15m, 15m), Shape(small));
        var original = _reference.Candles.Single(c => c.BarsAgo == inner);
        if (inner > outer) Assert.Equal(original, small); // An older inner candle stays in place.
        else Assert.Equal(original with { Open = small.Open, High = small.High, Low = small.Low, Close = small.Close },
            small); // The more recent side of the comparison moves; the older outer candle keeps its base.
        if (outer > inner) Assert.Equal(_reference.Candles.Single(c => c.BarsAgo == outer).Open, big.Open);
        Assert.Equal((13m, 19.5m, 19.5m), Shape(big));
        Assert.True(big.High - small.High >= 5 && small.Low - big.Low >= 5);
    }

    [Fact]
    public void BodyEngulfingAndGapPreserveWicks()
    {
        var engulf = Solve(Compare(Ref("BodyHigh"), ">", Ref("BodyHigh", 1)),
            Compare(Ref("BodyLow"), "<", Ref("BodyLow", 1)));
        Assert.Equal((22m, 15m, 15m), Shape(engulf.Candles.Last()));
        Assert.Equal((10m, 15m, 15m), Shape(engulf.Candles[1]));
        Assert.Equal(_reference.Candles[1], engulf.Candles[1]);
        var gap = Solve(Compare(new(Low), ">", new(High, Offset: 2)));
        Assert.True(gap.Candles.Last().Low >= gap.Candles.First().High + 5);
        Assert.Equal(_reference.Candles.Select(Shape), gap.Candles.Select(Shape));
    }

    [Fact]
    public void MultipleDeltasHistoricalReferencesAndRepeatedEdits()
    {
        _reference = CandleSequencePreview.Create(7);
        var rules = new[]
        {
            Compare(new(High), "<", new(High, Offset: 1)),
            Compare(Ref("Body"), ">", Ref("Body", 1)),
            Compare(Ref("LowerWick"), ">=", new(Multiply, Ref("Body"), new(Constant, Value: 2)))
        };
        var first = Solve(rules);
        Assert.Equal((16m, 15m, 32m), Shape(first.Candles.Last()));
        Assert.Equal((10m, 15m, 15m), Shape(first.Candles[^2]));
        for (int i = 0; i < 3; i++)
        {
            // High(N-2) < High(N-7): N-7 stays, N-6 … N move down together.
            var history = Solve(Compare(new(High, Offset: 2), "<", new(High, Offset: 7)));
            Assert.Equal(_reference.Candles.Select(Shape), history.Candles.Select(Shape));
            Assert.Equal(_reference.Candles[0], history.Candles[0]);
            AssertBlock(history, 7, down: true);
            Assert.Equal(first.Candles, Solve(rules).Candles);
            Assert.Same(_reference, Solve());
        }
    }

    /// <summary>
    /// Candles from <paramref name="older"/> back stay in place; the more recent blue candles keep their shape and
    /// move together by one DeltaY in the expected direction; Bullish and Bearish candles do not move.
    /// </summary>
    private void AssertBlock(CandleSequencePreview solved, int older, bool down)
    {
        var moves = new System.Collections.Generic.List<decimal>();
        foreach (var (before, after) in _reference.Candles.Zip(solved.Candles))
        {
            Assert.Equal(before.BarsAgo, after.BarsAgo);
            if (before.BarsAgo >= older || before.Direction != CandleDirectionConstraint.Both)
            {
                Assert.Equal(before, after);
                continue;
            }
            decimal dy = after.Low - before.Low;
            Assert.Equal((dy, dy, dy), (after.Open - before.Open, after.High - before.High, after.Close - before.Close));
            moves.Add(dy);
        }
        Assert.NotEmpty(moves);
        Assert.All(moves, dy => Assert.Equal(moves[0], dy));
        Assert.True(down ? moves[0] < 0 : moves[0] > 0);
    }

    [Theory]
    [InlineData("<")]
    [InlineData("<=")]
    [InlineData("==")]
    public void AComparisonBetweenTwoCandlesMovesTheMoreRecentBlueCandlesTogether(string op)
    {
        // High(N-1) < Low(N-5): N-4 … N go down by one DeltaY, N-5 and N-6 stay.
        _reference = CandleSequencePreview.Create(6);
        var solved = Solve(Compare(new(High, Offset: 1), op, new(Low, Offset: 5)));
        Assert.Equal(_reference.Candles.Select(Shape), solved.Candles.Select(Shape));
        AssertBlock(solved, 5, down: true);
        Assert.Equal(solved.Candles, Solve(Compare(new(High, Offset: 1), op, new(Low, Offset: 5))).Candles); // Deterministic.
    }

    [Fact]
    public void TheBlockFollowsTheOperatorAndOnlyBlueCandlesMove()
    {
        // Low(N) > High(N-3): N-2 … N go up.
        _reference = CandleSequencePreview.Create(4);
        AssertBlock(Solve(Compare(new(Low), ">", new(High, Offset: 3))), 3, down: false);

        // A Bullish N-3 inside the block keeps its place; the blue candles around it move.
        _reference = CandleSequencePreview.Create(6);
        var green = _reference.Candles.Single(c => c.BarsAgo == 3);
        _reference = _reference.UpdateCandle(green with { Direction = CandleDirectionConstraint.Bullish });
        AssertBlock(Solve(Compare(new(High, Offset: 1), "<", new(Low, Offset: 5))), 5, down: true);
    }

    [Fact]
    public void BlockMovesCombineWithTheOtherComparisons()
    {
        // High(N-1) < Low(N-5) AND High(N) < Low(N-1): a staircase, N-5 and before untouched.
        _reference = CandleSequencePreview.Create(6);
        var solved = Solve(Compare(new(High, Offset: 1), "<", new(Low, Offset: 5)),
            Compare(new(High), "<", new(Low, Offset: 1)));
        Assert.Equal(_reference.Candles.Select(Shape), solved.Candles.Select(Shape));
        decimal Move(int bar) => solved.Candles.Single(c => c.BarsAgo == bar).Low - _reference.Candles.Single(c => c.BarsAgo == bar).Low;
        Assert.Equal((0m, 0m), (Move(6), Move(5)));
        Assert.True(Move(4) < 0);
        Assert.Equal([Move(4), Move(4), Move(4)], new[] { Move(3), Move(2), Move(1) });
        Assert.True(Move(0) < Move(1));
    }

    [Fact]
    public void VisibilityCanImproveAnAlreadyTrueRelationButCannotOverrideEquality()
    {
        var current = _reference.Candles.Last();
        _reference = _reference with { Candles = [.. _reference.Candles.Take(2), current with { High = 70.000001m }] };
        var strict = Compare(new(High), ">", new(High, Offset: 1));
        var exact = Compare(new(High), "==", new(Add, new(High, Offset: 1), new(Constant, Value: 0.000001m)));
        Assert.True(Solve(strict).Candles.Last().High >= 75);
        Assert.Same(_reference, Solve(strict, exact));
        Assert.Same(_reference, Solve(Compare(new(High), ">=", new(High, Offset: 1))));
    }

    [AvaloniaFact]
    public void ZoomAndPanKeepTheSolvedPricesAndRenderedSeparation()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var window = new Window { Content = builder, Width = 900, Height = 600 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            builder.Test_SetPreviousCandleCount(2);
            _reference = builder.Sequence;
            builder.ApplySettings(_reference.Candles.Last(), PatternRule.Group([
                Compare(new(Low), ">", new(High, Offset: 2))]));
            var solved = builder.Sequence;
            var chart = builder.GetLogicalDescendants().OfType<PriceActionCandleSequenceControl>().Single();
            Assert.True(chart.Test_Geometries.First().HighY - chart.Test_Geometries.Last().LowY >= 5);
            builder.Test_SetNavigation(1.5, new Vector(150, 100));
            Dispatcher.UIThread.RunJobs();
            Assert.Same(solved, builder.Sequence);
            Assert.Equal(_reference.Candles.Select(Shape), solved.Candles.Select(Shape));
        }
        finally { window.Close(); }
    }

    [Fact]
    public void TightRelationDoesNotHideAnotherVisibleChange()
    {
        var result = Solve(Compare(new(High), ">", new(High, Offset: 1)),
            Compare(new(High), "==", new(Add, new(High, Offset: 1), new(Constant, Value: 0.000001m))),
            Compare(Ref("Body"), ">", Ref("Body", 1)));
        Assert.Equal(0.000001m, result.Candles.Last().High - result.Candles[^2].High);
        Assert.Equal((16m, 15m, 15m), Shape(result.Candles.Last()));
    }

    [Fact]
    public void ScalingAFormulaDoesNotCauseUnboundedGrowth()
    {
        var scaled = new PatternTerm(Multiply, Ref("Body"), new(Constant, Value: 0.001m));
        var solved = Solve(Compare(scaled, ">", new(Constant, Value: 0.01m)));
        Assert.InRange(Shape(solved.Candles.Last()).Body, 15m, 25m);
    }

    [Fact]
    public void EditedPresetsFollowTheirExpressionAndBothCanChangeOrientation()
    {
        var body = _library.Items.Single(p => p.Name == "Body");
        _library.Save(body with { Expression = Ref("UpperWick") });
        var solved = Solve(Compare(Ref("Body"), ">", Ref("Body", 1)));
        Assert.Equal((10m, 21m, 15m), Shape(solved.Candles.Last()));
        var reversed = Solve(Compare(new(Open), ">", new(Close))).Candles.Last();
        Assert.Equal((55m, 45m), (reversed.Open, reversed.Close));
        Assert.Equal(CandleDirectionConstraint.Both, reversed.Direction);
    }

    [Fact]
    public void FlatAndWicklessCandlesCanGainOneExplicitDimension()
    {
        var current = _reference.Candles.Last() with { Open = 50, High = 50, Low = 50, Close = 50 };
        _reference = _reference with { Candles = [.. _reference.Candles.Take(2), current] };
        var solved = Solve(Compare(Ref("UpperWick"), "==", new(Constant, Value: 0.1m)));
        Assert.Equal((0m, 0.1m, 0m), Shape(solved.Candles.Last()));
        Assert.Same(_reference, Solve(Compare(Ref("Range"), "==", new(Constant))));
    }
}
