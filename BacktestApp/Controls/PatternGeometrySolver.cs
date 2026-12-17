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
    // Six logical pixels at normal zoom, rounded up to a whole preview unit.
    private const decimal VisiblePixels = 6m;
    private const decimal ReductionCost = 5m;
    // Search budget of one attempt: beyond it the result is "Non résolu", never a contradiction.
    internal const uint SearchBudgetMilliseconds = 3000;
    // Placement of the candles read by no condition (PlaceContext): path regularity first, damped moves second.
    private const decimal SmoothnessWeight = 1m;
    private const decimal MoveWeight = 0.05m;
    private const decimal ManualMoveWeight = 0.4m;
    private readonly decimal _margin;
    private readonly HashSet<Guid> _owners;
    private readonly List<ArithExpr> _shape = new();
    private readonly List<ArithExpr> _proportions = new();
    private readonly Dictionary<int, (ArithExpr Bottom, ArithExpr Top, ArithExpr Size)> _bodies = new();
    private readonly List<BoolExpr> _visibility = new();
    private readonly Dictionary<int, CandlePreviewConfiguration> _candles;
    private readonly Dictionary<Guid, PatternTerm> _definitions;
    private readonly Dictionary<(int, PatternTermKind), ArithExpr> _prices = new();
    private readonly Dictionary<(PatternTerm, int), ArithExpr> _terms = new();
    private readonly Dictionary<PatternTerm, decimal> _factors = new(ReferenceEqualityComparer.Instance);
    private readonly List<ArithExpr> _distances = new();
    private readonly PatternPreviewEvaluator _evaluator;
    private bool _fixedDenominator;

    private PatternGeometrySolver(Context context, Optimize optimizer, CandleSequencePreview sequence,
        PatternPresetLibrary library, PatternPreviewEvaluator evaluator)
    {
        _z = context;
        _optimizer = optimizer;
        _evaluator = evaluator;
        _margin = VisibilityMargin(sequence);
        _owners = library.Conditions.Comparisons().Select(c => c.CandleId).ToHashSet();
        _candles = sequence.Candles.ToDictionary(c => c.BarsAgo);
        _definitions = library.Items.ToDictionary(p => p.Id, p => p.Expression);
    }

    internal static GeometryResult Solve(CandleSequencePreview sequence, PatternPresetLibrary library)
    {
        var evaluator = new PatternPreviewEvaluator(sequence, library);
        var initial = evaluator.Evaluate(library.Conditions);
        GeometryResult unchanged = new(sequence, GeometryStatus.Satisfied, "Vrai");
        if (initial.Value == null)
            return new(sequence, initial.Missing ? GeometryStatus.Unavailable : GeometryStatus.Invalid, initial.Label);
        decimal? margin = null;
        bool IsLegible(PatternRule rule, bool inverted)
        {
            if (evaluator.ResultFor(rule.Id).Value == inverted) return false;
            inverted ^= rule.Negated;
            if (rule.Comparison is not { } c)
            {
                if (rule.Children.IsEmpty) return true;
                return rule.UseOr ^ inverted ? rule.Children.Any(child => IsLegible(child, inverted))
                    : rule.Children.All(child => IsLegible(child, inverted));
            }
            bool strict = inverted ? c.Operator is "<=" or ">=" or "==" or "≈" : c.Operator is "<" or ">" or "!=";
            if (!strict) return true;
            int index = sequence.Candles.Single(item => item.Id == c.CandleId).BarsAgo;
            decimal left = evaluator.Number(c.Left, index).Value!.Value;
            decimal right = evaluator.Number(c.Right, index).Value!.Value;
            margin ??= VisibilityMargin(sequence);
            try { return Math.Abs(left - right) - (c.Operator == "≈" ? c.Tolerance : 0) >= margin; }
            catch (OverflowException) { return true; }
        }
        try
        {
            if (initial.Value == true && IsLegible(library.Conditions, false)) return unchanged;
            using var context = new Context();
            using var optimizer = context.MkOptimize();
            optimizer.Set("timeout", SearchBudgetMilliseconds);
            var solver = new PatternGeometrySolver(context, optimizer, sequence, library, evaluator);
            var result = solver.Search(sequence, library);
            return initial.Value == true && (result.Status != GeometryStatus.Satisfied ||
                result.Sequence.Candles.SequenceEqual(sequence.Candles)) ? unchanged : result;
        }
        catch (NotSupportedException e)
        {
            if (initial.Value == true) return unchanged;
            return new(sequence, GeometryStatus.Unsupported, $"Résolution non prise en charge · {e.Message}");
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            if (initial.Value == true) return unchanged;
            return new(sequence, GeometryStatus.Unsupported, "Solveur Z3 indisponible sur cette plateforme.");
        }
        catch (Exception e) when (e is Z3Exception or OverflowException)
        {
            if (initial.Value == true) return unchanged;
            return new(sequence, GeometryStatus.Unresolved, "Non résolu · calcul numérique incomplet.");
        }
    }

    private GeometryResult Search(CandleSequencePreview sequence, PatternPresetLibrary library)
    {
        _optimizer.Assert(Rule(library.Conditions, false));
        var status = CheckWithVisibility();
        if (status == Status.UNSATISFIABLE && !_fixedDenominator)
            return new(sequence, GeometryStatus.Contradictory, "Contradiction · contraintes incompatibles avec les OHLC ou les directions.");
        if (status != Status.SATISFIABLE)
            return new(sequence, GeometryStatus.Unresolved, "Non résolu · aucune solution vérifiée.");

        var candidate = ReadModel(sequence);
        if (Verified(candidate, library))
            return new(Scenario(sequence, candidate, library), GeometryStatus.Satisfied, "Vrai · géométrie adaptée");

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
                return new(Scenario(sequence, candidate, library), GeometryStatus.Satisfied, "Vrai · géométrie adaptée");
        }
        return new(sequence, GeometryStatus.Unresolved, "Non résolu · résultat non confirmé en précision décimale.");
    }

    /// <summary>
    /// Builds the whole scenario around the candles placed by the search: the candles read by no condition follow
    /// the moves (<see cref="PlaceContext"/>), then the free Both orientations favour Close → Open continuity
    /// (<see cref="OrientForContinuity"/>). Both steps keep every condition true (checked by the real evaluator),
    /// otherwise the searched candidate is kept as it is.
    /// </summary>
    private CandleSequencePreview Scenario(CandleSequencePreview reference, CandleSequencePreview candidate, PatternPresetLibrary library)
    {
        var placed = PlaceContext(reference, candidate);
        if (placed != candidate && !Verified(placed, library)) placed = candidate;
        return OrientForContinuity(reference, placed, library);
    }

    /// <summary>
    /// Vertical move of a candle between its reference and its solved geometry: zero when one range contains the
    /// other (the candle was only resized, as for an inclusion or a body condition), otherwise the smallest
    /// translation that explains the shift. A dimension condition therefore never drags the neighbours (§40).
    /// </summary>
    internal static decimal Shift(CandlePreviewConfiguration reference, CandlePreviewConfiguration solved)
    {
        decimal low = solved.Low - reference.Low, high = solved.High - reference.High;
        if (low >= 0 && high >= 0) return Math.Min(low, high);
        if (low <= 0 && high <= 0) return Math.Max(low, high);
        return 0;
    }

    /// <summary>
    /// Places the candles read by no condition (they have no constraint, only translation; their shape stays)
    /// around the moves of the solved candles, which stay fixed: between two anchors they follow the move, after
    /// the last one they may continue it and before the first one they may lead to it. The objective is a regular
    /// path of the moves (second differences: a linear move and its continuation cost nothing) then small moves,
    /// which damp a continuation over many candles and weigh more on manually set prices. Without any move,
    /// nothing changes. This is a graphic preference only: it adds no condition.
    /// </summary>
    private CandleSequencePreview PlaceContext(CandleSequencePreview reference, CandleSequencePreview candidate)
    {
        var chronological = candidate.Candles.OrderByDescending(c => c.BarsAgo).ToArray();
        var original = reference.Candles.ToDictionary(c => c.Id);
        bool Anchor(CandlePreviewConfiguration c) => _prices.ContainsKey((c.BarsAgo, Open));
        var anchors = chronological.Where(Anchor).ToDictionary(c => c.BarsAgo, c => Shift(original[c.Id], c));
        if (anchors.Count == chronological.Length || anchors.Values.All(v => v == 0)) return candidate;
        using var context = new Context();
        using var optimizer = context.MkOptimize();
        optimizer.Set("timeout", SearchBudgetMilliseconds);
        RatNum Number(decimal value) => context.MkReal(value.ToString(CultureInfo.InvariantCulture));
        var moves = chronological.Select(c => anchors.TryGetValue(c.BarsAgo, out var fixedMove)
            ? (ArithExpr)Number(fixedMove) : context.MkRealConst($"move_{c.BarsAgo}")).ToArray();
        decimal scale = Math.Max(_margin, chronological.Average(c => c.High - c.Low));
        var costs = new List<ArithExpr>();
        ArithExpr Absolute(ArithExpr value, decimal weight)
        {
            var cost = (ArithExpr)context.MkFreshConst("cost", context.RealSort);
            optimizer.Assert(context.MkGe(cost, value), context.MkGe(cost, context.MkUnaryMinus(value)));
            return context.MkMul(Number(weight / scale), cost);
        }
        for (int k = 1; k + 1 < moves.Length; k++)
            costs.Add(Absolute(context.MkAdd(context.MkSub(moves[k - 1], context.MkMul(Number(2), moves[k])), moves[k + 1]),
                SmoothnessWeight));
        for (int k = 0; k < moves.Length; k++)
            if (!Anchor(chronological[k]))
                costs.Add(Absolute(moves[k], chronological[k].IsOhlcExplicitlyModified ? ManualMoveWeight : MoveWeight));
        optimizer.MkMinimize(context.MkAdd(costs.ToArray()));
        if (optimizer.Check() != Status.SATISFIABLE) return candidate;
        using var model = optimizer.Model;
        var placed = new Dictionary<int, decimal>();
        for (int k = 0; k < moves.Length; k++)
        {
            if (Anchor(chronological[k])) continue;
            var value = (RatNum)model.Evaluate(moves[k], true);
            // Keep previews on a readable decimal grid; the result is checked again afterwards.
            placed[chronological[k].BarsAgo] = decimal.Round((decimal)value.BigIntNumerator / (decimal)value.BigIntDenominator, 4);
        }
        return candidate with
        {
            Candles = candidate.Candles.Select(c => placed.TryGetValue(c.BarsAgo, out var move) && move != 0
                ? c with { Open = c.Open + move, High = c.High + move, Low = c.Low + move, Close = c.Close + move } : c).ToArray()
        };
    }

    /// <summary>
    /// Internal orientation of the Both candles after the search: from the oldest to N, each candle that moved
    /// (<see cref="Shift"/>) takes the orientation that brings its Open closest to the previous Close and its Close
    /// closest to the next Open. A candle only resized or unmoved keeps its orientation, so a still sequence is
    /// never reshaped. Each change is checked by the real evaluator and undone if any condition fails; Bullish and
    /// Bearish candles never change, and the result is deterministic.
    /// </summary>
    internal static CandleSequencePreview OrientForContinuity(CandleSequencePreview reference, CandleSequencePreview solved,
        PatternPresetLibrary library)
    {
        var candles = solved.Candles.ToArray();
        var original = reference.Candles.ToDictionary(c => c.Id);
        for (int i = 0; i < candles.Length; i++)
        {
            var candle = candles[i];
            if (candle.Direction != CandleDirectionConstraint.Both || candle.Open == candle.Close ||
                !original.TryGetValue(candle.Id, out var before) || Shift(before, candle) == 0) continue;
            var flipped = candle with { Open = candle.Close, Close = candle.Open };
            decimal Gaps(CandlePreviewConfiguration c) =>
                (i > 0 ? Math.Abs(c.Open - candles[i - 1].Close) : 0) + (i + 1 < candles.Length ? Math.Abs(candles[i + 1].Open - c.Close) : 0);
            if (Gaps(flipped) >= Gaps(candle)) continue;
            candles[i] = flipped;
            if (new PatternPreviewEvaluator(solved with { Candles = candles.ToArray() }, library).Evaluate(library.Conditions).Value != true)
                candles[i] = candle;
        }
        return solved with { Candles = candles };
    }

    private Status CheckWithVisibility()
    {
        Status OptimizeShape()
        {
            if (_shape.Count > 0) _optimizer.MkMinimize(_z.MkAdd(_shape.ToArray()).Simplify());
            if (_proportions.Count > 0) _optimizer.MkMinimize(_z.MkAdd(_proportions.ToArray()).Simplify());
            if (_distances.Count > 0) _optimizer.MkMinimize(_z.MkAdd(_distances.ToArray()));
            return _optimizer.Check();
        }
        if (_visibility.Count == 0) return OptimizeShape();
        _optimizer.Push();
        _optimizer.Assert(_visibility.ToArray());
        var status = OptimizeShape();
        if (status == Status.SATISFIABLE)
        {
            using var model = _optimizer.Model;
            bool excessive = _candles.Values.Any(c =>
                _prices.TryGetValue((c.BarsAgo, High), out var high) &&
                model.Evaluate(_z.MkGt(_z.MkSub(high, _prices[(c.BarsAgo, Low)]),
                    Real(2 * Math.Max(_margin, c.High - c.Low)))).IsTrue);
            if (!excessive) return Status.SATISFIABLE;
        }
        // A visibility preference must never participate in a proof of contradiction.
        _optimizer.Pop();
        if (status == Status.UNSATISFIABLE && _visibility.Count > 1)
            foreach (var preference in _visibility) _optimizer.AssertSoft(preference, 1, "visible");
        return OptimizeShape();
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
    private static decimal VisibilityMargin(CandleSequencePreview sequence) =>
        decimal.Ceiling(CandlePreviewPriceScale.FromCandles(sequence.Candles).Range *
            VisiblePixels / (decimal)PriceActionCandleSequenceControl.PlotHeight);

    private BoolExpr Above(ArithExpr a, ArithExpr b, decimal margin)
    {
        var gap = _z.MkRealConst($"gap_{_visibility.Count}");
        _visibility.Add(_z.MkEq(gap, Real(margin)));
        _optimizer.Assert(_z.MkGt(gap, Real(0)), _z.MkLe(gap, Real(margin)));
        return _z.MkGe(a, _z.MkAdd(b, gap));
    }

    // Epigraph of a convex cost. No sign choice or hard bound on the delta.
    private ArithExpr Cost(ArithExpr delta, decimal reduction = 1m)
    {
        var cost = (ArithExpr)_z.MkFreshConst("cost", _z.RealSort);
        _optimizer.Assert(_z.MkGe(cost, delta), _z.MkGe(cost, _z.MkMul(Real(-reduction), delta)));
        return cost;
    }

    private ArithExpr Price(int index, PatternTermKind kind)
    {
        if (_prices.TryGetValue((index, kind), out var known)) return known;
        var candle = _candles[index];
        decimal bottom = Math.Min(candle.Open, candle.Close);
        decimal top = Math.Max(candle.Open, candle.Close);
        decimal range = candle.High - candle.Low;
        decimal scale = Math.Max(_margin, range);
        var y = _z.MkRealConst($"deltaY_{index}");
        var body = _z.MkRealConst($"deltaBody_{index}");
        var upper = _z.MkRealConst($"deltaUpperWick_{index}");
        var lower = _z.MkRealConst($"deltaLowerWick_{index}");
        var change = _z.MkAdd(body, upper, lower);
        var zero = Real(0);

        ArithExpr Dimension(decimal original, ArithExpr delta)
        {
            var size = _z.MkAdd(Real(original), delta);
            _optimizer.Assert(_z.MkGe(size, zero));
            _shape.Add(_z.MkDiv(Cost(delta, ReductionCost), Real(scale)));
            if (range > 0)
            {
                // Tie-break between equally costly shapes by preserving the original shares.
                var residual = _z.MkSub(_z.MkMul(delta, Real(range)), _z.MkMul(change, Real(original)));
                _proportions.Add(_z.MkDiv(Cost(residual), Real(range)));
            }
            return size;
        }

        var bodySize = Dimension(top - bottom, body);
        var upperSize = Dimension(candle.High - top, upper);
        var lowerSize = Dimension(bottom - candle.Low, lower);
        var bodyLow = _z.MkAdd(Real(bottom), y);
        var bodyHigh = _z.MkAdd(bodyLow, bodySize);
        _bodies[index] = (bodyLow, bodyHigh, bodySize);
        bool ascending = candle.Direction == CandleDirectionConstraint.Bullish ||
            (candle.Direction == CandleDirectionConstraint.Both && candle.Close >= candle.Open);
        ArithExpr open = ascending ? bodyLow : bodyHigh;
        ArithExpr close = ascending ? bodyHigh : bodyLow;
        if (candle.Direction == CandleDirectionConstraint.Both)
        {
            var reverse = _z.MkBoolConst($"reverse_{index}");
            _shape.Add(Choose(reverse, Real(1), zero));
            (open, close) = (Choose(reverse, close, open), Choose(reverse, open, close));
        }
        else _optimizer.Assert(_z.MkGt(bodySize, zero));

        // Prefer re-anchoring a growing candle over moving its unchanged neighbour.
        var movement = Cost(y);
        _distances.Add(Cost(_z.MkAdd(y, _z.MkMul(Real(0.5m), change))));
        _distances.Add(_z.MkMul(Real(_owners.Contains(candle.Id) ? 1 : 2), movement));
        _prices[(index, Open)] = open;
        _prices[(index, Close)] = close;
        _prices[(index, High)] = _z.MkAdd(bodyHigh, upperSize);
        _prices[(index, Low)] = _z.MkSub(bodyLow, lowerSize);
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
        decimal factor = Math.Max(PriceFactor(comparison.Left), PriceFactor(comparison.Right));
        decimal margin = factor > 0 && factor < 1 ? _margin * factor : _margin;
        if (comparison.Operator == "≈")
        {
            var distance = Abs(_z.MkSub(left, right));
            var limit = Real(comparison.Tolerance);
            return inverted ? Above(distance, limit, margin) : _z.MkLe(distance, limit);
        }
        return (comparison.Operator, inverted) switch
        {
            ("==", false) or ("!=", true) => _z.MkEq(left, right),
            ("!=", false) or ("==", true) => Above(Abs(_z.MkSub(left, right)), Real(0), margin),
            (">", false) or ("<=", true) => Above(left, right, margin),
            ("<", false) or (">=", true) => Above(right, left, margin),
            (">=", false) or ("<", true) => _z.MkGe(left, right),
            ("<=", false) or (">", true) => _z.MkLe(left, right),
            _ => throw new NotSupportedException(comparison.Operator)
        };
    }

    // Scale a display target with the units of a linear expression, not its truth threshold.
    private decimal PriceFactor(PatternTerm term)
    {
        if (_factors.TryGetValue(term, out var factor)) return factor;
        return _factors[term] = CalculateFactor(term);
    }

    private decimal CalculateFactor(PatternTerm term)
    {
        if (term.Kind == Preset) return PriceFactor(_definitions[term.Reference!.Value]);
        if (term.Kind is Constant or Parameter or Percent) return 0;
        if (term.Left == null) return 1;
        decimal left = PriceFactor(term.Left);
        if (term.Right == null) return left;
        decimal right = PriceFactor(term.Right);
        decimal Magnitude(PatternTerm t) => Math.Abs(_evaluator.Number(t, 0).Value ?? 1);
        return term.Kind switch
        {
            Multiply when right == 0 => left * Magnitude(term.Right),
            Multiply when left == 0 => right * Magnitude(term.Left),
            Divide when right == 0 && Magnitude(term.Right) > 0 => left / Magnitude(term.Right),
            _ => Math.Max(left, right)
        };
    }

    private ArithExpr Term(PatternTerm term, int index)
    {
        if (_terms.TryGetValue((term, index), out var known)) return known;
        int target = (term.FromN ? 0 : index) + term.Offset;
        var a = term.Left == null ? null : Term(term.Left, index);
        var b = term.Right == null ? null : Term(term.Right, index);
        // Eliminate orientation branches only for physical identities in the actual
        // expression tree. A named preset can be edited to mean something else.
        var pair = term.Kind == Absolute ? term.Left! : term;
        if (pair.Kind is Maximum or Minimum or Subtract &&
            pair.Left!.Kind is Open or Close && pair.Right!.Kind is Open or Close &&
            pair.Left.Kind != pair.Right.Kind && pair.Left.Offset == pair.Right.Offset &&
            pair.Left.FromN == pair.Right.FromN)
        {
            var physical = _bodies[(pair.Left.FromN ? 0 : index) + pair.Left.Offset];
            if (term.Kind == Maximum) return _terms[(term, index)] = physical.Top;
            if (term.Kind == Minimum) return _terms[(term, index)] = physical.Bottom;
            if (term.Kind == Absolute && pair.Kind == Subtract) return _terms[(term, index)] = physical.Size;
        }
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
