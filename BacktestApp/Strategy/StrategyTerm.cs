using BacktestApp.Controls;
using BacktestApp.Timeframes;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

namespace BacktestApp.Strategy;

/// <summary>Node kinds of a strategy expression. Stored by name: new kinds can be appended anywhere.</summary>
internal enum StrategyTermKind
{
    // Constants.
    Constant, TimestampConstant, DurationConstant, TimeOfDayConstant, DateConstant, DayOfWeekConstant,
    // Sources.
    Price, CurrentTime, OpenTime, CloseTime, TickSize, TickValue, PointValue,
    // Calendar readings of an instant, always in an explicit zone.
    HourOf, MinuteOf, SecondOf, DayOf, DayOfWeekOf, DateOf, TimeOfDayOf,
    // Operations.
    Absolute, Negate, Add, Subtract, Multiply, Divide, Minimum, Maximum,
    // Characteristic of a pattern occurrence or of one of its drawings.
    ObjectField,
    // Price of a pattern line at an instant (operand: the instant).
    LinePriceAt,
    // Price expression evaluated with N = the N of a referenced occurrence (N − x stays attached to it).
    OccurrencePrice,
    // Instant at which an earlier step of the attempt was validated.
    StepValidatedAt
}

/// <summary>
/// Immutable node of a typed strategy expression. Price mathematics is not
/// re-implemented: a <see cref="StrategyTermKind.Price"/> leaf embeds an existing
/// Price Action Studio <see cref="PatternTerm"/> (OHLC, presets, N − x, parameters).
/// Field use by kind: <see cref="Number"/> for constants, <see cref="Nanoseconds"/>
/// for UTC instants, durations and times of day, <see cref="Date"/>, <see cref="Day"/>,
/// <see cref="Offset"/> (N − x) for candle times, <see cref="Zone"/> for calendar kinds,
/// <see cref="Occurrence"/>, <see cref="DrawingId"/>, <see cref="Field"/> and
/// <see cref="Live"/> for pattern objects. <see cref="Live"/> reads the drawing's
/// current state (later extensions included); otherwise the state captured with
/// the occurrence is used. <see cref="Timeframe"/> (seconds) is the timeframe in which a
/// <see cref="StrategyTermKind.Price"/>, <see cref="StrategyTermKind.OpenTime"/> or
/// <see cref="StrategyTermKind.CloseTime"/> source reads its bars; null inherits the
/// timeframe of the step that evaluates it.
/// </summary>
internal sealed record StrategyTerm(
    StrategyTermKind Kind,
    StrategyTerm? Left = null,
    StrategyTerm? Right = null,
    decimal Number = 0,
    long Nanoseconds = 0,
    string? Zone = null,
    int Offset = 0,
    PatternTerm? Price = null,
    DateOnly? Date = null,
    DayOfWeek? Day = null,
    StrategyOccurrenceReference? Occurrence = null,
    Guid? DrawingId = null,
    StrategyObjectField Field = StrategyObjectField.BarTime,
    bool Live = false,
    StrategyLineExtension Extension = StrategyLineExtension.None,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Timeframe = null)
{
    internal static int Arity(StrategyTermKind kind) => kind switch
    {
        StrategyTermKind.HourOf or StrategyTermKind.MinuteOf or StrategyTermKind.SecondOf or StrategyTermKind.DayOf or
        StrategyTermKind.DayOfWeekOf or StrategyTermKind.DateOf or StrategyTermKind.TimeOfDayOf or
        StrategyTermKind.Absolute or StrategyTermKind.Negate or StrategyTermKind.LinePriceAt => 1,
        StrategyTermKind.Add or StrategyTermKind.Subtract or StrategyTermKind.Multiply or StrategyTermKind.Divide or
        StrategyTermKind.Minimum or StrategyTermKind.Maximum => 2,
        _ => 0
    };

    internal static bool IsCalendarReading(StrategyTermKind kind) =>
        kind is >= StrategyTermKind.HourOf and <= StrategyTermKind.TimeOfDayOf;

    // Factories keep call sites short and make the zone explicit at every calendar node.
    internal static StrategyTerm Const(decimal value) => new(StrategyTermKind.Constant, Number: value);
    internal static StrategyTerm At(DateTimeOffset utc) =>
        new(StrategyTermKind.TimestampConstant, Nanoseconds: StrategyTime.FromUtc(utc));
    internal static StrategyTerm During(TimeSpan duration) =>
        new(StrategyTermKind.DurationConstant, Nanoseconds: checked(duration.Ticks * 100L));
    internal static StrategyTerm Clock(int hour, int minute, string zone, int second = 0) =>
        new(StrategyTermKind.TimeOfDayConstant, Zone: zone,
            Nanoseconds: checked(new TimeSpan(hour, minute, second).Ticks * 100L));
    internal static StrategyTerm OnDate(DateOnly date, string zone) => new(StrategyTermKind.DateConstant, Date: date, Zone: zone);
    internal static StrategyTerm On(DayOfWeek day) => new(StrategyTermKind.DayOfWeekConstant, Day: day);
    internal static StrategyTerm Of(PatternTerm price) => new(StrategyTermKind.Price, Price: price);
    internal static StrategyTerm Now() => new(StrategyTermKind.CurrentTime);
    internal static StrategyTerm OpenOf(int barsAgo = 0) => new(StrategyTermKind.OpenTime, Offset: barsAgo);
    internal static StrategyTerm CloseOf(int barsAgo = 0) => new(StrategyTermKind.CloseTime, Offset: barsAgo);
    internal static StrategyTerm Read(StrategyTermKind reading, StrategyTerm instant, string zone) =>
        IsCalendarReading(reading) ? new(reading, instant, Zone: zone)
            : throw new ArgumentOutOfRangeException(nameof(reading));
    internal static StrategyTerm Unary(StrategyTermKind kind, StrategyTerm operand) => new(kind, operand);
    internal static StrategyTerm Binary(StrategyTermKind kind, StrategyTerm left, StrategyTerm right) => new(kind, left, right);
    internal static StrategyTerm Object(StrategyOccurrenceReference occurrence, Guid drawingId, StrategyObjectField field,
        bool live = false) => new(StrategyTermKind.ObjectField, Occurrence: occurrence, DrawingId: drawingId, Field: field, Live: live);
    internal static StrategyTerm LineAt(StrategyOccurrenceReference occurrence, Guid lineId, StrategyTerm instant,
        bool live = false, StrategyLineExtension extension = StrategyLineExtension.None) =>
        new(StrategyTermKind.LinePriceAt, instant, Occurrence: occurrence, DrawingId: lineId, Live: live, Extension: extension);
    internal static StrategyTerm AtOccurrence(StrategyOccurrenceReference occurrence, PatternTerm price) =>
        new(StrategyTermKind.OccurrencePrice, Occurrence: occurrence, Price: price);
    internal static StrategyTerm StepTime(Guid stepId) =>
        new(StrategyTermKind.StepValidatedAt, Occurrence: new(Guid.Empty, StrategyOccurrenceSelector.Step, StepId: stepId));
    internal static StrategyOccurrenceReference FromStep(Guid stepId, Guid patternId) =>
        new(patternId, StrategyOccurrenceSelector.Step, StepId: stepId);
    internal static StrategyTerm OccurrenceField(StrategyOccurrenceReference occurrence, StrategyObjectField field) =>
        new(StrategyTermKind.ObjectField, Occurrence: occurrence, Field: field);

    /// <summary>Whether a node of this kind may carry its own <see cref="Timeframe"/>.</summary>
    internal static bool HasTimeframe(StrategyTermKind kind) =>
        kind is StrategyTermKind.Price or StrategyTermKind.OpenTime or StrategyTermKind.CloseTime;

    /// <summary>Copy whose source reads its bars in <paramref name="seconds"/> (null: the step's timeframe).</summary>
    internal StrategyTerm In(int? seconds) => this with { Timeframe = seconds };

    /// <summary>Copy in which every occurrence reference of the tree is rewritten by <paramref name="map"/>.</summary>
    internal StrategyTerm MapReferences(Func<StrategyOccurrenceReference, StrategyOccurrenceReference> map) => this with
    {
        Left = Left?.MapReferences(map),
        Right = Right?.MapReferences(map),
        Occurrence = Occurrence is { } reference ? map(reference) : null
    };

    internal IEnumerable<StrategyTerm> Nodes()
    {
        yield return this;
        if (Left != null) foreach (var node in Left.Nodes()) yield return node;
        if (Right != null) foreach (var node in Right.Nodes()) yield return node;
    }

    /// <summary>
    /// Readable form; every calendar node shows its zone, e.g. <c>Hour(CurrentTime) [America/New_York]</c>.
    /// <paramref name="resolvePreset"/> names presets, patterns, drawings and steps; an unknown identifier is abbreviated.
    /// </summary>
    internal string Describe(Func<Guid, string> resolvePreset)
    {
        string Name(Guid id)
        {
            try { return resolvePreset(id); }
            catch (KeyNotFoundException) { return id.ToString("N")[..8]; }
        }
        string zone = Zone == null ? "" : $" [{Zone}]";
        string frame = Timeframe is int seconds ? $" [{TimeframeCatalog.Label(seconds)}]" : "";
        string bar = Offset == 0 ? "N" : $"N − {Offset}";
        string? left = Left?.Describe(resolvePreset);
        string? right = Right?.Describe(resolvePreset);
        return Kind switch
        {
            StrategyTermKind.Constant => Number.ToString(CultureInfo.InvariantCulture),
            StrategyTermKind.TimestampConstant => StrategyTime.FormatUtc(Nanoseconds),
            StrategyTermKind.DurationConstant => StrategyTime.FormatDuration(Nanoseconds),
            StrategyTermKind.TimeOfDayConstant => StrategyTime.FormatTimeOfDay(Nanoseconds) + zone,
            StrategyTermKind.DateConstant => Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + zone,
            StrategyTermKind.DayOfWeekConstant => Day?.ToString() ?? "?",
            StrategyTermKind.Price => (Price?.Describe(resolvePreset) ?? "?") + frame,
            StrategyTermKind.ObjectField => DescribeObject(Name, Field.ToString()),
            StrategyTermKind.OccurrencePrice => DescribeObject(Name, Price?.Describe(resolvePreset) ?? "?"),
            StrategyTermKind.StepValidatedAt => $"Step[{(Occurrence is { } step ? Name(step.StepId) : "?")}].ValidatedAt",
            StrategyTermKind.LinePriceAt => DescribeObject(Name, $"PriceAt({left})") +
                (Extension == StrategyLineExtension.None ? "" : $" [prolongement {Extension}]"),
            StrategyTermKind.CurrentTime => "CurrentTime",
            StrategyTermKind.OpenTime or StrategyTermKind.CloseTime => $"{Kind}({bar})" + frame,
            StrategyTermKind.TickSize or StrategyTermKind.TickValue or StrategyTermKind.PointValue => Kind.ToString(),
            _ when IsCalendarReading(Kind) => $"{Kind.ToString()[..^2]}({left}){zone}",
            StrategyTermKind.Absolute => $"Abs({left})",
            StrategyTermKind.Negate => $"−({left})",
            StrategyTermKind.Add => $"({left} + {right})",
            StrategyTermKind.Subtract => $"({left} − {right})",
            StrategyTermKind.Multiply => $"({left} × {right})",
            StrategyTermKind.Divide => $"({left} / {right})",
            _ => $"{Kind}({left}, {right})"
        };
    }

    private string DescribeObject(Func<Guid, string> name, string member)
    {
        if (Occurrence is not { } occurrence) return "?";
        string source = occurrence.Selector == StrategyOccurrenceSelector.Step
            ? $"Step[{name(occurrence.StepId)}].{name(occurrence.PatternId)}"
            : occurrence.Back == 0 ? $"{name(occurrence.PatternId)}.Latest" : $"{name(occurrence.PatternId)}.Latest(−{occurrence.Back})";
        if (occurrence.Timeframe is int seconds) source += $" [{TimeframeCatalog.Label(seconds)}]";
        string drawing = DrawingId is Guid id ? $".{name(id)}" : "";
        string state = DrawingId == null ? "" : Live ? " (actuel)" : " (capturé)";
        return $"{source}{drawing}.{member}{state}";
    }
}

/// <summary>Typed comparison between two strategy expressions.</summary>
internal sealed record StrategyComparison(StrategyTerm Left, string Operator, StrategyTerm Right)
{
    internal static readonly string[] Operators = ["==", "!=", ">", ">=", "<", "<="];

    internal string Describe(Func<Guid, string> resolvePreset) =>
        $"{Left.Describe(resolvePreset)} {Operator} {Right.Describe(resolvePreset)}";
}

/// <summary>
/// Comparison leaf or AND/OR group, optionally negated, with the same shape as
/// <see cref="PatternRule"/>. Identifiers let a journal report each node's result.
/// </summary>
internal sealed record StrategyCondition(Guid Id, StrategyComparison? Comparison,
    ImmutableArray<StrategyCondition> Children, bool UseOr = false, bool Negated = false)
{
    internal static StrategyCondition Leaf(StrategyComparison comparison, bool negated = false) =>
        new(Guid.NewGuid(), comparison, [], Negated: negated);

    internal static StrategyCondition All(params StrategyCondition[] children) => new(Guid.NewGuid(), null, [.. children]);

    internal static StrategyCondition Any(params StrategyCondition[] children) =>
        new(Guid.NewGuid(), null, [.. children], UseOr: true);

    internal StrategyCondition Not() => this with { Negated = !Negated };

    /// <summary>
    /// This condition AND <paramref name="condition"/>: appended to a plain AND group, otherwise (leaf, OR group,
    /// negated node) both are wrapped in a new AND group so that the existing meaning is never changed.
    /// </summary>
    internal StrategyCondition And(StrategyCondition condition) =>
        Comparison == null && !UseOr && !Negated ? this with { Children = Children.Add(condition) } : All(this, condition);

    /// <summary>Empty AND group: no condition (always true).</summary>
    internal static StrategyCondition None() => All();

    internal bool IsEmpty => Comparison == null && Children.All(child => child.IsEmpty);

    internal IEnumerable<StrategyCondition> Nodes() => Children.SelectMany(child => child.Nodes()).Prepend(this);

    /// <summary>Copy in which the node having <paramref name="node"/>'s identifier is replaced.</summary>
    internal StrategyCondition Replace(StrategyCondition node) => Id == node.Id ? node
        : this with { Children = Children.Select(child => child.Replace(node)).ToImmutableArray() };

    /// <summary>Copy without the node <paramref name="id"/> (the root itself is never removed).</summary>
    internal StrategyCondition Remove(Guid id) => this with
    {
        Children = Children.Where(child => child.Id != id).Select(child => child.Remove(id)).ToImmutableArray()
    };

    /// <summary>Copy whose comparison terms are rewritten by <paramref name="map"/>.</summary>
    internal StrategyCondition Map(Func<StrategyTerm, StrategyTerm> map) => this with
    {
        Comparison = Comparison is { } c ? c with { Left = map(c.Left), Right = map(c.Right) } : null,
        Children = Children.Select(child => child.Map(map)).ToImmutableArray()
    };

    internal IEnumerable<StrategyComparison> Comparisons() => Comparison != null
        ? [Comparison] : Children.SelectMany(child => child.Comparisons());

    internal string Describe(Func<Guid, string> resolvePreset)
    {
        string text = Comparison?.Describe(resolvePreset) ?? (Children.IsEmpty ? "Vrai" :
            "(" + string.Join(UseOr ? " OR " : " AND ", Children.Select(c => c.Describe(resolvePreset))) + ")");
        return Negated ? $"NOT {text}" : text;
    }
}
