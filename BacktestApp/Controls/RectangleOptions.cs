using MarketData.Core;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;

namespace BacktestApp.Controls;

internal enum PatternDrawingKind { Rectangle, HorizontalLine }
internal enum WidthMode { Bounds, BarsRight, BarsLeft, MinutesRight, MinutesLeft, OpenRight, OpenLeft, OpenBoth }
internal enum HeightMode { Levels, PriceUp, PriceDown, TicksUp, TicksDown, FormulaUp, FormulaDown, OpenUp, OpenDown, OpenBoth }
internal enum ExtensionMode { None, Bars, Minutes, Date, Relative, Open, Until, Price, Ticks, Formula, Conditional }
internal enum StrokePattern { Solid, Dashed, Dotted }

internal sealed record RectangleStyle(string Fill = "#00BFFF", int FillOpacity = 15, bool ShowFill = true,
    string Border = "#00BFFF", int BorderOpacity = 100, bool ShowBorder = true,
    decimal Thickness = 1.5m, StrokePattern Stroke = StrokePattern.Solid)
{
    internal void Validate()
    {
        static bool Color(string? text) => text is { Length: 7 } && text[0] == '#' && text.Skip(1).All(Uri.IsHexDigit);
        if (!Color(Fill) || !Color(Border)) throw new InvalidDataException("Couleur attendue au format #RRGGBB.");
        if (FillOpacity is < 0 or > 100 || BorderOpacity is < 0 or > 100 || Thickness <= 0 ||
            !Enum.IsDefined(Stroke))
            throw new InvalidDataException("Opacité de 0 à 100 et épaisseur positive requises.");
    }
}

internal sealed record RectangleBranch(PatternRule Condition, PatternTerm Value);
internal sealed record RectangleFormula(PatternTerm Otherwise, ImmutableArray<RectangleBranch> Cases)
{
    internal decimal Evaluate(PatternPreviewEvaluator evaluator)
    {
        var selected = Otherwise;
        foreach (var branch in Cases)
        {
            var result = evaluator.EvaluateCondition(branch.Condition);
            if (result.Value == null) throw new InvalidDataException(result.Error ?? "Condition indisponible.");
            if (result.Value == true) { selected = branch.Value; break; }
        }
        var number = evaluator.Number(selected, 0);
        return number.Value ?? throw new InvalidDataException(number.Error ?? "Expression indisponible.");
    }
}

internal sealed record RectangleExtension(ExtensionMode Mode = ExtensionMode.None, decimal Amount = 0,
    DateTimeOffset? Date = null, PatternTerm? Expression = null, PatternRule? Condition = null);

internal sealed record RectangleInvalidation(PatternRule Condition, bool Delete, bool StopX,
    bool StopY, RectangleStyle? NewStyle);

internal sealed record RectangleOptions
{
    public PatternDrawingKind Kind { get; init; }
    internal bool IsLine => Kind == PatternDrawingKind.HorizontalLine;
    public WidthMode Width { get; init; }
    public int Span { get; init; }
    public HeightMode Height { get; init; }
    public decimal Distance { get; init; }
    public RectangleFormula? Top { get; init; }
    public RectangleFormula? Bottom { get; init; }
    public RectangleFormula? Size { get; init; }
    public RectangleStyle Style { get; init; } = new();
    public RectangleExtension Left { get; init; } = new();
    public RectangleExtension Right { get; init; } = new();
    public RectangleExtension Up { get; init; } = new();
    public RectangleExtension Down { get; init; } = new();
    public ImmutableArray<RectangleInvalidation> Invalidations { get; init; } = [];

    internal bool UsesLeft => Width is not (WidthMode.BarsLeft or WidthMode.MinutesLeft or WidthMode.OpenLeft or WidthMode.OpenBoth);
    internal bool UsesRight => Width is not (WidthMode.BarsRight or WidthMode.MinutesRight or WidthMode.OpenRight or WidthMode.OpenBoth);
    internal bool UsesTop => Height is HeightMode.Levels or HeightMode.PriceDown or HeightMode.TicksDown or HeightMode.FormulaDown or HeightMode.OpenDown;
    internal bool UsesBottom => !IsLine && Height is (HeightMode.Levels or HeightMode.PriceUp or HeightMode.TicksUp or HeightMode.FormulaUp or HeightMode.OpenUp);

    internal IEnumerable<PatternRule> Rules()
    {
        foreach (var formula in new[] { Top, Bottom, Size })
            if (formula != null)
                foreach (var branch in formula.Cases) yield return branch.Condition;
        foreach (var extension in new[] { Left, Right, Up, Down })
            if (extension.Condition != null) yield return extension.Condition;
        foreach (var invalidation in Invalidations) yield return invalidation.Condition;
    }

    internal IEnumerable<PatternTerm> Terms()
    {
        foreach (var formula in new[] { Top, Bottom, Size })
            if (formula != null)
            {
                yield return formula.Otherwise;
                foreach (var branch in formula.Cases) yield return branch.Value;
            }
        foreach (var extension in new[] { Up, Down })
            if (extension.Expression != null) yield return extension.Expression;
        foreach (var rule in Rules())
            foreach (var c in rule.Comparisons()) { yield return c.Left; yield return c.Right; }
    }

    internal RectangleOptions Duplicate(Func<PatternRule, PatternRule> copy)
    {
        RectangleFormula? CloneFormula(RectangleFormula? f) => f == null ? null : f with
        {
            Cases = f.Cases.Select(b => b with { Condition = copy(b.Condition) }).ToImmutableArray()
        };
        RectangleExtension CloneExtension(RectangleExtension e) =>
            e.Condition == null ? e : e with { Condition = copy(e.Condition) };
        return this with
        {
            Top = CloneFormula(Top), Bottom = CloneFormula(Bottom), Size = CloneFormula(Size),
            Left = CloneExtension(Left), Right = CloneExtension(Right), Up = CloneExtension(Up), Down = CloneExtension(Down),
            Invalidations = Invalidations.Select(i => i with { Condition = copy(i.Condition) }).ToImmutableArray()
        };
    }

    internal void Validate(CandleSequencePreview sequence, PatternPresetLibrary library, HashSet<Guid> ids)
    {
        if (!Enum.IsDefined(Kind) || !Enum.IsDefined(Width) || !Enum.IsDefined(Height) || Style == null || Invalidations.IsDefault ||
            Left == null || Right == null || Up == null || Down == null)
            throw new InvalidDataException("Configuration de rectangle incomplète.");
        Style.Validate();
        if (IsLine && (Height != HeightMode.Levels || Distance != 0 || Bottom != null || Size != null ||
            Up.Mode != ExtensionMode.None || Down.Mode != ExtensionMode.None))
            throw new InvalidDataException("Une ligne horizontale possède un seul niveau et aucune extension verticale.");
        if (Width is >= WidthMode.BarsRight and <= WidthMode.MinutesLeft && Span <= 0)
            throw new InvalidDataException("Largeur positive requise.");
        if (Height is >= HeightMode.PriceUp and <= HeightMode.TicksDown &&
            (Distance <= 0 || Height is HeightMode.TicksDown or HeightMode.TicksUp && Distance != decimal.Truncate(Distance)))
            throw new InvalidDataException("Hauteur positive requise, entière en ticks.");
        if ((Height is HeightMode.FormulaUp or HeightMode.FormulaDown) != (Size != null) ||
            (!UsesTop && Top != null) || (!UsesBottom && Bottom != null))
            throw new InvalidDataException("Expressions incompatibles avec la hauteur.");

        bool openTop = Height is HeightMode.OpenUp or HeightMode.OpenBoth;
        bool openBottom = Height is HeightMode.OpenDown or HeightMode.OpenBoth;
        void Term(PatternTerm? term, bool tracking)
        {
            if (term == null) throw new InvalidDataException("Expression manquante.");
            library.ValidateExpressions(null, "", tracking, term);
            foreach (var node in term.Nodes())
            {
                if (node.Kind >= PatternTermKind.RectangleTop && IsLine != (node.Kind == PatternTermKind.LinePrice))
                    throw new InvalidDataException("Niveau incompatible avec le type de dessin.");
                if ((!tracking || node.FromN) && node.Offset > sequence.PreviousCandleCount)
                    throw new InvalidDataException("Décalage hors séquence pour N.");
                bool unavailable = node.Kind switch
                {
                    PatternTermKind.InitialTop => openTop,
                    PatternTermKind.InitialBottom => openBottom,
                    PatternTermKind.InitialHeight => openTop || openBottom,
                    PatternTermKind.RectangleTop => openTop || Up.Mode == ExtensionMode.Open,
                    PatternTermKind.RectangleBottom => openBottom || Down.Mode == ExtensionMode.Open,
                    PatternTermKind.RectangleHeight => openTop || openBottom || Up.Mode == ExtensionMode.Open || Down.Mode == ExtensionMode.Open,
                    _ => false
                };
                if (unavailable) throw new InvalidDataException("Une limite ouverte ne fournit pas de prix.");
            }
        }
        void Rule(PatternRule? rule, bool tracking)
        {
            if (rule == null || rule.Id == Guid.Empty || !ids.Add(rule.Id) || rule.Children.IsDefault ||
                (rule.Comparison == null) == rule.Children.IsEmpty)
                throw new InvalidDataException("Condition absente, vide ou dupliquée.");
            if (rule.Comparison is { } c)
            {
                if (c.CandleId != sequence.Candles[^1].Id || c.Tolerance < 0 || !PatternComparison.Operators.Contains(c.Operator))
                    throw new InvalidDataException("Comparaison de rectangle invalide.");
                Term(c.Left, tracking);
                Term(c.Right, tracking);
            }
            foreach (var child in rule.Children) Rule(child, tracking);
        }
        foreach (var formula in new[] { Top, Bottom, Size })
        {
            if (formula == null) continue;
            Term(formula.Otherwise, false);
            if (formula.Cases.IsDefault) throw new InvalidDataException("Branches manquantes.");
            foreach (var branch in formula.Cases)
            {
                Rule(branch?.Condition, false);
                Term(branch?.Value, false);
            }
        }
        void Extension(RectangleExtension e, bool horizontal, bool open)
        {
            if (e == null || !Enum.IsDefined(e.Mode) || (open && e.Mode != ExtensionMode.None) ||
                (horizontal ? e.Mode > ExtensionMode.Until : e.Mode is > ExtensionMode.None and < ExtensionMode.Price and not ExtensionMode.Open))
                throw new InvalidDataException("Prolongement incompatible avec la limite.");
            if (e.Mode is ExtensionMode.Bars or ExtensionMode.Minutes or ExtensionMode.Ticks or ExtensionMode.Price && e.Amount <= 0 ||
                e.Mode is ExtensionMode.Bars or ExtensionMode.Minutes or ExtensionMode.Ticks or ExtensionMode.Relative &&
                (e.Amount != decimal.Truncate(e.Amount) || e.Amount < int.MinValue || e.Amount > int.MaxValue))
                throw new InvalidDataException("Distance de prolongement invalide.");
            if ((e.Mode == ExtensionMode.Date) != e.Date.HasValue || e.Date.HasValue && e.Date.Value.Offset != TimeSpan.Zero ||
                (e.Mode is ExtensionMode.Formula or ExtensionMode.Conditional) != (e.Expression != null) ||
                (e.Mode is ExtensionMode.Conditional or ExtensionMode.Until) != (e.Condition != null))
                throw new InvalidDataException("Prolongement incomplet.");
            if (e.Expression != null) Term(e.Expression, false);
            if (e.Condition != null) Rule(e.Condition, true);
        }
        Extension(Left, true, Width is WidthMode.OpenLeft or WidthMode.OpenBoth);
        Extension(Right, true, Width is WidthMode.OpenRight or WidthMode.OpenBoth);
        Extension(Up, false, openTop);
        Extension(Down, false, openBottom);
        foreach (var i in Invalidations)
        {
            if (i == null || (IsLine && i.StopY) || i.Delete == (i.StopX || i.StopY || i.NewStyle != null))
                throw new InvalidDataException("Choisissez une suppression seule ou des actions compatibles.");
            Rule(i.Condition, true);
            i.NewStyle?.Validate();
        }
    }
}

internal readonly record struct RectangleBounds(double? Left, double? Right, decimal? Top, decimal? Bottom);

internal readonly record struct RectanglePrices(decimal? Top, decimal? Bottom, decimal? Upper, decimal? Lower);

internal sealed record RectangleGeometry(RectangleBounds Initial, RectangleBounds Effective)
{
    internal const decimal Tick = NqFuturesContract.TickSizeFixed / (decimal)MarketDataFormat.FixedPointScale;

    internal static RectangleGeometry Preview(PatternRectangle item, RectanglePreviewAxis axis,
        CandleSequencePreview sequence, PatternPresetLibrary library)
    {
        try
        {
            item.Validate(sequence);
            var options = item.Options;
            options.Validate(sequence, library, [item.Id]);
            var (left, right) = item.Horizontal(axis);
            var evaluator = new PatternPreviewEvaluator(sequence, library);
            var prices = ResolvePrices(item, evaluator, level => level.Resolve(sequence));
            var (x1, x2) = item.ExtendedHorizontal(axis, left, right);
            return new(new(left, right, prices.Top, prices.Bottom), new(x1, x2, prices.Upper, prices.Lower));
        }
        catch (Exception ex) when (ex is ArithmeticException or InvalidOperationException)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    /// <param name="market">
    /// On the market, a detection always has its rectangle: levels that come out inverted are exchanged (Top is the
    /// higher one) and equal levels give a flat rectangle. In the preview, they are a mistake of the definition.
    /// </param>
    internal static RectanglePrices ResolvePrices(PatternRectangle item, PatternPreviewEvaluator evaluator,
        Func<RectangleLevel, decimal> read, bool market = false)
    {
        try
        {
            var options = item.Options;
            decimal? top = options.UsesTop ? options.Top?.Evaluate(evaluator) ?? read(item.Top) : null;
            // Both endpoints share the same resolved price, even for conditional expressions.
            if (options.IsLine) return new(top, top, top, top);
            decimal? bottom = options.UsesBottom ? options.Bottom?.Evaluate(evaluator) ?? read(item.Bottom) : null;
            if (options.Height is >= HeightMode.PriceUp and <= HeightMode.FormulaDown)
            {
                decimal size = options.Height switch
                {
                    HeightMode.TicksUp or HeightMode.TicksDown => Tick * options.Distance,
                    HeightMode.FormulaUp or HeightMode.FormulaDown => options.Size!.Evaluate(evaluator),
                    _ => options.Distance
                };
                if (size <= 0) throw new InvalidDataException("La hauteur doit être positive.");
                if (options.UsesBottom) top = bottom + size;
                else bottom = top - size;
            }
            if (market && top < bottom) (top, bottom) = (bottom, top);
            if (!market && top <= bottom) throw new InvalidDataException("Le niveau supérieur doit dépasser le niveau inférieur.");
            decimal? Extend(decimal? price, RectangleExtension e, int direction)
            {
                if (e.Mode == ExtensionMode.None) return price;
                if (e.Mode == ExtensionMode.Open) return null;
                decimal size = e.Mode switch
                {
                    ExtensionMode.Ticks => Tick * e.Amount,
                    ExtensionMode.Price => e.Amount,
                    _ => evaluator.Number(e.Expression!, 0) is { Value: decimal value } ? value :
                        throw new InvalidDataException("Distance calculée indisponible.")
                };
                if (size <= 0) throw new InvalidDataException("Prolongement vertical non positif.");
                return price + direction * size;
            }
            return new(top, bottom, Extend(top, options.Up, 1), Extend(bottom, options.Down, -1));
        }
        catch (Exception ex) when (ex is ArithmeticException or InvalidOperationException)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }
}
