using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PriceActionPreviewTests
{
    private readonly PatternPresetLibrary _library = new();
    private readonly CandleSequencePreview _sequence = CandleSequencePreview.Create(14);

    private PatternTerm Reference(string name, int offset = 0) =>
        new(Preset, Reference: _library.Items.Single(p => p.Name == name).Id, Offset: offset);

    private PatternRule Rule(PatternTerm left, string op, PatternTerm right, decimal tolerance = 0) =>
        new(Guid.NewGuid(), new(_sequence.Candles.Last().Id, left, op, right, tolerance), []);

    [Fact]
    public void PriceActionHistoryReanchorsPresetsAndAveragesWithoutLookingAhead()
    {
        var sequence = CandleSequencePreview.Create(1);
        var previous = sequence.Candles.First();
        var average = new PatternTerm(Average, Reference("Body"), new(Constant, Value: 2));
        var condition = new PatternRule(Guid.NewGuid(), new(previous.Id,
            Reference("Body") with { FromN = true }, ">", average), []);
        _library.Conditions = PatternRule.Group([condition]);
        PriceActionCandle[] history = [new(1, 10, 13, 9, 12, 0), new(2, 10, 15, 9, 14, 0),
            new(3, 10, 16, 9, 15, 0), new(4, 10, 12, 9, 11, 0)];
        var results = PatternPreviewEvaluator.EvaluateHistory(sequence, _library, history);
        Assert.True(results[0].Missing);
        Assert.True(results[1].Missing);
        Assert.True(results[2].Value);
        Assert.False(results[3].Value);
        for (int n = 0; n < history.Length; n++)
        {
            var prefix = history[..(n + 1)];
            Assert.Equal(PatternPreviewEvaluator.EvaluateMarket(sequence, _library,
                prefix.Length, offset => prefix[n - offset]), results[n]);
        }
        history[3] = history[3] with { Close = 99, High = 100 };
        var updated = PatternPreviewEvaluator.EvaluateHistory(sequence, _library, history);
        Assert.Equal(results[..3], updated[..3]);
        Assert.True(updated[3].Value);
    }

    [Fact]
    public void PriceActionHistoryKeepsChartOrderForEqualTimestamps()
    {
        var sequence = CandleSequencePreview.Create(1);
        var condition = new PatternRule(Guid.NewGuid(), new(sequence.Candles.Last().Id,
            new(Close), ">", new(Close, Offset: 1)), []);
        _library.Conditions = PatternRule.Group([condition]);
        PriceActionCandle[] history = [new(1, 10, 13, 9, 12, 0), new(1, 10, 15, 9, 14, 0),
            new(2, 10, 16, 9, 13, 0)];
        var results = PatternPreviewEvaluator.EvaluateHistory(sequence, _library, history);
        Assert.True(results[0].Missing);
        Assert.True(results[1].Value);
        Assert.False(results[2].Value);
    }

    [Fact]
    public void PriceActionHistoryDistinguishesErrorsAndRejectsUnorderedOrOpenBars()
    {
        var sequence = CandleSequencePreview.Create(0);
        var condition = new PatternRule(Guid.NewGuid(), new(sequence.Candles.Single().Id,
            new(Divide, new(Constant, Value: 1), Reference("Body")), ">", new(Constant)), []);
        _library.Conditions = PatternRule.Group([condition]) with { Negated = true };
        PriceActionCandle[] history = [new(1, 10, 10, 10, 10, 0), new(2, 10, 15, 9, 14, 0)];
        var results = PatternPreviewEvaluator.EvaluateHistory(sequence, _library, history);
        Assert.Null(results[0].Value);
        Assert.False(results[0].Missing);
        Assert.Contains("Division", results[0].Error);
        Assert.False(results[1].Value);
        Assert.Empty(PatternPreviewEvaluator.EvaluateHistory(sequence, _library, []));
        Assert.Throws<ArgumentException>(() => PatternPreviewEvaluator.EvaluateHistory(sequence, _library,
            [history[1], history[0]]));
        Assert.Throws<ArgumentException>(() => PatternPreviewEvaluator.EvaluateHistory(sequence, _library,
            [history[0] with { IsClosed = false }]));
        Assert.Throws<OperationCanceledException>(() => PatternPreviewEvaluator.EvaluateHistory(
            sequence, _library, history, new System.Threading.CancellationToken(true)));
    }

    [Fact]
    public void MarketPriceActionUsesActualDirectionsRelativeReferencesAndFreshPrices()
    {
        var sequence = CandleSequencePreview.Create(2);
        var previous = sequence.Candles[1];
        sequence = sequence.UpdateCandle(previous with { Direction = CandleDirectionConstraint.Bearish });
        var relative = new PatternRule(Guid.NewGuid(), new(previous.Id,
            new(Close, Offset: 1), ">", new(High, FromN: true)), []);
        _library.Conditions = PatternRule.Group([relative with { Negated = true }]);
        PriceActionCandle[] market = [new(3, 10, 15, 8, 12, 0), new(2, 20, 22, 16, 17, 0),
            new(1, 13, 14, 11, 12, 0)];
        PatternResult<bool> Evaluate() =>
            PatternPreviewEvaluator.EvaluateMarket(sequence, _library, market.Length, i => market[i]);
        Assert.True(Evaluate().Value);
        market[2] = market[2] with { Close = 16, High = 16 };
        Assert.False(Evaluate().Value);
        market[2] = market[2] with { Close = 12 };
        market[1] = market[1] with { Close = 21 };
        Assert.False(Evaluate().Value);
        market[1] = market[1] with { High = 19 };
        Assert.Null(Evaluate().Value);
        Assert.False(Evaluate().Missing);
    }

    [Fact]
    public void MarketPriceActionAllowsAtrHistoryBeyondThePatternAndNeverNegatesMissingData()
    {
        var sequence = CandleSequencePreview.Create(0);
        var rule = new PatternRule(Guid.NewGuid(), new(sequence.Candles.Single().Id,
            Reference("ATR"), ">", new(Constant, Value: 4)), []);
        _library.Conditions = PatternRule.Group([rule]) with { Negated = true };
        PatternResult<bool> Evaluate(int available) =>
            PatternPreviewEvaluator.EvaluateMarket(sequence, _library, available, i =>
            {
                Assert.InRange(i, 0, available - 1);
                return new(100 - i, 101, 103, 99, 102, 0);
            });
        Assert.True(Evaluate(15).Value);
        Assert.True(Evaluate(14).Missing);
        Assert.Null(Evaluate(0).Value);
        Assert.True(Evaluate(0).Missing);
    }

    [Fact]
    public void AllDefaultsEvaluateAndHistoryIncludesPreviousCloseForAtr()
    {
        var preview = new PatternPreviewEvaluator(_sequence, _library);
        foreach (var preset in _library.Items)
            Assert.NotNull(preview.Number(preset.Expression, 0).Value);
        Assert.Equal(40m, preview.Number(Reference("ATR"), 0).Value);
        Assert.True(preview.Number(Reference("ATR"), 1).Missing);
        Assert.Equal(40m, preview.Number(Reference("AverageRange"), 1).Value);
        Assert.Equal(25m, preview.Number(Reference("BodyPercentage"), 0).Value);
        Assert.Equal(37.5m, preview.Number(Reference("UpperWickPercentage"), 0).Value);
        var body = _library.Items.Single(p => p.Name == "Body");
        _library.Save(body with { Name = "Corps", Expression = new(Constant, Value: 20) });
        var updated = new PatternPreviewEvaluator(_sequence, _library);
        Assert.Equal(50m, updated.Number(Reference("BodyPercentage"), 0).Value);
    }

    [Fact]
    public void EntryAndGlobalAnchorsResolveSeparatelyAndRespectGrouping()
    {
        var sequence = _sequence with
        {
            Candles = _sequence.Candles.Select(c => c with { Close = 55 + c.BarsAgo }).ToArray()
        };
        var preview = new PatternPreviewEvaluator(sequence, _library);
        PatternTerm relative = Reference("Body", 1);
        PatternTerm global = relative with { FromN = true };
        Assert.Equal(13m, preview.Number(relative, 2).Value);
        Assert.Equal(11m, preview.Number(global, 2).Value);
        PatternTerm percent = new(Percent, Value: 30);
        Assert.Equal(16.3m, preview.Number(new(Add, relative, new(Multiply, global, percent)), 2).Value);
        Assert.Equal(-7.2m, preview.Number(new(Negate, new(Multiply, new(Group, new(Add, relative, global)), percent)), 2).Value);
        Assert.Equal(12m, preview.Number(new(Average, relative, new(Parameter, Value: 3, ParameterName: "period")), 0).Value);
        PatternTerm mean = new(Average, relative, new(Constant, Value: 3));
        Assert.Equal(13m, preview.Number(new(Average, mean, new(Constant, Value: 3)), 0).Value);
    }

    [Theory]
    [InlineData("==", false)]
    [InlineData("!=", true)]
    [InlineData(">", true)]
    [InlineData(">=", true)]
    [InlineData("<", false)]
    [InlineData("<=", false)]
    [InlineData("≈", true)]
    public void OperatorsIncludeTheToleranceBoundary(string op, bool expected)
    {
        var preview = new PatternPreviewEvaluator(_sequence, _library);
        Assert.Equal(expected, preview.Evaluate(Rule(new(Close), op, new(Open), 10)).Value);
    }

    [Fact]
    public void NotAndOrCannotHideInvalidOrUnavailableBranches()
    {
        var preview = new PatternPreviewEvaluator(_sequence, _library);
        var yes = Rule(new(High), ">", new(Low));
        var no = Rule(new(Close), "≈", new(Open), 9);
        var nested = PatternRule.Group([yes, no]) with { Negated = true };
        Assert.True(preview.Evaluate(nested).Value);
        Assert.False(preview.ResultFor(no.Id).Value);
        var missing = Rule(Reference("ATR", 1), ">", new(Open)) with { Negated = true };
        var root = PatternRule.Group([yes, missing]) with { UseOr = true };
        Assert.True(preview.Evaluate(root).Missing);
        Assert.Null(preview.ResultFor(missing.Id).Value);
        var broken = Rule(new(Divide, new(High), new(Constant)), ">", new(Low)) with { Negated = true };
        var invalid = preview.Evaluate(root with { Children = root.Children.Add(broken) });
        Assert.False(invalid.Missing);
        Assert.Null(invalid.Value);
        Assert.Contains("zéro", invalid.Error);
        Assert.Null(preview.Number(new(Preset, Reference: Guid.NewGuid()), 0).Value);
        Assert.Null(preview.Number(new(Add, new(Open)), 0).Value);
        Assert.Null(preview.Number(new(Multiply, new(Constant, Value: decimal.MaxValue), new(High)), 0).Value);
    }

    [Fact]
    public void FlatCandleKeepsDirectionIndependentOfCustomDefinitions()
    {
        var sequence = CandleSequencePreview.Create(0);
        var flat = sequence.Candles.Single() with { Open = 50, High = 50, Low = 50, Close = 50 };
        var preview = new PatternPreviewEvaluator(sequence with { Candles = [flat] }, _library);
        Assert.Null(preview.Number(Reference("BodyPercentage"), 0).Value);
        Assert.True(preview.Evaluate(_library.Conditions).Value);
        var bearish = flat with { Direction = CandleDirectionConstraint.Bearish };
        preview = new PatternPreviewEvaluator(sequence with { Candles = [bearish] }, _library);
        Assert.False(preview.Evaluate(_library.Conditions).Value);
    }
}
