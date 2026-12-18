using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace BacktestApp.Controls;

internal enum PatternAnnotationKind
{
    /// <summary>A price level: blue point on the candle and dashed horizontal line.</summary>
    Level,

    /// <summary>A vertical distance: dashed lines at both ends and a measure with end caps.</summary>
    Measure
}

/// <summary>
/// One graphical explanation of a characteristic, in illustrative prices. <see cref="BarsAgo"/> counts
/// from N; <see cref="Sources"/> lists the levels a measure or an extremum is computed from.
/// </summary>
internal sealed record PatternAnnotation(
    PatternAnnotationKind Kind,
    int BarsAgo,
    decimal Top,
    decimal Bottom,
    string Label,
    bool Wide = false,
    IReadOnlyList<PatternAnnotation>? Sources = null)
{
    internal decimal Price => Top;
    internal bool SameGeometry(PatternAnnotation other) =>
        Kind == other.Kind && BarsAgo == other.BarsAgo && Top == other.Top && Bottom == other.Bottom;
}

/// <summary>
/// Description of what an expression reads, generated from its definition: candles to draw (newest
/// last), annotations, the real number of candles used and a note when arithmetic cannot be drawn.
/// </summary>
internal sealed record PatternIllustration(
    IReadOnlyList<CandlePreviewConfiguration> Candles,
    IReadOnlyList<PatternAnnotation> Annotations,
    int CandleCount,
    string? Note)
{
    internal static readonly PatternIllustration Empty = new([], [], 0, null);
    internal bool IsCondensed => CandleCount > Candles.Count;
}

/// <summary>
/// Builds <see cref="PatternIllustration"/>s and single-candle characteristics from preset definitions.
/// Prices come from <see cref="PatternPreviewEvaluator"/> on deterministic illustrative candles, so a
/// drawing never uses its own formula. The analysis is generic: levels are OHLC prices, their
/// extrema and their means; differences of two levels are measures; anything else shows its sources.
/// </summary>
internal sealed class PatternIllustrationBuilder
{
    private const int MaximumDepth = 12;

    // Illustrative shapes, chosen so that every level is apart from the others: Midpoint lies
    // outside the body, BodyMidpoint inside, wicks and body differ. They are not market data.
    private static readonly (decimal Open, decimal High, decimal Low, decimal Close)[] Shapes =
    [
        (36m, 80m, 30m, 48m),
        (66m, 70m, 22m, 54m),
        (40m, 78m, 34m, 50m),
        (62m, 66m, 20m, 50m)
    ];

    private readonly PatternPresetLibrary _library;
    private readonly Dictionary<Guid, PatternPreset> _presets;
    private readonly int _maximumCandles;
    private CandleSequencePreview _sequence;
    private PatternPreviewEvaluator _evaluator;

    internal PatternIllustrationBuilder(PatternPresetLibrary library, int maximumCandles = 5)
    {
        _library = library;
        _presets = library.Items.ToDictionary(p => p.Id);
        _maximumCandles = Math.Max(1, maximumCandles);
        _sequence = Candles(4);
        _evaluator = new PatternPreviewEvaluator(_sequence, library);
    }

    /// <summary>
    /// Characteristics read on given candles (a strategy scenario, for instance) instead of the
    /// deterministic illustrative ones. The history is never extended: a reference beyond the oldest
    /// candle has no characteristic.
    /// </summary>
    internal PatternIllustrationBuilder(PatternPresetLibrary library, CandleSequencePreview candles)
        : this(library)
    {
        _sequence = candles;
        _evaluator = new PatternPreviewEvaluator(candles, library);
        _fixed = true;
    }

    private readonly bool _fixed;

    /// <summary>
    /// The sequence with the wick and body proportions of the « Presets mathématiques » on its green and red candles
    /// whose OHLC the user never set. Each keeps its place and its height (High to Low); the others are unchanged.
    /// </summary>
    internal static CandleSequencePreview Proportioned(CandleSequencePreview sequence) => sequence with
    {
        Candles = sequence.Candles.Select(candle =>
        {
            if (candle.IsOhlcExplicitlyModified || candle.Direction == CandleDirectionConstraint.Both) return candle;
            // The first shape of the presets rises, the second falls.
            var (open, high, low, close) = Shapes[candle.Direction == CandleDirectionConstraint.Bullish ? 0 : 1];
            decimal At(decimal price) => candle.Low + (price - low) * (candle.High - candle.Low) / (high - low);
            return candle with { Open = At(open), Close = At(close) };
        }).ToArray()
    };

    /// <summary>
    /// <see cref="Proportioned(CandleSequencePreview)"/> for a drawing that is not solved again: the sequence keeps
    /// its own prices when the reshaped ones would contradict its conditions.
    /// </summary>
    internal static CandleSequencePreview Proportioned(CandleSequencePreview sequence, PatternPresetLibrary library)
    {
        var shaped = Proportioned(sequence);
        return new PatternPreviewEvaluator(shaped, library).Evaluate(library.Conditions).Value == true ? shaped : sequence;
    }

    /// <summary>Deterministic illustrative candles N - <paramref name="previous"/> … N, oldest first.</summary>
    internal static CandleSequencePreview Candles(int previous)
    {
        var candles = Enumerable.Range(0, previous + 1).Reverse().Select(barsAgo =>
        {
            var (open, high, low, close) = Shapes[barsAgo % Shapes.Length];
            // A gentle drift keeps neighbouring candles apart without leaving the shared scale.
            decimal drift = (barsAgo % 3) * 3m;
            return new CandlePreviewConfiguration(Guid.NewGuid(), barsAgo, open + drift, high + drift, low + drift,
                close + drift, close > open ? CandleDirectionConstraint.Bullish : CandleDirectionConstraint.Bearish, true);
        }).ToArray();
        return new CandleSequencePreview(Guid.NewGuid(), previous, candles);
    }

    private void EnsureHistory(int barsAgo)
    {
        if (barsAgo < _sequence.Candles.Count || _fixed) return;
        _sequence = Candles(barsAgo + 4);
        _evaluator = new PatternPreviewEvaluator(_sequence, _library);
    }

    private decimal? Value(PatternTerm term, int position)
    {
        EnsureHistory(position + RequiredDepth(term, 0));
        return _evaluator.Number(term, position).Value;
    }

    // Upper bound of the history read by a term, used only to size the illustrative sequence.
    private int RequiredDepth(PatternTerm term, int depth)
    {
        if (depth > MaximumDepth) return 0;
        int own = term.Kind switch
        {
            Open or High or Low or Close => term.Offset,
            Preset when term.Reference is Guid id && _presets.TryGetValue(id, out var preset) =>
                term.Offset + RequiredDepth(preset.Expression, depth + 1),
            Average when term.Right is { Kind: Constant or Parameter } period && period.Value >= 1 =>
                (int)Math.Min(period.Value, 500) - 1 + RequiredDepth(term.Left!, depth + 1),
            _ => 0
        };
        if (term.Kind == Average) return own;
        int children = Math.Max(term.Left is null ? 0 : RequiredDepth(term.Left, depth + 1),
            term.Right is null ? 0 : RequiredDepth(term.Right, depth + 1));
        return Math.Max(own, children);
    }

    private CandlePreviewConfiguration CandleAt(int barsAgo)
    {
        EnsureHistory(barsAgo);
        return _sequence.Candles.Single(c => c.BarsAgo == barsAgo);
    }

    // ----- Analysis ---------------------------------------------------------------------------

    private abstract record Shape;
    private sealed record Scalar : Shape;
    private sealed record Leaf(PatternAnnotation Annotation) : Shape;
    private sealed record Mixed(IReadOnlyList<Shape> Parts, bool Arithmetic, int? Window = null) : Shape;

    private static readonly Scalar None = new();

    private Shape Analyze(PatternTerm term, int position, string? name, int depth, HashSet<Guid> path)
    {
        if (depth > MaximumDepth) return None;
        int Bar() => (term.FromN ? 0 : position) + term.Offset;
        switch (term.Kind)
        {
            case Open or High or Low or Close:
            {
                int bar = Bar();
                decimal price = CandleAt(bar).Value(term.Kind switch
                {
                    Open => CandleCharacteristic.Open,
                    High => CandleCharacteristic.High,
                    Low => CandleCharacteristic.Low,
                    _ => CandleCharacteristic.Close
                });
                return new Leaf(new(PatternAnnotationKind.Level, bar, price, price, name ?? term.Kind.ToString()));
            }
            case Preset:
            {
                if (term.Reference is not Guid id || !_presets.TryGetValue(id, out var preset) || !path.Add(id))
                    return None;
                try
                {
                    var inner = Analyze(preset.Expression, Bar(), preset.Name, depth + 1, path);
                    return inner is Leaf leaf ? new Leaf(leaf.Annotation with { Label = name ?? preset.Name }) : inner;
                }
                finally { path.Remove(id); }
            }
            case Group:
                return Analyze(term.Left!, position, name, depth + 1, path);
            case Absolute:
            {
                var inner = Analyze(term.Left!, position, null, depth + 1, path);
                return inner is Leaf { Annotation.Kind: PatternAnnotationKind.Measure } leaf
                    ? new Leaf(leaf.Annotation with { Label = name ?? leaf.Annotation.Label }) : Combine(true, inner);
            }
            case Subtract:
            {
                var left = Analyze(term.Left!, position, null, depth + 1, path);
                var right = Analyze(term.Right!, position, null, depth + 1, path);
                if (left is Leaf { Annotation.Kind: PatternAnnotationKind.Level } a &&
                    right is Leaf { Annotation.Kind: PatternAnnotationKind.Level } b)
                    return new Leaf(Measure(a.Annotation, b.Annotation, name));
                return Combine(true, left, right);
            }
            case Minimum or Maximum:
            {
                var levels = Levels(term, position, depth, path, term.Kind);
                if (levels != null && Value(term, position) is decimal extreme &&
                    levels.FirstOrDefault(l => l.Price == extreme) is { } winner)
                {
                    bool wide = levels.Select(l => l.BarsAgo).Distinct().Count() > 1;
                    return new Leaf(winner with
                    {
                        Label = name ?? (term.Kind == Maximum ? "Max" : "Min"),
                        Wide = wide,
                        Sources = wide ? levels : null
                    });
                }
                return Combine(true, Analyze(term.Left!, position, null, depth + 1, path),
                    Analyze(term.Right!, position, null, depth + 1, path));
            }
            case Divide when term.Right!.Kind is Constant && Sum(term.Left!, position, depth, path) is { } sum &&
                             sum.Count == term.Right.Value && Value(term, position) is decimal mean:
            {
                int bar = sum.Select(l => l.BarsAgo).Distinct().Count() == 1 ? sum[0].BarsAgo : sum.Min(l => l.BarsAgo);
                return new Leaf(new(PatternAnnotationKind.Level, bar, mean, mean, name ?? "Moyenne",
                    Sources: sum.Select(l => l.BarsAgo).Distinct().Count() > 1 ? sum : null));
            }
            case Average:
            {
                int period = term.Right is { Kind: Constant or Parameter } p && p.Value >= 1 && p.Value <= 100_000
                    ? (int)p.Value : 1;
                // A measure or a level is repeated on each drawn candle; a composite term (ATR) only on
                // the first one, to keep the drawing readable. The real window is reported apart.
                var first = Analyze(term.Left!, position, null, depth + 1, path);
                int drawn = first is Leaf ? Math.Min(period, _maximumCandles + 1) : 1;
                var parts = Enumerable.Range(0, drawn)
                    .Select(i => i == 0 ? first : Analyze(term.Left!, position + i, null, depth + 1, path)).ToArray();
                // The window starts at the averaged candle and extends into the past.
                return new Mixed(parts, false, MaxBar(parts.FirstOrDefault()) + period);
            }
            case Constant or Percent or Parameter:
                return None;
            case >= RectangleTop:
                return None;
            default:
                return Combine(true, Analyze(term.Left!, position, null, depth + 1, path),
                    term.Right is null ? None : Analyze(term.Right, position, null, depth + 1, path));
        }
    }

    private static int MaxBar(Shape? shape) => shape switch
    {
        Leaf leaf => (leaf.Annotation.Sources ?? []).Select(a => a.BarsAgo).Append(leaf.Annotation.BarsAgo).Max(),
        Mixed mixed => mixed.Parts.Select(MaxBar).DefaultIfEmpty(0).Max(),
        _ => 0
    };

    private static Shape Combine(bool arithmetic, params Shape[] parts)
    {
        var useful = parts.Where(p => p is not Scalar).ToArray();
        return useful.Length == 0 ? None : new Mixed(useful, arithmetic || parts.Length != useful.Length);
    }

    private static PatternAnnotation Measure(PatternAnnotation a, PatternAnnotation b, string? name)
    {
        decimal top = Math.Max(a.Price, b.Price), bottom = Math.Min(a.Price, b.Price);
        bool sameBar = a.BarsAgo == b.BarsAgo;
        return new(PatternAnnotationKind.Measure, Math.Min(a.BarsAgo, b.BarsAgo), top, bottom,
            name ?? $"{a.Label} − {b.Label}", Sources: sameBar ? null : [a, b]);
    }

    // Operands of nested Minimum or Maximum calls, when all of them are levels.
    private List<PatternAnnotation>? Levels(PatternTerm term, int position, int depth, HashSet<Guid> path, PatternTermKind kind)
    {
        var levels = new List<PatternAnnotation>();
        foreach (var operand in new[] { term.Left!, term.Right! })
        {
            if (operand.Kind == kind)
            {
                var nested = Levels(operand, position, depth + 1, path, kind);
                if (nested == null) return null;
                levels.AddRange(nested);
                continue;
            }
            if (Analyze(operand, position, null, depth + 1, path) is not Leaf { Annotation.Kind: PatternAnnotationKind.Level } leaf)
                return null;
            levels.Add(leaf.Annotation);
        }
        return levels;
    }

    // Operands of a sum of levels, such as High + Low.
    private List<PatternAnnotation>? Sum(PatternTerm term, int position, int depth, HashSet<Guid> path)
    {
        if (term.Kind == Group) return Sum(term.Left!, position, depth + 1, path);
        if (term.Kind == Add)
        {
            var left = Sum(term.Left!, position, depth + 1, path);
            var right = left == null ? null : Sum(term.Right!, position, depth + 1, path);
            return right == null ? null : [.. left!, .. right];
        }
        return Analyze(term, position, null, depth + 1, path) is Leaf { Annotation.Kind: PatternAnnotationKind.Level } leaf
            ? [leaf.Annotation] : null;
    }

    private static void Flatten(Shape shape, List<PatternAnnotation> output, ref bool arithmetic, ref int window)
    {
        switch (shape)
        {
            case Leaf leaf:
                output.Add(leaf.Annotation);
                break;
            case Mixed mixed:
                arithmetic |= mixed.Arithmetic;
                if (mixed.Window is int count) window = Math.Max(window, count);
                foreach (var part in mixed.Parts) Flatten(part, output, ref arithmetic, ref window);
                break;
        }
    }

    // ----- Public results ---------------------------------------------------------------------

    /// <summary>Illustration of <paramref name="expression"/> evaluated on N.</summary>
    internal PatternIllustration Illustrate(PatternTerm expression, string? formula = null)
    {
        var annotations = new List<PatternAnnotation>();
        bool arithmetic = false;
        int window = 0;
        var shape = Analyze(expression, 0, null, 0, []);
        Flatten(shape, annotations, ref arithmetic, ref window);
        // Measures of a window and repeated levels are drawn once.
        var distinct = new List<PatternAnnotation>();
        foreach (var annotation in annotations)
        {
            if (!distinct.Any(a => a.SameGeometry(annotation))) distinct.Add(annotation);
        }
        if (distinct.Count == 0)
            return new([], [], 0, formula);
        int used = Math.Max(window, distinct.SelectMany(a => (a.Sources ?? []).Append(a)).Max(a => a.BarsAgo) + 1);
        int shown = Math.Min(used, _maximumCandles);
        var candles = Enumerable.Range(0, shown).Reverse().Select(CandleAt).ToArray();
        var visible = distinct.Where(a => a.BarsAgo < shown).Select(a => a with
        {
            Sources = a.Sources?.Where(s => s.BarsAgo < shown).ToArray()
        }).ToArray();
        string? note = arithmetic ? formula : null;
        return new(candles, visible, used, note);
    }

    /// <summary>
    /// The characteristic a reference designates on one candle, when it is a single level or a single
    /// measure of that candle (High, BodyLow, Midpoint, Body, Range, wicks…); otherwise null.
    /// </summary>
    internal PatternAnnotation? Characteristic(PatternTerm reference, int barsAgo)
    {
        if (_fixed && _sequence.Candles.All(c => c.BarsAgo != barsAgo)) return null;
        Shape shape;
        // Supplied candles are never extended: a definition reading beyond them has no characteristic.
        try { shape = Analyze(reference with { FromN = true, Offset = barsAgo }, 0, null, 0, []); }
        catch (InvalidOperationException) when (_fixed) { return null; }
        return shape is Leaf { Annotation: var annotation } && annotation.BarsAgo == barsAgo &&
               annotation.Sources is null && !annotation.Wide ? annotation : null;
    }

    /// <summary>Candle used to draw <paramref name="barsAgo"/>.</summary>
    internal CandlePreviewConfiguration Candle(int barsAgo) => CandleAt(barsAgo);
}
