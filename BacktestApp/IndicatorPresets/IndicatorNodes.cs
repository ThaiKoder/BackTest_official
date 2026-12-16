using MarketData.Core.Trades;
using System;
using System.Collections.Generic;

namespace BacktestApp.IndicatorPresets;

internal enum IndicatorValueKind { Number, Bool, Side, Reset, Ohlc }

/// <summary>Rate at which a series produces values: compile-time constant, each trade, or each candle.</summary>
internal enum IndicatorFrequency { Constant = 0, Tick = 1, Bar = 2 }

/// <summary>Market data a node can read: candle fields and fields of the current trade.</summary>
internal enum IndicatorField
{
    Open, High, Low, Close, Volume, BuyVolume, SellVolume, UnknownVolume, TradeCount, PriceVolume, PriceSquaredVolume,
    Timestamp, Time, DayOfWeek, BarIndex,
    Price, Size, Side
}

/// <summary>
/// Values visible to the nodes during one evaluation: the forming or closed candle (its trade statistics are
/// accumulated from the trades already received) and, on the trade path, the current trade.
/// </summary>
internal sealed class IndicatorContext(IndicatorSessionCalendar calendar)
{
    internal IndicatorSessionCalendar Calendar { get; } = calendar;
    internal bool TradesAvailable;
    internal long BarTimestamp;
    internal long BarIndex = -1;
    internal double Open = double.NaN, High = double.NaN, Low = double.NaN, Close = double.NaN, Volume = double.NaN;
    internal double BuyVolume, SellVolume, UnknownVolume, TradeCount, PriceVolume, PriceSquaredVolume;
    internal TradePrint Trade;
    private long _offsetBucket = long.MinValue;
    private long _offsetNs;

    /// <summary>Local clock (HHMM) and ISO day of week of the candle; the UTC offset is cached per quarter hour.</summary>
    internal void LocalClock(out int time, out int dayOfWeek)
    {
        const long quarter = 15 * MarketData.Core.MarketDataFormat.NanosecondsPerMinute;
        const long day = MarketData.Core.MarketDataFormat.NanosecondsPerDay;
        long bucket = Math.DivRem(BarTimestamp, quarter, out long remainder);
        if (remainder < 0) bucket--;
        if (bucket != _offsetBucket)
        {
            _offsetBucket = bucket;
            _offsetNs = Calendar.TimeZone.GetUtcOffset(DateTime.UnixEpoch.AddTicks(BarTimestamp / 100)).Ticks * 100;
        }
        long local = BarTimestamp + _offsetNs;
        long days = Math.DivRem(local, day, out long timeOfDay);
        if (timeOfDay < 0)
        {
            days--;
            timeOfDay += day;
        }
        time = (int)(timeOfDay / MarketData.Core.MarketDataFormat.NanosecondsPerHour) * 100 +
               (int)(timeOfDay % MarketData.Core.MarketDataFormat.NanosecondsPerHour / MarketData.Core.MarketDataFormat.NanosecondsPerMinute);
        // 1970-01-01 was a Thursday (4).
        dayOfWeek = (int)(((days + 3) % 7 + 7) % 7) + 1;
    }

    internal double Read(IndicatorField field)
    {
        double Trades(double value) => TradesAvailable ? value : double.NaN;
        switch (field)
        {
            case IndicatorField.Open: return Open;
            case IndicatorField.High: return High;
            case IndicatorField.Low: return Low;
            case IndicatorField.Close: return Close;
            case IndicatorField.Volume: return Volume;
            case IndicatorField.BuyVolume: return Trades(BuyVolume);
            case IndicatorField.SellVolume: return Trades(SellVolume);
            case IndicatorField.UnknownVolume: return Trades(UnknownVolume);
            case IndicatorField.TradeCount: return Trades(TradeCount);
            case IndicatorField.PriceVolume: return Trades(PriceVolume);
            case IndicatorField.PriceSquaredVolume: return Trades(PriceSquaredVolume);
            case IndicatorField.Timestamp: return BarTimestamp / 1_000_000_000d;
            case IndicatorField.BarIndex: return BarIndex;
            case IndicatorField.Time:
                LocalClock(out int time, out _);
                return time;
            case IndicatorField.DayOfWeek:
                LocalClock(out _, out int day);
                return day;
            case IndicatorField.Price: return Trade.PriceValue;
            case IndicatorField.Size: return Trade.Size;
            case IndicatorField.Side: return (double)Trade.Side;
            default: return double.NaN;
        }
    }
}

/// <summary>
/// Node of the evaluation graph. <see cref="Evaluate"/> computes <see cref="Value"/> from the inputs and the
/// validated state only; <see cref="Commit"/> folds the current value into that state when a value becomes
/// final (closed candle, received trade). Evaluating a forming candle several times therefore never
/// accumulates it twice. Nodes are created by <see cref="IndicatorCompiler"/>; they never know which
/// indicator they belong to.
/// </summary>
internal abstract class IndicatorNode
{
    internal IndicatorValueKind Kind { get; init; } = IndicatorValueKind.Number;
    internal IndicatorFrequency Frequency { get; set; }
    internal double Value = double.NaN;

    /// <summary>Structural identity used to share identical calculations; null for unique nodes.</summary>
    internal string? Key { get; set; }

    internal virtual IEnumerable<IndicatorNode> Inputs => [];

    /// <summary>Inputs read from the validated history only (previous values): they may close a recursion.</summary>
    internal virtual IEnumerable<IndicatorNode> DelayedInputs => [];

    internal virtual bool IsPure => true;

    /// <summary>Operation part of the structural key (inputs are added by the compiler).</summary>
    internal virtual string Signature => GetType().Name;

    internal abstract void Evaluate(IndicatorContext context, bool final);

    internal virtual void Commit(IndicatorContext context)
    {
    }

    internal static bool Valid(double value) => !double.IsNaN(value);

    internal static double Finite(double value) => double.IsFinite(value) ? value : double.NaN;

    internal static double Truth(bool value) => value ? 1 : 0;
}

internal sealed class ConstantNode : IndicatorNode
{
    internal ConstantNode(double value, IndicatorValueKind kind = IndicatorValueKind.Number)
    {
        Value = value;
        Kind = kind;
        Frequency = IndicatorFrequency.Constant;
        Key = $"k:{kind}:{BitConverter.DoubleToInt64Bits(value)}";
    }

    internal override void Evaluate(IndicatorContext context, bool final)
    {
    }
}

internal sealed class FieldNode : IndicatorNode
{
    internal FieldNode(IndicatorField field)
    {
        Field = field;
        Frequency = field >= IndicatorField.Price ? IndicatorFrequency.Tick : IndicatorFrequency.Bar;
        Kind = field == IndicatorField.Side ? IndicatorValueKind.Side : IndicatorValueKind.Number;
        Key = "f:" + field;
    }

    internal IndicatorField Field { get; }

    internal override bool IsPure => false;

    internal override void Evaluate(IndicatorContext context, bool final) => Value = context.Read(Field);
}

/// <summary>Placeholder for a variable read inside its own previous value (<c>PREV(x, 1)</c> in the definition of x).</summary>
internal sealed class SlotNode : IndicatorNode
{
    internal IndicatorNode? Target { get; set; }

    internal override IEnumerable<IndicatorNode> Inputs => Target is null ? [] : [Target];

    internal override bool IsPure => false;

    internal override void Evaluate(IndicatorContext context, bool final) => Value = Target!.Value;
}

internal enum UnaryOperation { Negate, Not, Absolute, Sign, SquareRoot, Floor, Ceiling, IsValid, Log, Exp }

internal sealed class UnaryNode(UnaryOperation operation, IndicatorNode operand) : IndicatorNode
{
    internal override IEnumerable<IndicatorNode> Inputs => [operand];

    internal override string Signature => "u:" + operation;

    internal override void Evaluate(IndicatorContext context, bool final)
    {
        double x = operand.Value;
        Value = operation switch
        {
            UnaryOperation.Negate => -x,
            UnaryOperation.Not => Valid(x) ? Truth(x == 0) : double.NaN,
            UnaryOperation.Absolute => Math.Abs(x),
            UnaryOperation.Sign => Valid(x) ? Math.Sign(x) : double.NaN,
            UnaryOperation.SquareRoot => x >= 0 ? Math.Sqrt(x) : double.NaN,
            UnaryOperation.Floor => Math.Floor(x),
            UnaryOperation.Ceiling => Math.Ceiling(x),
            UnaryOperation.IsValid => Truth(Valid(x)),
            UnaryOperation.Log => x > 0 ? Math.Log(x) : double.NaN,
            UnaryOperation.Exp => Finite(Math.Exp(x)),
            _ => double.NaN
        };
    }
}

internal enum BinaryOperation
{
    Add, Subtract, Multiply, Divide, Modulo, Power, Minimum, Maximum,
    Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual, And, Or, ValueOr, Round
}

internal sealed class BinaryNode(BinaryOperation operation, IndicatorNode left, IndicatorNode right) : IndicatorNode
{
    internal override IEnumerable<IndicatorNode> Inputs => [left, right];

    internal override string Signature => "b:" + operation;

    internal override void Evaluate(IndicatorContext context, bool final)
    {
        double a = left.Value, b = right.Value;
        bool valid = Valid(a) && Valid(b);
        Value = operation switch
        {
            BinaryOperation.Add => Finite(a + b),
            BinaryOperation.Subtract => Finite(a - b),
            BinaryOperation.Multiply => Finite(a * b),
            BinaryOperation.Divide => b == 0 ? double.NaN : Finite(a / b),
            BinaryOperation.Modulo => b == 0 ? double.NaN : Finite(a - b * Math.Floor(a / b)),
            BinaryOperation.Power => Finite(Math.Pow(a, b)),
            BinaryOperation.Minimum => valid ? Math.Min(a, b) : double.NaN,
            BinaryOperation.Maximum => valid ? Math.Max(a, b) : double.NaN,
            BinaryOperation.Equal => valid ? Truth(a == b) : double.NaN,
            BinaryOperation.NotEqual => valid ? Truth(a != b) : double.NaN,
            BinaryOperation.Greater => valid ? Truth(a > b) : double.NaN,
            BinaryOperation.GreaterOrEqual => valid ? Truth(a >= b) : double.NaN,
            BinaryOperation.Less => valid ? Truth(a < b) : double.NaN,
            BinaryOperation.LessOrEqual => valid ? Truth(a <= b) : double.NaN,
            // Three-valued logic: a known false (or true) operand decides even when the other one is invalid.
            BinaryOperation.And => (Valid(a) && a == 0) || (Valid(b) && b == 0) ? 0 : valid ? 1 : double.NaN,
            BinaryOperation.Or => (Valid(a) && a != 0) || (Valid(b) && b != 0) ? 1 : valid ? 0 : double.NaN,
            BinaryOperation.ValueOr => Valid(a) ? a : b,
            BinaryOperation.Round => valid && b >= 0 && b <= 15 ? Math.Round(a, (int)b, MidpointRounding.AwayFromZero) : double.NaN,
            _ => double.NaN
        };
    }
}

/// <summary><c>IF(c, a, b)</c>, <c>SAFE_DIVIDE(a, b, d)</c> and <c>CLAMP(x, low, high)</c>.</summary>
internal enum TernaryOperation { If, SafeDivide, Clamp }

internal sealed class TernaryNode(TernaryOperation operation, IndicatorNode first, IndicatorNode second, IndicatorNode third)
    : IndicatorNode
{
    internal override IEnumerable<IndicatorNode> Inputs => [first, second, third];

    internal override string Signature => "t:" + operation;

    internal override void Evaluate(IndicatorContext context, bool final)
    {
        double a = first.Value, b = second.Value, c = third.Value;
        Value = operation switch
        {
            TernaryOperation.If => Valid(a) ? (a != 0 ? b : c) : double.NaN,
            TernaryOperation.SafeDivide => !Valid(a) || !Valid(b) ? double.NaN : b == 0 ? c : Finite(a / b),
            TernaryOperation.Clamp => Valid(a) && Valid(b) && Valid(c) && b <= c ? Math.Clamp(a, b, c) : double.NaN,
            _ => double.NaN
        };
    }
}

/// <summary>Value of a series <c>n</c> validated values ago (<c>PREV(x, n)</c>); reads the history only.</summary>
internal sealed class PreviousNode : IndicatorNode
{
    private readonly IndicatorNode _source;
    private readonly double[] _history;
    private int _count;
    private int _next;

    internal PreviousNode(IndicatorNode source, int periods)
    {
        _source = source;
        _history = new double[periods];
        Kind = source.Kind;
    }

    internal override IEnumerable<IndicatorNode> DelayedInputs => [_source];

    internal override bool IsPure => false;

    internal override void Evaluate(IndicatorContext context, bool final) =>
        Value = _count < _history.Length ? double.NaN : _history[_next];

    internal override void Commit(IndicatorContext context)
    {
        _history[_next] = _source.Value;
        _next = (_next + 1) % _history.Length;
        if (_count < _history.Length) _count++;
    }
}

internal enum WindowOperation { Sum, Highest, Lowest, Count, Variance, Median, WeightedMean }

/// <summary>
/// Rolling window of <c>n</c> values: the last <c>n - 1</c> validated values plus the current one. Sums and
/// variances are maintained incrementally (shifted data, periodic exact recomputation), extremes with a
/// monotonic queue: each new value costs O(1) amortised. A window with an invalid value, or with fewer than
/// <c>n</c> values, is invalid (except <c>COUNT</c>, which counts the valid values available).
/// </summary>
internal sealed class WindowNode : IndicatorNode
{
    private readonly WindowOperation _operation;
    private readonly IndicatorNode _source;
    private readonly int _length;
    private readonly double[] _ring;       // last n - 1 validated values
    private int _count;
    private int _next;
    private int _invalid;
    private double _sum, _squares, _shift = double.NaN;
    private long _commits;
    private readonly LinkedList<(long Index, double Value)> _extremes = new();
    private double[]? _scratch;

    internal WindowNode(WindowOperation operation, IndicatorNode source, int length)
    {
        _operation = operation;
        _source = source;
        _length = length;
        _ring = new double[Math.Max(0, length - 1)];
    }

    internal override IEnumerable<IndicatorNode> Inputs => [_source];

    internal override bool IsPure => false;

    internal override void Evaluate(IndicatorContext context, bool final)
    {
        double x = _source.Value;
        if (_operation == WindowOperation.Count)
        {
            Value = (_count - _invalid) + (Valid(x) ? 1 : 0);
            return;
        }
        if (_count < _ring.Length || _invalid > 0 || !Valid(x))
        {
            Value = double.NaN;
            return;
        }
        switch (_operation)
        {
            case WindowOperation.Sum:
                Value = Finite(_sum + x);
                break;
            case WindowOperation.Highest:
                Value = _extremes.Count > 0 ? Math.Max(_extremes.First!.Value.Value, x) : x;
                break;
            case WindowOperation.Lowest:
                Value = _extremes.Count > 0 ? Math.Min(_extremes.First!.Value.Value, x) : x;
                break;
            case WindowOperation.Variance:
            {
                double shift = Valid(_shift) ? _shift : x;
                double d = x - shift;
                double s1 = _sum + d, s2 = _squares + d * d;
                Value = Math.Max(0, (s2 - s1 * s1 / _length) / _length);
                break;
            }
            case WindowOperation.Median:
            {
                _scratch ??= new double[_length];
                Array.Copy(_ring, _scratch, _ring.Length);
                _scratch[_length - 1] = x;
                Array.Sort(_scratch);
                Value = _length % 2 == 1 ? _scratch[_length / 2] : (_scratch[_length / 2 - 1] + _scratch[_length / 2]) / 2;
                break;
            }
            case WindowOperation.WeightedMean:
            {
                // Weight n for the current value down to 1 for the oldest one.
                double numerator = _length * x;
                for (int k = 1; k < _length; k++)
                    numerator += (_length - k) * _ring[(_next - k + _ring.Length * 2) % _ring.Length];
                Value = Finite(numerator / (_length * (_length + 1) / 2.0));
                break;
            }
        }
    }

    internal override void Commit(IndicatorContext context)
    {
        if (_ring.Length == 0) return;
        double x = _source.Value;
        if (_count == _ring.Length)
        {
            double removed = _ring[_next];
            if (!Valid(removed)) _invalid--;
            else Remove(removed);
        }
        else _count++;
        _ring[_next] = x;
        _next = (_next + 1) % _ring.Length;
        if (!Valid(x)) _invalid++;
        else Add(x);
        _commits++;

        if (_operation is WindowOperation.Highest or WindowOperation.Lowest)
        {
            long index = _commits;
            if (Valid(x))
            {
                bool highest = _operation == WindowOperation.Highest;
                while (_extremes.Count > 0 && (highest ? _extremes.Last!.Value.Value <= x : _extremes.Last!.Value.Value >= x))
                    _extremes.RemoveLast();
                _extremes.AddLast((index, x));
            }
            while (_extremes.Count > 0 && _extremes.First!.Value.Index <= index - _ring.Length)
                _extremes.RemoveFirst();
        }
        else if (_operation is WindowOperation.Sum or WindowOperation.Variance && _commits % Math.Max(1024, _length) == 0)
        {
            Recompute();
        }
    }

    private void Add(double x)
    {
        if (_operation == WindowOperation.Variance)
        {
            if (!Valid(_shift)) _shift = x;
            double d = x - _shift;
            _sum += d;
            _squares += d * d;
        }
        else _sum += x;
    }

    private void Remove(double x)
    {
        if (_operation == WindowOperation.Variance)
        {
            double d = x - _shift;
            _sum -= d;
            _squares -= d * d;
        }
        else _sum -= x;
    }

    // Removes the rounding drift of the running sums.
    private void Recompute()
    {
        _sum = _squares = 0;
        for (int i = 0; i < _count; i++)
            if (Valid(_ring[i])) Add(_ring[i]);
    }
}

internal enum CumulativeOperation { Sum, Count }

/// <summary>
/// <c>CUMSUM(x, reset)</c> and <c>CUMCOUNT(x, reset)</c>: compensated running sum (or count) of the valid
/// values since the last reset. The reset input is a Boolean series that is true on the first value of a
/// new period. A sum without any valid value since the reset is invalid.
/// </summary>
internal sealed class CumulativeNode(CumulativeOperation operation, IndicatorNode source, IndicatorNode reset) : IndicatorNode
{
    private double _sum, _compensation;
    private bool _hasValue;
    private double _pendingSum, _pendingCompensation;
    private bool _pendingHasValue;

    internal override IEnumerable<IndicatorNode> Inputs => [source, reset];

    internal override string Signature => "c:" + operation;

    internal override bool IsPure => false;

    internal override void Evaluate(IndicatorContext context, bool final)
    {
        bool restart = Valid(reset.Value) && reset.Value != 0;
        double sum = restart ? 0 : _sum, compensation = restart ? 0 : _compensation;
        bool hasValue = !restart && _hasValue;
        double x = source.Value;
        if (Valid(x))
        {
            double increment = operation == CumulativeOperation.Count ? 1 : x;
            double total = sum + increment;
            compensation += Math.Abs(sum) >= Math.Abs(increment) ? (sum - total) + increment : (increment - total) + sum;
            sum = total;
            hasValue = true;
        }
        _pendingSum = sum;
        _pendingCompensation = compensation;
        _pendingHasValue = hasValue;
        Value = hasValue ? Finite(sum + compensation) : operation == CumulativeOperation.Count ? 0 : double.NaN;
    }

    internal override void Commit(IndicatorContext context)
    {
        _sum = _pendingSum;
        _compensation = _pendingCompensation;
        _hasValue = _pendingHasValue;
    }
}

/// <summary>True on the first value of a new calendar period (session, day, week…), at the node frequency.</summary>
internal sealed class PeriodStartNode : IndicatorNode
{
    private readonly IndicatorResetPeriod _period;
    private IndicatorSessionCalendar.Tracker _tracker;
    private bool _initialised;
    private long _committed;
    private long _current;

    internal PeriodStartNode(IndicatorResetPeriod period, IndicatorFrequency frequency, IndicatorSessionCalendar calendar)
    {
        _period = period;
        _tracker = new IndicatorSessionCalendar.Tracker(calendar, period);
        Frequency = frequency;
        Kind = IndicatorValueKind.Bool;
        Key = $"period:{period}:{frequency}";
    }

    internal override bool IsPure => false;

    internal override void Evaluate(IndicatorContext context, bool final)
    {
        long timestamp = Frequency == IndicatorFrequency.Tick ? context.Trade.TimestampNs : context.BarTimestamp;
        _current = _tracker.Key(timestamp);
        Value = Truth(!_initialised || (_period != IndicatorResetPeriod.Never && _current != _committed));
    }

    internal override void Commit(IndicatorContext context)
    {
        _committed = _current;
        _initialised = true;
    }
}

internal enum AggregateOperation { First, Last, Maximum, Minimum, Sum, Count }

/// <summary>
/// Projects a trade series onto candles (<c>AGG_LAST(x)</c>…): accumulates the trades of the forming candle
/// and restarts at each new candle. Trades are final, so the aggregate is never counted twice.
/// </summary>
internal class AggregateNode : IndicatorNode
{
    private readonly AggregateOperation _operation;
    protected readonly IndicatorNode Source;
    protected int Count;
    private double _value = double.NaN;

    internal AggregateNode(AggregateOperation operation, IndicatorNode source)
    {
        _operation = operation;
        Source = source;
        Frequency = IndicatorFrequency.Bar;
        Kind = operation == AggregateOperation.Count ? IndicatorValueKind.Number : source.Kind;
    }

    protected AggregateNode(IndicatorNode source) : this(AggregateOperation.Last, source)
    {
    }

    internal override IEnumerable<IndicatorNode> Inputs => [Source];

    internal override bool IsPure => false;

    internal override string Signature => "a:" + _operation;

    internal virtual void BeginBar()
    {
        Count = 0;
        _value = _operation is AggregateOperation.Sum or AggregateOperation.Count ? 0 : double.NaN;
    }

    internal virtual void OnTrade()
    {
        double x = Source.Value;
        if (!Valid(x)) return;
        Count++;
        _value = _operation switch
        {
            AggregateOperation.First => Count == 1 ? x : _value,
            AggregateOperation.Last => x,
            AggregateOperation.Maximum => Count == 1 ? x : Math.Max(_value, x),
            AggregateOperation.Minimum => Count == 1 ? x : Math.Min(_value, x),
            AggregateOperation.Sum => _value + x,
            AggregateOperation.Count => Count,
            _ => double.NaN
        };
    }

    internal override void Evaluate(IndicatorContext context, bool final) =>
        Value = context.TradesAvailable ? _value : double.NaN;
}

/// <summary>
/// Candles of a trade series (<c>AGG_OHLC(x, start)</c>): Open is the value before the first trade of the
/// candle (<c>start</c>, x itself when omitted), High and Low the extremes reached, Close the last value.
/// </summary>
internal sealed class OhlcAggregateNode : AggregateNode
{
    private readonly IndicatorNode _start;
    internal double Open = double.NaN, High = double.NaN, Low = double.NaN, Close = double.NaN;

    internal OhlcAggregateNode(IndicatorNode source, IndicatorNode start) : base(source)
    {
        _start = start;
        Kind = IndicatorValueKind.Ohlc;
    }

    internal override IEnumerable<IndicatorNode> Inputs => [Source, _start];

    internal override string Signature => "ohlc";

    private double _o, _h, _l, _c;

    internal override void BeginBar()
    {
        Count = 0;
        _o = _h = _l = _c = double.NaN;
    }

    internal override void OnTrade()
    {
        double x = Source.Value;
        if (!Valid(x)) return;
        if (Count++ == 0)
        {
            _o = Valid(_start.Value) ? _start.Value : x;
            _h = Math.Max(_o, x);
            _l = Math.Min(_o, x);
        }
        else
        {
            _h = Math.Max(_h, x);
            _l = Math.Min(_l, x);
        }
        _c = x;
    }

    internal override void Evaluate(IndicatorContext context, bool final)
    {
        bool available = context.TradesAvailable;
        Open = available ? _o : double.NaN;
        High = available ? _h : double.NaN;
        Low = available ? _l : double.NaN;
        Close = Value = available ? _c : double.NaN;
    }
}

internal enum OhlcComponent { Open, High, Low, Close }

internal sealed class OhlcComponentNode(OhlcAggregateNode source, OhlcComponent component) : IndicatorNode
{
    internal override IEnumerable<IndicatorNode> Inputs => [source];

    internal override string Signature => "oc:" + component;

    internal override void Evaluate(IndicatorContext context, bool final) => Value = component switch
    {
        OhlcComponent.Open => source.Open,
        OhlcComponent.High => source.High,
        OhlcComponent.Low => source.Low,
        _ => source.Close
    };
}
