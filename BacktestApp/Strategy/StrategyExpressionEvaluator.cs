using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;
using static BacktestApp.Strategy.StrategyTermKind;
using static BacktestApp.Strategy.StrategyValueKind;

namespace BacktestApp.Strategy;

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
    // Run-time guard of the bar-opening rule, computed once per price expression.
    private readonly Dictionary<PatternTerm, bool> _availableAtOpen = new(ReferenceEqualityComparer.Instance);

    internal StrategyExpressionEvaluator(StrategyMarketContext context) =>
        _context = context ?? throw new ArgumentNullException(nameof(context));

    /// <summary>Result of every condition node of the last evaluation, for diagnostics.</summary>
    internal PatternResult<bool> ResultFor(Guid conditionId) => _results[conditionId];

    // ───────────────────────────── Type checking ─────────────────────────────

    /// <summary>
    /// Validates a condition tree before any evaluation; throws with an explicit
    /// message. With <see cref="StrategyEvaluationMode.OnBarOpen"/>, any reading of
    /// N other than its open price or open time is refused for the sources whose bar
    /// opens with the step's bar: those of the step's timeframe (<paramref name="stepTimeframe"/>)
    /// and of the timeframes that divide it. A source of another timeframe is only
    /// unavailable at the instants where its own bar opens, which the evaluation reports.
    /// </summary>
    internal static void Check(StrategyCondition condition, PatternPresetLibrary presets,
        StrategyEvaluationMode mode = StrategyEvaluationMode.OnBarClose, StrategyReferenceScope? scope = null,
        int? stepTimeframe = null)
    {
        if (condition.Comparison is { } comparison) Check(comparison, presets, mode, scope, stepTimeframe);
        else foreach (var child in condition.Children) Check(child, presets, mode, scope, stepTimeframe);
    }

    internal static void Check(StrategyComparison comparison, PatternPresetLibrary presets,
        StrategyEvaluationMode mode = StrategyEvaluationMode.OnBarClose, StrategyReferenceScope? scope = null,
        int? stepTimeframe = null)
    {
        if (!StrategyComparison.Operators.Contains(comparison.Operator))
            throw new InvalidOperationException($"Opérateur inconnu : {comparison.Operator}.");
        var left = TypeOf(comparison.Left, presets);
        var right = TypeOf(comparison.Right, presets);
        if (left.Kind != right.Kind)
            throw new InvalidOperationException($"Comparaison impossible entre {left} et {right}.");
        StrategyType.MergeZones(left.Zone, right.Zone);
        foreach (var node in comparison.Left.Nodes().Concat(comparison.Right.Nodes()))
        {
            if (mode == StrategyEvaluationMode.OnBarOpen && OpensWithStep(node.Timeframe, stepTimeframe) &&
                UnavailableAtOpen(node, presets) is string reason)
                throw new InvalidOperationException(reason);
            if (scope != null) CheckReference(node, scope);
        }
    }

    /// <summary>
    /// Verifies that a node refers to a saved pattern, to one of its drawings with
    /// the right shape, and only to a step placed before. Nothing is replaced silently.
    /// </summary>
    internal static void CheckReference(StrategyTerm node, StrategyReferenceScope scope)
    {
        if (node.Occurrence is not { } reference) return;
        if (reference.Selector == StrategyOccurrenceSelector.Step)
        {
            var step = scope.EarlierSteps.FirstOrDefault(s => s.Id == reference.StepId) ??
                throw new InvalidOperationException("Référence à une étape supprimée ou placée après cette condition.");
            if (node.Kind != StepValidatedAt && step.PatternId != reference.PatternId)
                throw new InvalidOperationException($"L'étape {step.Name} ne retient pas ce pattern.");
        }
        if (node.Kind == StepValidatedAt) return;
        if (!scope.Patterns.TryGetValue(reference.PatternId, out var pattern))
            throw new InvalidOperationException("Pattern référencé introuvable : il a été supprimé ou n'est plus enregistré.");
        if (node.DrawingId is not Guid drawingId) return;
        var drawing = pattern.Rectangles.FirstOrDefault(d => d.Id == drawingId) ??
            throw new InvalidOperationException($"Dessin introuvable dans le pattern {pattern.Name}.");
        bool lineOnly = node.Kind == LinePriceAt || node.Field >= StrategyObjectField.Price1;
        if (lineOnly && !drawing.Options.IsLine)
            throw new InvalidOperationException($"{(node.Kind == LinePriceAt ? "PriceAt" : node.Field)} concerne une ligne, pas un rectangle.");
    }

    /// <summary>Whether the bar of a source of <paramref name="source"/> always opens when the step's bar opens.</summary>
    private static bool OpensWithStep(int? source, int? step) =>
        source is not int own || step is int frame && own > 0 && frame % own == 0;

    /// <summary>Why a node cannot be evaluated when N has just opened, or null if it can.</summary>
    private static string? UnavailableAtOpen(StrategyTerm node, PatternPresetLibrary presets) => node switch
    {
        { Kind: CloseTime, Offset: 0 } => "À l'ouverture, CloseTime(N) n'existe pas encore.",
        { Kind: Price, Price: { } price } when !StrategyPriceReads.AvailableAtOpen(price, presets) =>
            $"À l'ouverture, seul Open(N) est disponible pour N : {price.Describe(presets.Resolve)}.",
        _ => null
    };

    internal static StrategyType TypeOf(StrategyTerm term, PatternPresetLibrary presets)
    {
        int arity = StrategyTerm.Arity(term.Kind);
        if (!Enum.IsDefined(term.Kind) || (term.Left != null) != (arity > 0) || (term.Right != null) != (arity == 2))
            throw new InvalidOperationException("Expression incomplète.");
        if (term.Kind is not (TimeOfDayConstant or DateConstant) && !StrategyTerm.IsCalendarReading(term.Kind) &&
            term.Zone != null)
            throw new InvalidOperationException($"{term.Kind} ne porte pas de fuseau horaire.");
        if (term.Timeframe is int timeframe)
        {
            if (!StrategyTerm.HasTimeframe(term.Kind))
                throw new InvalidOperationException($"{term.Kind} ne porte pas de timeframe.");
            if (timeframe <= 0) throw new InvalidOperationException("Timeframe de source invalide.");
        }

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
            case ObjectField: return new(ObjectFieldType(term));
            case OccurrencePrice:
                CheckOccurrence(term);
                if (term.DrawingId != null || term.Price == null)
                    throw new InvalidOperationException("Choisissez l'expression de prix de l'occurrence.");
                presets.ValidateTerms(null, "Stratégie", term.Price);
                return new(Number);
            case StepValidatedAt:
                if (term.Occurrence is not { Selector: StrategyOccurrenceSelector.Step } step || step.StepId == Guid.Empty ||
                    step.PatternId != Guid.Empty || step.Back != 0 || step.Timeframe != null)
                    throw new InvalidOperationException("Choisissez l'étape.");
                return new(Timestamp);
            case LinePriceAt:
            {
                if (term.Field != StrategyObjectField.BarTime || !Enum.IsDefined(term.Extension))
                    throw new InvalidOperationException("Paramètres de ligne invalides.");
                CheckOccurrence(term);
                if (term.DrawingId == null) throw new InvalidOperationException("Choisissez la ligne de l'occurrence.");
                var instant = TypeOf(term.Left!, presets);
                if (instant.Kind != Timestamp)
                    throw new InvalidOperationException($"PriceAt attend un instant, pas {instant}.");
                return new(Number);
            }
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

    private static void CheckOccurrence(StrategyTerm term)
    {
        if (term.Occurrence is not { } occurrence || occurrence.PatternId == Guid.Empty)
            throw new InvalidOperationException("Choisissez le pattern de l'objet.");
        if (!Enum.IsDefined(occurrence.Selector) || occurrence.Back < 0 ||
            (occurrence.Selector == StrategyOccurrenceSelector.Step) == (occurrence.StepId == Guid.Empty) ||
            occurrence.Timeframe is <= 0)
            throw new InvalidOperationException("Référence d'occurrence invalide.");
        if (occurrence.Selector == StrategyOccurrenceSelector.Step && occurrence.Timeframe != null)
            throw new InvalidOperationException("Une occurrence retenue par une étape garde le timeframe de cette étape.");
    }

    private static StrategyValueKind ObjectFieldType(StrategyTerm term)
    {
        CheckOccurrence(term);
        if (term.Extension != StrategyLineExtension.None)
            throw new InvalidOperationException("Le prolongement concerne seulement PriceAt.");
        if (!Enum.IsDefined(term.Field)) throw new InvalidOperationException("Caractéristique inconnue.");
        bool occurrenceLevel = term.Field is StrategyObjectField.BarTime or StrategyObjectField.DetectedAt;
        if (occurrenceLevel != (term.DrawingId == null))
            throw new InvalidOperationException(occurrenceLevel
                ? $"{term.Field} concerne l'occurrence, pas un dessin."
                : $"{term.Field} : choisissez le rectangle ou la ligne de l'occurrence.");
        return term.Field switch
        {
            StrategyObjectField.BarTime or StrategyObjectField.DetectedAt or StrategyObjectField.Start or
                StrategyObjectField.End or StrategyObjectField.MidTime or
                StrategyObjectField.Time1 or StrategyObjectField.Time2 => Timestamp,
            StrategyObjectField.Duration => Duration,
            _ => Number
        };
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
                var expression = term.Price ?? throw new InvalidOperationException("Prix absent.");
                var source = _context.ForTimeframe(term.Timeframe);
                if (source.IsBarOpening && !AvailableAtOpen(expression))
                    throw new UnavailableException("Seul Open(N) existe à l'ouverture de N.");
                var price = source.Prices.Number(expression, 0);
                if (price.Value is decimal value) return StrategyValue.OfNumber(value);
                throw price.Missing ? new UnavailableException(price.Error ?? "Prix indisponible.")
                    : new InvalidOperationException(price.Error ?? "Prix invalide.");
            }
            case CurrentTime: return StrategyValue.OfTimestamp(_context.CurrentTimeNanoseconds);
            case OpenTime or CloseTime:
            {
                var source = _context.ForTimeframe(term.Timeframe);
                var bar = source.Bar(term.Offset) ??
                    throw new UnavailableException($"Historique insuffisant pour N − {term.Offset}.");
                if (term.Kind == CloseTime && source.IsForming(term.Offset))
                    throw new UnavailableException("La bougie N n'est pas encore clôturée.");
                return StrategyValue.OfTimestamp(term.Kind == OpenTime ? bar.TimestampNanoseconds : source.CloseTimeOf(bar));
            }
            case ObjectField: return ReadObject(term);
            case LinePriceAt: return LinePrice(term);
            case OccurrencePrice:
            {
                var occurrence = AvailableOccurrence(term);
                // N − x stays attached to the occurrence, in the timeframe where it was detected.
                var price = _context.ForTimeframe(occurrence.TimeframeSeconds).PriceAtRank(term.Price!, occurrence.Rank);
                if (price.Value is decimal value) return StrategyValue.OfNumber(value);
                throw price.Missing ? new UnavailableException(price.Error ?? "Prix indisponible.")
                    : new InvalidOperationException(price.Error ?? "Prix invalide.");
            }
            case StepValidatedAt:
            {
                var stepId = term.Occurrence!.StepId;
                if (!_context.Steps.TryGetValue(stepId, out var binding) ||
                    binding.ValidatedAtNanoseconds > _context.CurrentTimeNanoseconds)
                    throw new UnavailableException("Étape pas encore validée.");
                return StrategyValue.OfTimestamp(binding.ValidatedAtNanoseconds);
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

    // ─────────────────────────── Pattern objects ────────────────────────────

    private StrategyOccurrence ResolveOccurrence(StrategyOccurrenceReference reference)
    {
        if (reference.Selector == StrategyOccurrenceSelector.Step)
        {
            if (!_context.Steps.TryGetValue(reference.StepId, out var binding) ||
                binding.ValidatedAtNanoseconds > _context.CurrentTimeNanoseconds)
                throw new UnavailableException("Étape pas encore validée.");
            var retained = binding.Occurrence ?? throw new InvalidOperationException("Cette étape n'a retenu aucune occurrence.");
            if (retained.PatternId != reference.PatternId)
                throw new InvalidOperationException("L'étape a retenu un autre pattern.");
            return retained;
        }
        var source = _context.ForTimeframe(reference.Timeframe).Occurrences ??
            throw new InvalidOperationException("Aucune source d'occurrences.");
        return source.Latest(reference.PatternId, reference.Back, _context.CurrentTimeNanoseconds) ??
            throw new UnavailableException(reference.Back == 0
                ? "Aucune occurrence disponible." : $"Moins de {reference.Back + 1} occurrences disponibles.");
    }

    private StrategyOccurrence AvailableOccurrence(StrategyTerm term)
    {
        var occurrence = ResolveOccurrence(term.Occurrence!);
        if (occurrence.AvailableAtNanoseconds > _context.CurrentTimeNanoseconds)
            throw new UnavailableException("Occurrence pas encore disponible.");
        return occurrence;
    }

    private StrategyObjectSnapshot Drawing(StrategyTerm term, StrategyOccurrence occurrence)
    {
        var drawingId = term.DrawingId!.Value;
        var snapshot = (term.Live
                ? (_context.ForTimeframe(occurrence.TimeframeSeconds).Occurrences ??
                        throw new InvalidOperationException("Aucune source d'occurrences."))
                    .Live(occurrence.Key, drawingId)
                : occurrence.Object(drawingId)) ??
            throw new UnavailableException("Ce dessin n'existe pas pour cette occurrence.");
        if (term.Live && snapshot.State.Deleted) throw new UnavailableException("Dessin supprimé par une invalidation.");
        return snapshot;
    }

    /// <summary>
    /// Geometry of a pattern line. Pattern lines are horizontal (one level for both
    /// ends). An open side is unbounded; a side still pending is known to reach at
    /// least the current instant, so later instants are unavailable.
    /// </summary>
    private StrategyLineGeometry Line(StrategyObjectSnapshot snapshot, out long? knownThrough)
    {
        if (snapshot.Shape != StrategyObjectShape.Line) throw new InvalidOperationException("Ce dessin n'est pas une ligne.");
        var state = snapshot.State;
        decimal level = state.Prices.Upper ?? throw new UnavailableException("Ligne sans niveau de prix.");
        if (state.Times.Start.Pending) throw new UnavailableException("Début de la ligne pas encore connu.");
        knownThrough = state.Times.End.Pending ? _context.CurrentTimeNanoseconds : null;
        return new(state.Times.Start.Time, level, state.Times.End.Pending ? null : state.Times.End.Time, level);
    }

    private StrategyValue LinePrice(StrategyTerm term)
    {
        var instant = Calculate(term.Left!);
        if (instant.Kind != Timestamp) throw new InvalidOperationException("PriceAt attend un instant.");
        var line = Line(Drawing(term, AvailableOccurrence(term)), out long? knownThrough);
        if (instant.Integer > knownThrough) throw new UnavailableException("Fin de la ligne pas encore connue à cet instant.");
        return StrategyValue.OfNumber(line.PriceAt(instant.Integer, term.Extension, out string? reason) ??
            throw new UnavailableException(reason!));
    }

    private StrategyValue ReadObject(StrategyTerm term)
    {
        var occurrence = AvailableOccurrence(term);
        switch (term.Field)
        {
            case StrategyObjectField.BarTime: return StrategyValue.OfTimestamp(occurrence.Key.BarTimestampNanoseconds);
            case StrategyObjectField.DetectedAt: return StrategyValue.OfTimestamp(occurrence.AvailableAtNanoseconds);
        }
        var snapshot = Drawing(term, occurrence);
        var state = snapshot.State;
        if (term.Field >= StrategyObjectField.Price1)
        {
            var line = Line(snapshot, out _);
            long Point(long? time, string side) => time ?? throw new UnavailableException($"Extrémité {side} ouverte ou pas encore connue.");
            return term.Field switch
            {
                StrategyObjectField.Price1 => StrategyValue.OfNumber(line.Price1),
                StrategyObjectField.Price2 => StrategyValue.OfNumber(line.Price2),
                StrategyObjectField.Time1 => StrategyValue.OfTimestamp(Point(line.Time1, "gauche")),
                StrategyObjectField.Time2 => StrategyValue.OfTimestamp(Point(line.Time2, "droite")),
                StrategyObjectField.MinPrice => StrategyValue.OfNumber(line.MinPrice),
                StrategyObjectField.MaxPrice => StrategyValue.OfNumber(line.MaxPrice),
                StrategyObjectField.PriceChange => StrategyValue.OfNumber(line.Price2 - line.Price1),
                _ => StrategyValue.OfNumber(line.SlopePerMinute ?? throw new UnavailableException("Pente indéfinie."))
            };
        }

        decimal Price(decimal? value, string side) => value ??
            throw new UnavailableException($"Limite {side} ouverte : aucun prix.");
        long Time(RectangleMoment moment, string side) => moment.Pending
            ? throw new UnavailableException($"Limite {side} pas encore connue.")
            : moment.Time ?? throw new UnavailableException($"Limite {side} ouverte : aucune date.");
        decimal Top() => Price(state.Prices.Upper, "haute");
        decimal Bottom() => Price(state.Prices.Lower, "basse");
        long Start() => Time(state.Times.Start, "gauche");
        long End() => Time(state.Times.End, "droite");

        return term.Field switch
        {
            StrategyObjectField.Top => StrategyValue.OfNumber(Top()),
            StrategyObjectField.Bottom => StrategyValue.OfNumber(Bottom()),
            StrategyObjectField.InitialTop => StrategyValue.OfNumber(Price(state.Prices.Top, "haute initiale")),
            StrategyObjectField.InitialBottom => StrategyValue.OfNumber(Price(state.Prices.Bottom, "basse initiale")),
            StrategyObjectField.Midpoint => StrategyValue.OfNumber((Top() + Bottom()) / 2),
            StrategyObjectField.Height => StrategyValue.OfNumber(Top() - Bottom()),
            StrategyObjectField.HeightTicks => _context.Instrument.HasValidTickSize
                ? StrategyValue.OfNumber((Top() - Bottom()) / _context.Instrument.TickSize)
                : throw new InvalidOperationException("Taille de tick invalide."),
            StrategyObjectField.Start => StrategyValue.OfTimestamp(Start()),
            StrategyObjectField.End => StrategyValue.OfTimestamp(End()),
            StrategyObjectField.Duration => StrategyValue.OfDuration(checked(End() - Start())),
            StrategyObjectField.MidTime => StrategyValue.OfTimestamp(checked(Start() + (End() - Start()) / 2)),
            _ => throw new InvalidOperationException("Caractéristique inconnue.")
        };
    }

    private bool AvailableAtOpen(PatternTerm expression)
    {
        if (!_availableAtOpen.TryGetValue(expression, out bool available))
            _availableAtOpen[expression] = available = StrategyPriceReads.AvailableAtOpen(expression, _context.Presets);
        return available;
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
