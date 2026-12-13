using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PriceActionGeometryTests
{
    private readonly PatternPresetLibrary _library = new();
    private readonly CandleSequencePreview _sequence = CandleSequencePreview.Create(4);

    private PatternTerm Ref(string name, int offset = 0) =>
        new(Preset, Reference: _library.Items.Single(p => p.Name == name).Id, Offset: offset);

    private PatternRule Compare(PatternTerm left, string op, PatternTerm right) =>
        new(Guid.NewGuid(), new(_sequence.Candles.Last().Id, left, op, right), []);

    private GeometryResult Solve(params PatternRule[] rules)
    {
        _library.Conditions = PatternRule.Group([.. rules]);
        var result = PatternGeometrySolver.Solve(_sequence, _library);
        if (result.Status == GeometryStatus.Satisfied)
        {
            Assert.True(result.Sequence.IsValid);
            Assert.True(new PatternPreviewEvaluator(result.Sequence, _library).Evaluate(_library.Conditions).Value);
        }
        else Assert.Same(_sequence, result.Sequence);
        return result;
    }

    [Fact]
    public void BodyAndBothWicksAreSolvedTogetherWithoutDrift()
    {
        var result = Solve(
            Compare(Ref("Body"), "<=", new(Multiply, Ref("Range"), new(Percent, Value: 30))),
            Compare(Ref("LowerWick"), ">=", new(Multiply, Ref("Body"), new(Constant, Value: 2))),
            Compare(Ref("UpperWick"), "<=", new(Multiply, Ref("Range"), new(Percent, Value: 10))));
        Assert.Equal(GeometryStatus.Satisfied, result.Status);
        Assert.NotEqual(_sequence.Candles.Last(), result.Sequence.Candles.Last());
        Assert.Equal(result.Sequence.Candles, PatternGeometrySolver.Solve(_sequence, _library).Sequence.Candles);
        Assert.Same(result.Sequence, PatternGeometrySolver.Solve(result.Sequence, _library).Sequence);
    }

    [Fact]
    public void HistoricalInsideBarDoesNotMoveUnrelatedCandles()
    {
        var result = Solve(Compare(new(High, Offset: 1), "<", new(High, Offset: 4)),
            Compare(new(Low, Offset: 1), ">", new(Low, Offset: 4)));
        Assert.Equal(GeometryStatus.Satisfied, result.Status);
        var inner = result.Sequence.Candles.Single(c => c.BarsAgo == 1);
        var outer = result.Sequence.Candles.First();
        Assert.True(inner.High < outer.High && inner.Low > outer.Low);
        Assert.Same(_sequence.Candles.Last(), result.Sequence.Candles.Last());
    }

    [Fact]
    public void PhysicalConstraintsAndPositiveRangeEstablishContradictions()
    {
        Assert.Equal(GeometryStatus.Contradictory, Solve(Compare(Ref("Body"), ">", Ref("Range"))).Status);
        var large = Compare(Ref("Body"), ">=", new(Multiply, Ref("Range"), new(Percent, Value: 80)));
        var wick = Compare(Ref("LowerWick"), ">=", new(Multiply, Ref("Range"), new(Percent, Value: 60)));
        Assert.Equal(GeometryStatus.Satisfied, Solve(large, wick).Status);
        Assert.Equal(GeometryStatus.Contradictory,
            Solve(large, wick, Compare(Ref("Range"), ">", new(Constant))).Status);
        var bodyHigh = _library.Items.Single(p => p.Name == "BodyHigh");
        _library.Save(bodyHigh with { Expression = new(Constant, Value: -50) });
        Assert.Equal(GeometryStatus.Contradictory, Solve(Compare(new(High), "<", new(Open))).Status);
    }

    [Fact]
    public void DirectionIsMandatoryButVerticalConventionIsNot()
    {
        var current = _sequence.Candles.Last();
        var bullish = _sequence.UpdateCandle(current with { Direction = CandleDirectionConstraint.Bullish });
        _library.Conditions = Compare(new(Close), "<", new(Open));
        Assert.Equal(GeometryStatus.Contradictory, PatternGeometrySolver.Solve(bullish, _library).Status);
        _library.Conditions = Compare(new(High), "<", new(Low, Offset: 1));
        var result = PatternGeometrySolver.Solve(bullish, _library);
        Assert.Equal(GeometryStatus.Satisfied, result.Status);
        Assert.True(result.Sequence.Candles.Last().Close > result.Sequence.Candles.Last().Open);
        Assert.True(result.Sequence.Candles.Last().High < result.Sequence.Candles[^2].Low);
    }

    [Fact]
    public void SolverDistinguishesLimitsErrorsAndInsufficientHistory()
    {
        Assert.Equal(GeometryStatus.Unavailable, Solve(Compare(Ref("ATR"), ">", new(Constant))).Status);
        Assert.Equal(GeometryStatus.Invalid, Solve(Compare(new(Divide, new(Open), new(Constant)), ">", new(Low))).Status);
        Assert.Equal(GeometryStatus.Unsupported,
            Solve(Compare(new(Multiply, new(Open), new(Close)), "<", new(Constant))).Status);
        Assert.Equal(GeometryStatus.Unresolved, Solve(Compare(Ref("BodyPercentage"), ">=", new(Constant, Value: 50)),
            Compare(Ref("Range"), ">", new(Constant, Value: 60))).Status);
        Assert.Equal(GeometryStatus.Satisfied,
            Solve(Compare(Ref("BodyPercentage"), ">=", new(Constant, Value: 50))).Status);
    }

    [Fact]
    public void NarrowIntervalAndAlternativeBranchDoNotRequireTwoPriceUnits()
    {
        var narrow = PatternRule.Group([
            Compare(new(High), ">", new(Constant, Value: 80)),
            Compare(new(High), "<", new(Constant, Value: 80.1m))]);
        var impossible = Compare(new(High), "<", new(Low));
        var result = Solve(PatternRule.Group([narrow, impossible]) with { UseOr = true });
        Assert.Equal(GeometryStatus.Satisfied, result.Status);
        Assert.InRange(result.Sequence.Candles.Last().High, 80.001m, 80.099m);
    }
}
