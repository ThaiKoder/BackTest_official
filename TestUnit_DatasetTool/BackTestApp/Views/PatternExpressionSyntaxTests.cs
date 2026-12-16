using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PatternExpressionSyntaxTests
{
    private static (PatternPresetLibrary Library, PatternExpressionSyntax Syntax) Create()
    {
        var library = new PatternPresetLibrary();
        return (library, new PatternExpressionSyntax(library));
    }

    private static PatternPreset Named(PatternPresetLibrary library, string name) =>
        library.Items.Single(p => p.Name == name);

    [Fact]
    public void FormatThenParse_EveryDefaultPreset_ReturnsTheSameTreeAndValue()
    {
        var (library, syntax) = Create();
        var sequence = PatternIllustrationBuilder.Candles(20);
        foreach (var preset in library.Items)
        {
            string text = syntax.Format(preset.Expression);
            var parsed = syntax.Parse(text);
            Assert.True(parsed.Succeeded, $"{preset.Name}: {text} → {parsed.Diagnostic?.Message}");
            Assert.Equal(preset.Expression, parsed.Term);
            Assert.Equal(text, syntax.Format(parsed.Term!));
            var before = new PatternPreviewEvaluator(sequence, library).Number(preset.Expression, 0);
            var after = new PatternPreviewEvaluator(sequence, library).Number(parsed.Term!, 0);
            Assert.Equal(before, after);
        }
        Assert.Equal("(High + Low) / 2", syntax.Format(Named(library, "Midpoint").Expression));
        Assert.Equal("abs(Close - Open)", syntax.Format(Named(library, "Body").Expression));
        Assert.Equal("avg(Body, param(period, 14))", syntax.Format(Named(library, "AverageBody").Expression));
        Assert.Contains("E-1.Close", syntax.Format(Named(library, "TrueRange").Expression));
    }

    [Fact]
    public void Parse_HybridExample_KeepsPrecedenceAndReadsCandleReferences()
    {
        var (library, syntax) = Create();
        var avg = Named(library, "AverageBody");
        library.Save(avg with { Name = "Avg" });

        var result = syntax.Parse("(Avg * 2 + 5) * 6 + N-1.Low");

        Assert.True(result.Succeeded, result.Diagnostic?.Message);
        var root = result.Term!;
        Assert.Equal(Add, root.Kind);
        Assert.Equal(new PatternTerm(Low, FromN: true, Offset: 1), root.Right);
        Assert.Equal(Multiply, root.Left!.Kind);
        Assert.Equal(new PatternTerm(Constant, Value: 6), root.Left.Right);
        var inner = root.Left.Left!;
        Assert.Equal(Add, inner.Kind);
        Assert.Equal(new PatternTerm(Constant, Value: 5), inner.Right);
        Assert.Equal(new PatternTerm(Multiply, new(Preset, Reference: avg.Id), new(Constant, Value: 2)), inner.Left);
        Assert.Equal("(Avg * 2 + 5) * 6 + N-1.Low", syntax.Format(root));
        Assert.NotEqual(syntax.Parse("Avg * 2 + 5 * 6").Term, syntax.Parse("(Avg * 2 + 5) * 6").Term);
    }

    [Theory]
    [InlineData("N.High", "High", true, 0)]
    [InlineData("N-1.Low", "Low", true, 1)]
    [InlineData("N-250.Open", "Open", true, 250)]
    [InlineData("E-2.Close", "Close", false, 2)]
    [InlineData("close", "Close", false, 0)]
    public void Parse_CandleReference_IsAReferenceNotASubtraction(string text, string kind, bool fromN, int offset)
    {
        var (_, syntax) = Create();
        Assert.Equal(new PatternTerm(Enum.Parse<PatternTermKind>(kind), FromN: fromN, Offset: offset),
            syntax.Parse(text).Term);
    }

    [Fact]
    public void Parse_PresetOnHistoricalCandle_KeepsTheExistingShiftSemantics()
    {
        var (library, syntax) = Create();
        var body = Named(library, "Body");
        Assert.Equal(new PatternTerm(Preset, Reference: body.Id, FromN: true, Offset: 5), syntax.Parse("N-5.Body").Term);
        Assert.Equal(new PatternTerm(Preset, Reference: body.Id), syntax.Parse("body").Term);
        Assert.Equal("N-5.Body", PatternExpressionSyntax.Reference(true, 5, "Body"));
        Assert.Equal("Body", PatternExpressionSyntax.Reference(false, 0, "Body"));
    }

    [Theory]
    [InlineData("a - (b - c)")]
    [InlineData("a + (b + c)")]
    [InlineData("a / (b * c)")]
    [InlineData("(a + b) * c")]
    [InlineData("-a * b")]
    [InlineData("-(a * b)")]
    [InlineData("--a")]
    [InlineData("-5 * a")]
    [InlineData("a - -5")]
    [InlineData("-(5)")]
    [InlineData("-(-5)")]
    [InlineData("30% * a")]
    [InlineData("(a)")]
    [InlineData("((a + b)) / 2")]
    [InlineData("-((a + b))")]
    [InlineData("min(a, max(b, c)) + abs(sign(a))")]
    [InlineData("avg(a, 3) + avg(b, param(period, 14))")]
    [InlineData("[my preset] + [x]]y] + [High]")]
    public void FormatParse_ExplicitStructures_RoundTripExactly(string text)
    {
        var library = new PatternPresetLibrary();
        foreach (var name in new[] { "a", "b", "c", "my preset", "x]y", "High" })
            library.Save(new PatternPreset(Guid.NewGuid(), name, new(Close)));
        var syntax = new PatternExpressionSyntax(library);

        var parsed = syntax.Parse(text);

        Assert.True(parsed.Succeeded, parsed.Diagnostic?.Message);
        Assert.Equal(text, syntax.Format(parsed.Term!));
        Assert.Equal(parsed.Term, syntax.Parse(syntax.Format(parsed.Term!)).Term);
    }

    [Fact]
    public void Format_GroupsAndSignedLiteralsFromTheTreeEditor_AreLossless()
    {
        var (_, syntax) = Create();
        PatternTerm high = new(High), low = new(Low);
        PatternTerm[] terms =
        [
            new(Divide, new(Group, new(Add, high, low)), new(Constant, Value: 2)),
            new(Group, new(Group, high)),
            new(Negate, new(Constant, Value: 5)),
            new(Negate, new(Percent, Value: 30)),
            new(Multiply, new(Constant, Value: -2.5m), new(Group, new(Negate, low))),
            new(Subtract, high, new(Subtract, low, new(Constant, Value: 1))),
            new(Average, new(Group, new(Subtract, high, low)), new(Constant, Value: 3)),
            new(RectangleTop)
        ];
        foreach (var term in terms)
            Assert.Equal(term, syntax.Parse(syntax.Format(term)).Term);
        Assert.Equal("((High + Low)) / 2", syntax.Format(terms[0]));
    }

    [Theory]
    [InlineData("(Body * 2 +", "Expression incomplète : opérande attendu.", 11)]
    [InlineData("(Body * 2", "Parenthèse fermante manquante.", 9)]
    [InlineData("Body * 2)", "Parenthèse fermante sans ouverture.", 8)]
    [InlineData("Body * Foo", "Référence inconnue « Foo ».", 7)]
    [InlineData("N-1.Foo", "Référence inconnue « Foo ».", 4)]
    [InlineData("[Missing]", "Preset inexistant « Missing ».", 0)]
    [InlineData("Body ^ 2", "Symbole non pris en charge « ^ ».", 5)]
    [InlineData("min(Body)", "min attend 2 arguments.", 0)]
    [InlineData("Body Range", "Opérateur attendu avant « Range ».", 5)]
    [InlineData("", "Saisissez une expression.", 0)]
    public void Parse_InvalidText_ReportsALocatedDiagnosticWithoutThrowing(string text, string message, int start)
    {
        var (_, syntax) = Create();

        var result = syntax.Parse(text);

        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Diagnostic!.Message);
        Assert.Equal(start, result.Diagnostic.Start);
    }

    [Fact]
    public void Parse_UnicodeOperatorsFromTheToolbar_AreAccepted()
    {
        var (_, syntax) = Create();
        Assert.Equal(syntax.Parse("High - Low * 2 / 3").Term, syntax.Parse("High − Low × 2 ÷ 3").Term);
    }

    [Fact]
    public void Complete_AfterAnAnchor_ListsCatalogueCharacteristicsOnly()
    {
        var (library, syntax) = Create();

        var afterAnchor = syntax.Complete("2 * N-1.", 8);
        var labels = afterAnchor.Select(c => c.Label).ToArray();

        Assert.Equal(new[] { "Open", "High", "Low", "Close" }, labels.Take(4));
        Assert.Equal(library.Items.Count() + 4, labels.Length);
        Assert.Contains("Body", labels);
        Assert.Contains("UpperWick", labels);
        Assert.DoesNotContain("abs( )", labels);
        Assert.All(afterAnchor, c => Assert.Equal(8, c.Start));

        var partial = syntax.Complete("N-1.Up", 6);
        Assert.Equal(new[] { "UpperWick", "UpperWickPercentage", "UpperWickToBodyRatio" }, partial.Select(c => c.Label));
        var upper = partial[0];
        Assert.Equal("UpperWick", upper.Insert);
        Assert.Equal((4, 2), (upper.Start, upper.Length));
    }

    [Fact]
    public void Complete_WordPrefix_ProposesPresetsAndFunctions()
    {
        var (library, syntax) = Create();
        library.Save(new PatternPreset(Guid.NewGuid(), "Avg body 3", new(Close)));

        var labels = syntax.Complete("(Av", 3).Select(c => c.Label).ToArray();
        var inserts = syntax.Complete("(Av", 3).Select(c => c.Insert).ToArray();

        Assert.Contains("AverageBody", labels);
        Assert.Contains("[Avg body 3]", inserts);
        Assert.Contains("avg(", inserts);
        Assert.Empty(syntax.Complete("2 * ", 4));
    }

    [Fact]
    public void Tokenize_ClassifiesEveryPartForHighlighting()
    {
        var (_, syntax) = Create();

        var kinds = syntax.Tokenize("abs(N-2.Body) * 30% + param(k, 2) - Foo ^").Select(t => t.Kind).ToArray();

        Assert.Equal(new[]
        {
            PatternExpressionTokenKind.Function, PatternExpressionTokenKind.OpenParen, PatternExpressionTokenKind.Anchor,
            PatternExpressionTokenKind.Preset, PatternExpressionTokenKind.CloseParen, PatternExpressionTokenKind.Operator,
            PatternExpressionTokenKind.Percent, PatternExpressionTokenKind.Operator, PatternExpressionTokenKind.Function,
            PatternExpressionTokenKind.OpenParen, PatternExpressionTokenKind.Parameter, PatternExpressionTokenKind.Comma,
            PatternExpressionTokenKind.Number, PatternExpressionTokenKind.CloseParen, PatternExpressionTokenKind.Operator,
            PatternExpressionTokenKind.Unknown, PatternExpressionTokenKind.Error
        }, kinds);
    }

    [Fact]
    public void ParsedExpression_SavedThroughTheLibrary_KeepsExistingValidation()
    {
        var (library, syntax) = Create();
        var body = Named(library, "Body");

        var circular = syntax.Parse("RelativeBodySize * 2").Term!;
        var invalidPeriod = syntax.Parse("avg(Body, 1.5)").Term!;

        Assert.Throws<InvalidOperationException>(() => library.Save(body with { Expression = circular }));
        Assert.Throws<InvalidOperationException>(() => library.Save(body with { Expression = invalidPeriod }));
        Assert.Throws<InvalidOperationException>(() => library.Save(body with { Expression = syntax.Parse("RectangleTop").Term! }));
    }

    [Fact]
    public void ParsedHistoricalReference_EvaluatesWithTheExistingEngine()
    {
        var (library, syntax) = Create();
        var sequence = PatternIllustrationBuilder.Candles(3);
        var evaluator = new PatternPreviewEvaluator(sequence, library);
        decimal expected = sequence.Candles.Single(c => c.BarsAgo == 1).Low;

        var value = evaluator.Number(syntax.Parse("N-1.Low").Term!, 0);

        Assert.Equal(expected, value.Value);
        Assert.True(evaluator.Number(syntax.Parse("N-9.Low").Term!, 0).Missing);
        Assert.IsType<CandleSequencePreview>(sequence);
    }
}
