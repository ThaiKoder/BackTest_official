using MarketData.Core.PriceAction;
using Microsoft.Z3;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace BacktestApp.Controls;

internal enum GeometryStatus { Satisfied, Contradictory, Unresolved, Unsupported, Unavailable, Invalid }

internal sealed record GeometryResult(CandleSequencePreview Sequence, GeometryStatus Status, string Message);

/// <summary>Translate the preview tree into simultaneous piecewise linear constraints.</summary>
internal sealed class PatternGeometrySolver
{
    private readonly Context _z;
    private readonly Optimize _optimizer;
    private readonly RealExpr _gap;
    private readonly Dictionary<int, CandlePreviewConfiguration> _candles;
    private readonly Dictionary<Guid, PatternTerm> _definitions;
    private readonly Dictionary<(int, PatternTermKind), ArithExpr> _prices = new();
    private readonly Dictionary<(PatternTerm, int), ArithExpr> _terms = new();
    private readonly List<ArithExpr> _distances = new();
    private readonly PatternPreviewEvaluator _evaluator;
    private bool _fixedDenominator;

    private PatternGeometrySolver(Context context, Optimize optimizer, CandleSequencePreview sequence,
        PatternPresetLibrary library, PatternPreviewEvaluator evaluator)
    {
        _z = context;
        _optimizer = optimizer;
        _evaluator = evaluator;
        _gap = _z.MkRealConst("gap");
        _candles = sequence.Candles.ToDictionary(c => c.BarsAgo);
        _definitions = library.Items.ToDictionary(p => p.Id, p => p.Expression);
    }

    internal static GeometryResult Solve(CandleSequencePreview sequence, PatternPresetLibrary library)
    {
        var evaluator = new PatternPreviewEvaluator(sequence, library);
        var initial = evaluator.Evaluate(library.Conditions);
        if (initial.Value == true) return new(sequence, GeometryStatus.Satisfied, "Vrai");
        if (initial.Value == null)
            return new(sequence, initial.Missing ? GeometryStatus.Unavailable : GeometryStatus.Invalid, initial.Label);
        try
        {
            using var context = new Context();
            using var optimizer = context.MkOptimize();
            optimizer.Set("timeout", 500u);
            var solver = new PatternGeometrySolver(context, optimizer, sequence, library, evaluator);
            return solver.Search(sequence, library);
        }
        catch (NotSupportedException e)
        {
            return new(sequence, GeometryStatus.Unsupported, $"Résolution non prise en charge · {e.Message}");
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return new(sequence, GeometryStatus.Unsupported, "Solveur Z3 indisponible sur cette plateforme.");
        }
        catch (Exception e) when (e is Z3Exception or OverflowException)
        {
            return new(sequence, GeometryStatus.Unresolved, "Non résolu · calcul numérique incomplet.");
        }
    }

    private GeometryResult Search(CandleSequencePreview sequence, PatternPresetLibrary library)
    {
        // A variable positive gap keeps strict inequalities exact, even below one price unit.
        _optimizer.Assert(_z.MkGt(_gap, Real(0)), _z.MkLe(_gap, Real(2)));
        _optimizer.Assert(Rule(library.Conditions, false));
        _optimizer.MkMaximize(_gap);
        if (_distances.Count > 0) _optimizer.MkMinimize(_z.MkAdd(_distances.ToArray()));
        var status = _optimizer.Check();
        if (status == Status.UNSATISFIABLE && !_fixedDenominator)
            return new(sequence, GeometryStatus.Contradictory, "Contradiction · contraintes incompatibles avec les OHLC ou les directions.");
        if (status != Status.SATISFIABLE)
            return new(sequence, GeometryStatus.Unresolved, "Non résolu · aucune solution vérifiée.");

        var candidate = ReadModel(sequence);
        if (Verified(candidate, library))
            return new(candidate, GeometryStatus.Satisfied, "Vrai · géométrie adaptée");

        // An exact fraction on a boundary can round to the wrong side in decimal.
        // Retry on a decimal grid, never treating grid infeasibility as a contradiction.
        foreach (var candle in candidate.Candles)
        {
            if (!_prices.ContainsKey((candle.BarsAgo, Open))) continue;
            void Near(PatternTermKind kind, decimal value)
            {
                var price = _prices[(candle.BarsAgo, kind)];
                var center = decimal.Round(value, 3);
                _optimizer.Assert(_z.MkOr(_z.MkEq(price, Real(center)),
                    _z.MkEq(price, Real(center - 0.001m)), _z.MkEq(price, Real(center + 0.001m))));
            }
            Near(Open, candle.Open);
            Near(Close, candle.Close);
            Near(High, candle.High);
            Near(Low, candle.Low);
        }
        if (_optimizer.Check() == Status.SATISFIABLE)
        {
            candidate = ReadModel(sequence);
            if (Verified(candidate, library))
                return new(candidate, GeometryStatus.Satisfied, "Vrai · géométrie adaptée");
        }
        return new(sequence, GeometryStatus.Unresolved, "Non résolu · résultat non confirmé en précision décimale.");
    }

    private static bool Verified(CandleSequencePreview candidate, PatternPresetLibrary library) =>
        new PatternPreviewEvaluator(candidate, library).Evaluate(library.Conditions).Value == true;

    private CandleSequencePreview ReadModel(CandleSequencePreview sequence)
    {
        using var model = _optimizer.Model;
        CandlePreviewConfiguration Adapt(CandlePreviewConfiguration candle)
        {
            if (!_prices.ContainsKey((candle.BarsAgo, Open))) return candle;
            decimal Price(PatternTermKind kind)
            {
                var value = (RatNum)model.Evaluate(_prices[(candle.BarsAgo, kind)]);
                return (decimal)value.BigIntNumerator / (decimal)value.BigIntDenominator;
            }
            return candle with { Open = Price(Open), High = Price(High), Low = Price(Low), Close = Price(Close) };
        }
        return sequence with { Candles = sequence.Candles.Select(Adapt).ToArray() };
    }

    private RatNum Real(decimal value) => _z.MkReal(value.ToString(CultureInfo.InvariantCulture));
    private ArithExpr Choose(BoolExpr test, ArithExpr yes, ArithExpr no) => (ArithExpr)_z.MkITE(test, yes, no);
    private ArithExpr Abs(ArithExpr a) => Choose(_z.MkGe(a, Real(0)), a, _z.MkUnaryMinus(a));
    private BoolExpr Above(ArithExpr a, ArithExpr b) => _z.MkGe(a, _z.MkAdd(b, _gap));

    private ArithExpr Price(int index, PatternTermKind kind)
    {
        if (_prices.TryGetValue((index, kind), out var known)) return known;
        var candle = _candles[index];
        ArithExpr Variable(PatternTermKind key, decimal original)
        {
            var variable = _z.MkRealConst($"{key}_{index}");
            _prices.Add((index, key), variable);
            _distances.Add(Abs(_z.MkSub(variable, Real(original))));
            return variable;
        }
        var o = Variable(Open, candle.Open);
        var c = Variable(Close, candle.Close);
        var h = Variable(High, candle.High);
        var l = Variable(Low, candle.Low);
        _optimizer.Assert(_z.MkGe(h, o), _z.MkGe(h, c), _z.MkLe(l, o), _z.MkLe(l, c));
        if (candle.Direction == CandleDirectionConstraint.Bullish) _optimizer.Assert(Above(c, o));
        if (candle.Direction == CandleDirectionConstraint.Bearish) _optimizer.Assert(Above(o, c));
        return _prices[(index, kind)];
    }

    private BoolExpr Rule(PatternRule rule, bool inverted)
    {
        inverted ^= rule.Negated;
        if (rule.Comparison is not { } comparison)
        {
            var children = rule.Children.Select(c => Rule(c, inverted)).ToArray();
            return rule.UseOr ^ inverted ? _z.MkOr(children) : _z.MkAnd(children);
        }
        int index = _candles.Values.Single(c => c.Id == comparison.CandleId).BarsAgo;
        var left = Term(comparison.Left, index);
        var right = Term(comparison.Right, index);
        if (comparison.Operator == "≈")
        {
            var distance = Abs(_z.MkSub(left, right));
            var limit = Real(comparison.Tolerance);
            return inverted ? Above(distance, limit) : _z.MkLe(distance, limit);
        }
        return (comparison.Operator, inverted) switch
        {
            ("==", false) or ("!=", true) => _z.MkEq(left, right),
            ("!=", false) or ("==", true) => _z.MkOr(Above(left, right), Above(right, left)),
            (">", false) or ("<=", true) => Above(left, right),
            ("<", false) or (">=", true) => Above(right, left),
            (">=", false) or ("<", true) => _z.MkGe(left, right),
            ("<=", false) or (">", true) => _z.MkLe(left, right),
            _ => throw new NotSupportedException(comparison.Operator)
        };
    }

    private ArithExpr Term(PatternTerm term, int index)
    {
        if (_terms.TryGetValue((term, index), out var known)) return known;
        int target = (term.FromN ? 0 : index) + term.Offset;
        var a = term.Left == null ? null : Term(term.Left, index);
        var b = term.Right == null ? null : Term(term.Right, index);
        ArithExpr result = term.Kind switch
        {
            Open or Close or High or Low => Price(target, term.Kind),
            Preset => Term(_definitions[term.Reference!.Value], target),
            Constant or Parameter => Real(term.Value),
            Percent => Real(term.Value / 100m),
            Add => _z.MkAdd(a!, b!),
            Subtract => _z.MkSub(a!, b!),
            Multiply when a!.Simplify() is RatNum || b!.Simplify() is RatNum => _z.MkMul(a, b!),
            Multiply => throw new NotSupportedException("produit de deux expressions variables."),
            Divide => DivideBy(a!, b!, term.Right!, index),
            Absolute => Abs(a!),
            Negate => _z.MkUnaryMinus(a!),
            Minimum => Choose(_z.MkLe(a!, b!), a!, b!),
            Maximum => Choose(_z.MkGe(a!, b!), a!, b!),
            Sign => Choose(_z.MkGt(a!, Real(0)), Real(1), Choose(_z.MkLt(a!, Real(0)), Real(-1), Real(0))),
            Group => a!,
            Average => _z.MkDiv(_z.MkAdd(Enumerable.Range(index, (int)term.Right!.Value)
                .Select(i => Term(term.Left!, i)).ToArray()), b!),
            _ => throw new NotSupportedException(term.Kind.ToString())
        };
        return _terms[(term, index)] = result;
    }

    private ArithExpr DivideBy(ArithExpr numerator, ArithExpr divisor, PatternTerm denominator, int index)
    {
        if (divisor.Simplify() is RatNum constant) return _z.MkDiv(numerator, constant);
        // Keep ratios linear for this search only. Failure under this extra constraint is not proof.
        _fixedDenominator = true;
        var current = Real(_evaluator.Number(denominator, index).Value!.Value);
        _optimizer.Assert(_z.MkEq(divisor, current));
        return _z.MkDiv(numerator, current);
    }
}
