using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;
using static BacktestApp.Strategy.StrategyTermKind;
using static BacktestApp.Strategy.StrategyValueKind;

namespace BacktestApp.Strategy;

/// <summary>
/// What a strategy may read at one simulated instant: the simulated clock, the
/// closed bars (N = the latest closed bar) and the instrument. The wall clock of
/// the computer is never read. Prices are computed by the existing Price Action
/// Studio evaluator over the same closed bars.
/// </summary>
internal sealed class StrategyMarketContext
{
    private Func<int, PriceActionCandle> _read = _ => default;

    internal StrategyMarketContext(PatternPresetLibrary presets, FuturesInstrument instrument, long barDurationNanoseconds)
    {
        ArgumentNullException.ThrowIfNull(presets);
        ArgumentNullException.ThrowIfNull(instrument);
        if (barDurationNanoseconds <= 0) throw new ArgumentOutOfRangeException(nameof(barDurationNanoseconds));
        Presets = presets;
        Instrument = instrument;
        BarDurationNanoseconds = barDurationNanoseconds;
        // A one-candle sequence: price terms are evaluated relative to N, offsets reach N − x.
        Prices = PatternPreviewEvaluator.ForMarket(CandleSequencePreview.Create(0), presets, offset => _read(offset));
        Prices.BeginClosedBar(-1, -1);
    }

    internal PatternPresetLibrary Presets { get; }
    internal FuturesInstrument Instrument { get; }
    internal long BarDurationNanoseconds { get; }
    internal PatternPreviewEvaluator Prices { get; }
    internal long CurrentTimeNanoseconds { get; private set; }
    internal int ClosedCount { get; private set; }

    /// <summary>
    /// Moves to a simulated instant. <paramref name="barsAgo"/>(0) is the latest
    /// closed bar N. A bar whose close lies after <paramref name="currentTimeNanoseconds"/>
    /// is refused: it would expose future data.
    /// </summary>
    internal void MoveTo(long currentTimeNanoseconds, int closedCount, Func<int, PriceActionCandle> barsAgo)
    {
        ArgumentNullException.ThrowIfNull(barsAgo);
        if (closedCount < 0) throw new ArgumentOutOfRangeException(nameof(closedCount));
        if (closedCount > 0 && CloseTimeOf(barsAgo(0)) > currentTimeNanoseconds)
            throw new InvalidOperationException("La bougie N n'est pas encore clôturée à l'instant simulé.");
        CurrentTimeNanoseconds = currentTimeNanoseconds;
        ClosedCount = closedCount;
        _read = barsAgo;
        // Clears the price caches: values are only reused within one instant.
        Prices.BeginClosedBar(closedCount - 1, closedCount - 1);
    }

    internal PriceActionCandle? ClosedBar(int barsAgo) =>
        barsAgo >= 0 && barsAgo < ClosedCount ? _read(barsAgo) : null;

    /// <summary>Last nanosecond covered by a bar, the same convention as pattern confirmations and the replay cutoff.</summary>
    internal long CloseTimeOf(PriceActionCandle bar) => checked(bar.TimestampNanoseconds + BarDurationNanoseconds - 1);
}

/// <summary>
/// Type-checks and evaluates strategy expressions and conditions. Results reuse
/// <see cref="PatternResult{T}"/>: a value, an evaluation error, or an
/// unavailable datum (<c>Missing</c>), which callers must keep distinct.
/// Groups use three-valued logic: a false operand decides an AND, a true
/// operand decides an OR, otherwise an unavailable or erroneous operand makes
/// the group unavailable or erroneous (an error wins over unavailability).
/// </summary>
internal sealed class StrategyExpressionEvaluator
{
    private sealed class UnavailableException(string message) : Exception(message);

    private readonly StrategyMarketContext _context;
    private readonly Dictionary<Guid, PatternResult<bool>> _results = [];

    internal StrategyExpressionEvaluator(StrategyMarketContext context) =>
        _context = context ?? throw new ArgumentNullException(nameof(context));

    /// <summary>Result of every condition node of the last evaluation, for diagnostics.</summary>
    internal PatternResult<bool> ResultFor(Guid conditionId) => _results[conditionId];

    // ───────────────────────────── Type checking ─────────────────────────────

    /// <summary>Validates a condition tree before any evaluation; throws with an explicit message.</summary>
    internal static void Check(StrategyCondition condition, PatternPresetLibrary presets)
    {
        if (condition.Comparison is { } comparison) Check(comparison, presets);
        else foreach (var child in condition.Children) Check(child, presets);
    }

    internal static void Check(StrategyComparison comparison, PatternPresetLibrary presets)
    {
        if (!StrategyComparison.Operators.Contains(comparison.Operator))
            throw new InvalidOperationException($"Opérateur inconnu : {comparison.Operator}.");
        var left = TypeOf(comparison.Left, presets);
        var right = TypeOf(comparison.Right, presets);
        if (left.Kind != right.Kind)
            throw new InvalidOperationException($"Comparaison impossible entre {left} et {right}.");
        StrategyType.MergeZones(left.Zone, right.Zone);
    }

    internal static StrategyType TypeOf(StrategyTerm term, PatternPresetLibrary presets)
    {
        int arity = StrategyTerm.Arity(term.Kind);
        if (!Enum.IsDefined(term.Kind) || (term.Left != null) != (arity > 0) || (term.Right != null) != (arity == 2))
            throw new InvalidOperationException("Expression incomplète.");
        if (term.Kind is not (TimeOfDayConstant or DateConstant) && !StrategyTerm.IsCalendarReading(term.Kind) &&
            term.Zone != null)
            throw new InvalidOperationException($"{term.Kind} ne porte pas de fuseau horaire.");

        switch (term.Kind)
        {
            case Constant: return new(Number);
            case TimestampConstant:
                if (term.Nanoseconds < 0) throw new InvalidOperationException("Horodatage antérieur à 1970.");
                return new(Timestamp);
            case DurationConstant: return new(Duration);
            case TimeOfDayConstant:
                if (term.Nanoseconds is < 0 or >= StrategyValue.NanosecondsPerDay)
                    throw new InvalidOperationException("Heure hors de la journée.");
                return new(TimeOfDay, RequireZone(term));
            case DateConstant:
                if (term.Date == null) throw new InvalidOperationException("Choisissez une date.");
                return new(Date, RequireZone(term));
            case DayOfWeekConstant:
                if (term.Day is not DayOfWeek day || !Enum.IsDefined(day))
                    throw new InvalidOperationException("Choisissez un jour de la semaine.");
                return new(StrategyValueKind.DayOfWeek);
            case Price:
                if (term.Price == null) throw new InvalidOperationException("Choisissez une expression de prix.");
                presets.ValidateTerms(null, "Stratégie", term.Price);
                return new(Number);
            case CurrentTime: return new(Timestamp);
            case OpenTime or CloseTime:
                if (term.Offset < 0) throw new InvalidOperationException("Décalage de bougie négatif.");
                return new(Timestamp);
            case TickSize or TickValue or PointValue: return new(Number);
        }

        var left = TypeOf(term.Left!, presets);
        if (StrategyTerm.IsCalendarReading(term.Kind))
        {
            if (left.Kind != Timestamp)
                throw new InvalidOperationException($"{term.Kind} s'applique à un instant, pas à {left}.");
            string zone = RequireZone(term);
            return term.Kind switch
            {
                StrategyTermKind.DayOfWeekOf => new(StrategyValueKind.DayOfWeek, zone),
                DateOf => new(Date, zone),
                TimeOfDayOf => new(TimeOfDay, zone),
                _ => new(Number, zone)
            };
        }
        if (arity == 1)
        {
            if (left.Kind is not (Number or Duration))
                throw new InvalidOperationException($"{term.Kind} ne s'applique pas à {left}.");
            return left;
        }

        var right = TypeOf(term.Right!, presets);
        string? merged = StrategyType.MergeZones(left.Zone, right.Zone);
        StrategyValueKind? result = (term.Kind, left.Kind, right.Kind) switch
        {
            (Minimum or Maximum, var a, var b) when a == b => a,
            (_, Number, Number) => Number,
            (Add, Timestamp, Duration) or (Add, Duration, Timestamp) => Timestamp,
            (Add or Subtract, Duration, Duration) => Duration,
            (Subtract, Timestamp, Timestamp) => Duration,
            (Subtract, Timestamp, Duration) => Timestamp,
            (Subtract, TimeOfDay, TimeOfDay) or (Subtract, Date, Date) => Duration,
            (Multiply, Duration, Number) or (Multiply, Number, Duration) => Duration,
            (Divide, Duration, Number) => Duration,
            (Divide, Duration, Duration) => Number,
            _ => null
        };
        if (result is not StrategyValueKind kind)
            throw new InvalidOperationException($"Opération {term.Kind} impossible entre {left} et {right}.");
        // An instant or a duration is absolute; only calendar values keep their zone.
        return new(kind, kind is Timestamp or Duration ? null : merged);
    }

    private static string RequireZone(StrategyTerm term)
    {
        if (string.IsNullOrEmpty(term.Zone))
            throw new InvalidOperationException($"{term.Kind} : choisissez explicitement un fuseau horaire.");
        if (!StrategyTime.IsSupported(term.Zone))
            throw new InvalidOperationException($"Fuseau horaire non pris en charge : {term.Zone}.");
        return term.Zone;
    }

    // ────────────────────────────── Evaluation ───────────────────────────────

    internal PatternResult<bool> Evaluate(StrategyCondition condition)
    {
        _results.Clear();
        return Visit(condition);
    }

    private PatternResult<bool> Visit(StrategyCondition condition)
    {
        PatternResult<bool> result;
        if (condition.Comparison is { } comparison)
        {
            result = Compare(comparison);
        }
        else
        {
            // Every branch is visited so that each node has a reportable result.
            bool decided = false, anyFailure = false;
            PatternResult<bool> failure = default;
            foreach (var child in condition.Children)
            {
                var part = Visit(child);
                if (part.Value is bool truth)
                {
                    if (truth == condition.UseOr) decided = true;
                }
                else if (!anyFailure || (failure.Missing && !part.Missing))
                {
                    failure = part;
                    anyFailure = true;
                }
            }
            // AND: one false decides. OR: one true decides.
            result = decided ? new(condition.UseOr) : anyFailure ? failure : new(!condition.UseOr || condition.Children.IsEmpty);
        }
        if (condition.Negated && result.Value is bool value && (condition.Comparison != null || !condition.Children.IsEmpty))
            result = new(!value);
        _results[condition.Id] = result;
        return result;
    }

    private PatternResult<bool> Compare(StrategyComparison comparison)
    {
        var left = Evaluate(comparison.Left);
        var right = Evaluate(comparison.Right);
        if (left.Value is not StrategyValue a || right.Value is not StrategyValue b)
        {
            var failure = left.Value == null && (!left.Missing || right.Value != null) ? left : right;
            return new(null, failure.Error, failure.Missing);
        }
        try
        {
            int order = a.CompareTo(b);
            return comparison.Operator switch
            {
                "==" => new(order == 0),
                "!=" => new(order != 0),
                ">" => new(order > 0),
                ">=" => new(order >= 0),
                "<" => new(order < 0),
                "<=" => new(order <= 0),
                _ => new(null, $"Opérateur inconnu : {comparison.Operator}.")
            };
        }
        catch (InvalidOperationException e) { return new(null, e.Message); }
    }

    internal PatternResult<StrategyValue> Evaluate(StrategyTerm term)
    {
        try { return new(Calculate(term)); }
        catch (UnavailableException e) { return new(null, e.Message, true); }
        catch (InvalidOperationException e) { return new(null, e.Message); }
        catch (DivideByZeroException) { return new(null, "Division par zéro."); }
        catch (OverflowException) { return new(null, "Dépassement numérique."); }
    }

    private StrategyValue Calculate(StrategyTerm term)
    {
        switch (term.Kind)
        {
            case Constant: return StrategyValue.OfNumber(term.Number);
            case TimestampConstant: return StrategyValue.OfTimestamp(term.Nanoseconds);
            case DurationConstant: return StrategyValue.OfDuration(term.Nanoseconds);
            case TimeOfDayConstant: return StrategyValue.OfTimeOfDay(term.Nanoseconds, RequireZone(term));
            case DateConstant: return StrategyValue.OfDate(term.Date ?? throw new InvalidOperationException("Date absente."), RequireZone(term));
            case DayOfWeekConstant: return StrategyValue.OfDayOfWeek(term.Day ?? throw new InvalidOperationException("Jour absent."));
            case Price:
            {
                var price = _context.Prices.Number(term.Price ?? throw new InvalidOperationException("Prix absent."), 0);
                if (price.Value is decimal value) return StrategyValue.OfNumber(value);
                throw price.Missing ? new UnavailableException(price.Error ?? "Prix indisponible.")
                    : new InvalidOperationException(price.Error ?? "Prix invalide.");
            }
            case CurrentTime: return StrategyValue.OfTimestamp(_context.CurrentTimeNanoseconds);
            case OpenTime or CloseTime:
            {
                var bar = _context.ClosedBar(term.Offset) ??
                    throw new UnavailableException($"Historique insuffisant pour N − {term.Offset}.");
                return StrategyValue.OfTimestamp(term.Kind == OpenTime ? bar.TimestampNanoseconds : _context.CloseTimeOf(bar));
            }
            case TickSize:
                return _context.Instrument.HasValidTickSize ? StrategyValue.OfNumber(_context.Instrument.TickSize)
                    : throw new InvalidOperationException("Taille de tick invalide.");
            case TickValue:
                return StrategyValue.OfNumber(_context.Instrument.TickValue ?? throw new UnavailableException("Valeur du tick indisponible."));
            case PointValue:
                return StrategyValue.OfNumber(_context.Instrument.PointValue ?? throw new UnavailableException("Valeur du point indisponible."));
        }

        var left = Calculate(term.Left!);
        if (StrategyTerm.IsCalendarReading(term.Kind)) return Read(term.Kind, left, RequireZone(term));
        if (StrategyTerm.Arity(term.Kind) == 1)
        {
            return (term.Kind, left.Kind) switch
            {
                (Absolute, Number) => left with { Number = Math.Abs(left.Number) },
                (Absolute, Duration) => left with { Integer = Math.Abs(left.Integer) },
                (Negate, Number) => left with { Number = -left.Number },
                (Negate, Duration) => left with { Integer = checked(-left.Integer) },
                _ => throw new InvalidOperationException($"{term.Kind} ne s'applique pas à {left.Kind}.")
            };
        }
        return Combine(term.Kind, left, Calculate(term.Right!));
    }

    private static StrategyValue Read(StrategyTermKind reading, StrategyValue instant, string zone)
    {
        if (instant.Kind != Timestamp) throw new InvalidOperationException($"{reading} s'applique à un instant.");
        var (local, extra) = StrategyTime.ToLocal(instant.Integer, zone);
        return reading switch
        {
            HourOf => StrategyValue.OfNumber(local.Hour, zone),
            MinuteOf => StrategyValue.OfNumber(local.Minute, zone),
            SecondOf => StrategyValue.OfNumber(local.Second, zone),
            DayOf => StrategyValue.OfNumber(local.Day, zone),
            StrategyTermKind.DayOfWeekOf => StrategyValue.OfDayOfWeek(local.DayOfWeek, zone),
            DateOf => StrategyValue.OfDate(DateOnly.FromDateTime(local), zone),
            TimeOfDayOf => StrategyValue.OfTimeOfDay(checked(local.TimeOfDay.Ticks * 100L + extra), zone),
            _ => throw new InvalidOperationException("Lecture calendaire inconnue.")
        };
    }

    private static StrategyValue Combine(StrategyTermKind operation, StrategyValue a, StrategyValue b)
    {
        string? zone = StrategyType.MergeZones(a.Zone, b.Zone);
        static long Round(decimal value) => checked((long)decimal.Round(value, 0, MidpointRounding.AwayFromZero));
        switch (operation, a.Kind, b.Kind)
        {
            case (Minimum, var x, var y) when x == y: return a.CompareTo(b) <= 0 ? a with { Zone = zone } : b with { Zone = zone };
            case (Maximum, var x, var y) when x == y: return a.CompareTo(b) >= 0 ? a with { Zone = zone } : b with { Zone = zone };
            case (Add, Number, Number): return StrategyValue.OfNumber(a.Number + b.Number, zone);
            case (Subtract, Number, Number): return StrategyValue.OfNumber(a.Number - b.Number, zone);
            case (Multiply, Number, Number): return StrategyValue.OfNumber(a.Number * b.Number, zone);
            case (Divide, Number, Number): return StrategyValue.OfNumber(a.Number / b.Number, zone);
            case (Add, Timestamp, Duration): return StrategyValue.OfTimestamp(checked(a.Integer + b.Integer));
            case (Add, Duration, Timestamp): return StrategyValue.OfTimestamp(checked(a.Integer + b.Integer));
            case (Add, Duration, Duration): return StrategyValue.OfDuration(checked(a.Integer + b.Integer));
            case (Subtract, Duration, Duration): return StrategyValue.OfDuration(checked(a.Integer - b.Integer));
            case (Subtract, Timestamp, Timestamp): return StrategyValue.OfDuration(checked(a.Integer - b.Integer));
            case (Subtract, Timestamp, Duration): return StrategyValue.OfTimestamp(checked(a.Integer - b.Integer));
            case (Subtract, TimeOfDay, TimeOfDay): return StrategyValue.OfDuration(checked(a.Integer - b.Integer));
            case (Subtract, Date, Date): return StrategyValue.OfDuration(checked((a.Integer - b.Integer) * StrategyValue.NanosecondsPerDay));
            case (Multiply, Duration, Number): return StrategyValue.OfDuration(Round(a.Integer * b.Number));
            case (Multiply, Number, Duration): return StrategyValue.OfDuration(Round(a.Number * b.Integer));
            case (Divide, Duration, Number): return StrategyValue.OfDuration(Round(a.Integer / b.Number));
            case (Divide, Duration, Duration): return StrategyValue.OfNumber(a.Integer / (decimal)b.Integer);
            default: throw new InvalidOperationException($"Opération {operation} impossible entre {a.Kind} et {b.Kind}.");
        }
    }
}
