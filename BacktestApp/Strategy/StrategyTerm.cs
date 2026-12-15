using BacktestApp.Controls;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;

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
    Absolute, Negate, Add, Subtract, Multiply, Divide, Minimum, Maximum
}

/// <summary>
/// Immutable node of a typed strategy expression. Price mathematics is not
/// re-implemented: a <see cref="StrategyTermKind.Price"/> leaf embeds an existing
/// Price Action Studio <see cref="PatternTerm"/> (OHLC, presets, N − x, parameters).
/// Field use by kind: <see cref="Number"/> for constants, <see cref="Nanoseconds"/>
/// for UTC instants, durations and times of day, <see cref="Date"/>, <see cref="Day"/>,
/// <see cref="Offset"/> (N − x) for candle times, <see cref="Zone"/> for calendar kinds.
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
    DayOfWeek? Day = null)
{
    internal static int Arity(StrategyTermKind kind) => kind switch
    {
        >= StrategyTermKind.HourOf and <= StrategyTermKind.Negate => 1,
        >= StrategyTermKind.Add => 2,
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

    internal IEnumerable<StrategyTerm> Nodes()
    {
        yield return this;
        if (Left != null) foreach (var node in Left.Nodes()) yield return node;
        if (Right != null) foreach (var node in Right.Nodes()) yield return node;
    }

    /// <summary>Readable form; every calendar node shows its zone, e.g. <c>Hour(CurrentTime) [America/New_York]</c>.</summary>
    internal string Describe(Func<Guid, string> resolvePreset)
    {
        string zone = Zone == null ? "" : $" [{Zone}]";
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
            StrategyTermKind.Price => Price?.Describe(resolvePreset) ?? "?",
            StrategyTermKind.CurrentTime => "CurrentTime",
            StrategyTermKind.OpenTime or StrategyTermKind.CloseTime => $"{Kind}({bar})",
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

    internal IEnumerable<StrategyComparison> Comparisons() => Comparison != null
        ? [Comparison] : Children.SelectMany(child => child.Comparisons());

    internal string Describe(Func<Guid, string> resolvePreset)
    {
        string text = Comparison?.Describe(resolvePreset) ?? (Children.IsEmpty ? "Vrai" :
            "(" + string.Join(UseOr ? " OR " : " AND ", Children.Select(c => c.Describe(resolvePreset))) + ")");
        return Negated ? $"NOT {text}" : text;
    }
}
