namespace MarketData.Core.PriceAction;

public static class InteractionEventKinds
{
    public const string Touch = "interaction.touch";
    public const string Approach = "interaction.approach";
    public const string MoveAway = "interaction.move_away";
    public const string CrossAbove = "interaction.cross_above";
    public const string CrossBelow = "interaction.cross_below";
    public const string WickCross = "interaction.wick_cross";
    public const string CloseCross = "interaction.close_cross";
    public const string EnterZone = "interaction.enter_zone";
    public const string ExitZone = "interaction.exit_zone";
    public const string Reentry = "interaction.reentry";
    public const string Return = "interaction.return";
    public const string Rejection = "interaction.rejection";
    public const string Persistence = "interaction.persistence";
}

public readonly record struct InteractionTargetRange(decimal Lower, decimal Upper)
{
    public bool IsValid => Upper >= Lower;
    public decimal Midpoint => (Lower + Upper) / 2;
}

public interface IPriceInteractionTarget
{
    Guid Id { get; }
    InteractionTargetRange Evaluate(long timestampNanoseconds);
}

public sealed record HorizontalInteractionTarget(PriceLevel Level) : IPriceInteractionTarget
{
    public Guid Id => Level.Id;

    public InteractionTargetRange Evaluate(long timestampNanoseconds) =>
        new(Level.Price, Level.Price);
}

public sealed record ZoneInteractionTarget(PriceZone Zone) : IPriceInteractionTarget
{
    public Guid Id => Zone.Id;

    public InteractionTargetRange Evaluate(long timestampNanoseconds) =>
        Zone.IsValid
            ? new InteractionTargetRange(Zone.Lower, Zone.Upper)
            : throw new InvalidOperationException("The interaction zone is invalid.");
}

public sealed record LineInteractionTarget(Guid Id, PriceLine Line) : IPriceInteractionTarget
{
    public InteractionTargetRange Evaluate(long timestampNanoseconds)
    {
        decimal value = Line.Evaluate(timestampNanoseconds);
        return new InteractionTargetRange(value, value);
    }
}

public sealed record CurveInteractionTarget(Guid Id, PriceCurve Curve) : IPriceInteractionTarget
{
    public InteractionTargetRange Evaluate(long timestampNanoseconds)
    {
        decimal value = CurveGeometry.Evaluate(Curve, timestampNanoseconds);
        return new InteractionTargetRange(value, value);
    }
}

public enum InteractionPriceSource : byte
{
    Open,
    High,
    Low,
    Close,
    Typical
}

public sealed record InteractionOptions(
    InteractionPriceSource Source = InteractionPriceSource.Close,
    decimal Tolerance = 0,
    PriceDirection Direction = PriceDirection.Neutral,
    decimal MinimumDepth = 0,
    decimal MinimumDistance = 0,
    int RequiredCloses = 1,
    long MinimumDurationNanoseconds = 0,
    long? MaximumDurationNanoseconds = null,
    ConfirmationMode ConfirmationMode = ConfirmationMode.Immediate,
    bool CountConsecutiveTouches = false);

public sealed record InteractionUpdateResult(
    IReadOnlyList<PriceActionEvent> Events,
    decimal PenetrationDepth,
    decimal MaximumExcursion,
    long TimeInsideNanoseconds,
    long TimeOutsideNanoseconds,
    bool IsInside);

public sealed class PriceInteractionDetector
{
    private readonly IPriceInteractionTarget _target;
    private readonly InteractionOptions _options;
    private int? _previousSide;
    private int? _previousCloseSide;
    private decimal? _previousDistance;
    private long? _previousTimestamp;
    private long? _stateStartedAt;
    private long? _touchTimestamp;
    private int? _sideBeforeTouch;
    private bool _crossed;
    private int? _crossOriginSide;
    private bool _returnedAfterCross;
    private bool _persistenceEmitted;
    private int? _pendingCrossDirection;
    private int? _pendingCrossOriginSide;
    private int _beyondCloses;
    private decimal _maximumExcursion;
    private long _timeInside;
    private long _timeOutside;

    public PriceInteractionDetector(
        IPriceInteractionTarget target,
        InteractionOptions? options = null)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _options = options ?? new InteractionOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(_options.Tolerance);
        ArgumentOutOfRangeException.ThrowIfNegative(_options.MinimumDepth);
        ArgumentOutOfRangeException.ThrowIfNegative(_options.MinimumDistance);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.RequiredCloses);
        if (_options.MinimumDurationNanoseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        if (_options.MaximumDurationNanoseconds < _options.MinimumDurationNanoseconds)
        {
            throw new ArgumentException(
                "Maximum duration cannot be shorter than minimum duration.", nameof(options));
        }
    }

    public InteractionUpdateResult Update(PriceActionCandle candle)
    {
        if (!candle.IsValid)
        {
            throw new ArgumentException("The OHLC candle is inconsistent.", nameof(candle));
        }

        if (_previousTimestamp >= candle.TimestampNanoseconds)
        {
            throw new ArgumentException("Interaction candles must be strictly chronological.", nameof(candle));
        }

        InteractionTargetRange rawRange = _target.Evaluate(candle.TimestampNanoseconds);
        if (!rawRange.IsValid)
        {
            throw new InvalidOperationException("The interaction target returned an invalid range.");
        }

        var range = new InteractionTargetRange(
            rawRange.Lower - _options.Tolerance,
            rawRange.Upper + _options.Tolerance);
        decimal price = SelectPrice(candle);
        int side = Side(price, range);
        decimal distance = Distance(price, range);
        _maximumExcursion = Math.Max(_maximumExcursion, distance);
        long elapsed = _previousTimestamp.HasValue
            ? candle.TimestampNanoseconds - _previousTimestamp.Value
            : 0;
        if (_previousSide == 0)
        {
            _timeInside += elapsed;
        }
        else if (_previousSide.HasValue)
        {
            _timeOutside += elapsed;
        }

        var events = new List<PriceActionEvent>();
        AddDistanceEvent(events, candle, range, distance);
        AddTransitionEvents(events, candle, rawRange, range, price, side);
        AddRejection(events, candle, range, side, distance);
        AddPersistence(events, candle, range, side);

        decimal penetration = Penetration(price, rawRange, side);
        _previousSide = side;
        _previousCloseSide = Side(candle.Close, range);
        _previousDistance = distance;
        _previousTimestamp = candle.TimestampNanoseconds;
        return new InteractionUpdateResult(
            events,
            penetration,
            _maximumExcursion,
            _timeInside,
            _timeOutside,
            side == 0);
    }

    public void Reset()
    {
        _previousSide = null;
        _previousCloseSide = null;
        _previousDistance = null;
        _previousTimestamp = null;
        _stateStartedAt = null;
        _touchTimestamp = null;
        _sideBeforeTouch = null;
        _crossed = false;
        _crossOriginSide = null;
        _returnedAfterCross = false;
        _persistenceEmitted = false;
        _pendingCrossDirection = null;
        _pendingCrossOriginSide = null;
        _beyondCloses = 0;
        _maximumExcursion = 0;
        _timeInside = 0;
        _timeOutside = 0;
    }

    private void AddDistanceEvent(
        ICollection<PriceActionEvent> events,
        PriceActionCandle candle,
        InteractionTargetRange range,
        decimal distance)
    {
        if (!_previousDistance.HasValue || _previousSide == 0)
        {
            return;
        }

        decimal change = _previousDistance.Value - distance;
        if (change >= _options.MinimumDistance && change > 0)
        {
            events.Add(CreateEvent(InteractionEventKinds.Approach, candle, range));
        }
        else if (-change >= _options.MinimumDistance && change < 0)
        {
            events.Add(CreateEvent(InteractionEventKinds.MoveAway, candle, range));
        }
    }

    private void AddTransitionEvents(
        ICollection<PriceActionEvent> events,
        PriceActionCandle candle,
        InteractionTargetRange rawRange,
        InteractionTargetRange range,
        decimal price,
        int side)
    {
        bool first = !_previousSide.HasValue;
        bool entered = !first && _previousSide != 0 && side == 0;
        bool exited = _previousSide == 0 && side != 0;
        bool crossedAbove = _previousSide < 0 && side > 0;
        bool crossedBelow = _previousSide > 0 && side < 0;
        int closeSide = Side(candle.Close, range);
        bool closeTransition = (_previousCloseSide < 0 && closeSide > 0) ||
            (_previousCloseSide > 0 && closeSide < 0);
        bool closeCross = crossedAbove || crossedBelow;
        bool hasMinimumDepth = Penetration(price, rawRange, side) >= _options.MinimumDepth;
        bool confirmsPendingAbove = _pendingCrossDirection == 1 && side > 0 && hasMinimumDepth;
        bool confirmsPendingBelow = _pendingCrossDirection == -1 && side < 0 && hasMinimumDepth;
        bool intersects = candle.High >= range.Lower && candle.Low <= range.Upper;
        bool wickCross = intersects && !closeTransition && closeSide != 0 &&
            (candle.High > rawRange.Upper || candle.Low < rawRange.Lower);

        if ((entered || closeCross || (first && side == 0) ||
             (_options.CountConsecutiveTouches && side == 0)) && CanConfirm(candle))
        {
            events.Add(CreateEvent(InteractionEventKinds.Touch, candle, range));
            _touchTimestamp = candle.TimestampNanoseconds;
            _sideBeforeTouch = _previousSide;
        }

        if (entered)
        {
            events.Add(CreateEvent(InteractionEventKinds.EnterZone, candle, range));
            if (_crossed && !_returnedAfterCross)
            {
                events.Add(CreateEvent(InteractionEventKinds.Return, candle, range));
                _returnedAfterCross = true;
            }
        }

        if (exited)
        {
            events.Add(CreateEvent(InteractionEventKinds.ExitZone, candle, range));
            if (_crossOriginSide.HasValue && side == _crossOriginSide)
            {
                events.Add(CreateEvent(InteractionEventKinds.Reentry, candle, range));
                _crossed = false;
                _crossOriginSide = null;
            }
        }

        if ((crossedAbove && hasMinimumDepth) || (crossedBelow && hasMinimumDepth) ||
            confirmsPendingAbove || confirmsPendingBelow)
        {
            bool upward = crossedAbove || confirmsPendingAbove;
            string kind = upward
                ? InteractionEventKinds.CrossAbove
                : InteractionEventKinds.CrossBelow;
            bool confirmed = false;
            if (DirectionAllows(upward ? PriceDirection.Up : PriceDirection.Down) &&
                CanConfirm(candle))
            {
                events.Add(CreateEvent(kind, candle, range));
                if (_options.Source == InteractionPriceSource.Close && candle.IsClosed)
                {
                    events.Add(CreateEvent(InteractionEventKinds.CloseCross, candle, range));
                }
                _crossed = true;
                _crossOriginSide = confirmsPendingAbove || confirmsPendingBelow
                    ? _pendingCrossOriginSide
                    : _previousSide;
                _returnedAfterCross = false;
                _touchTimestamp = candle.TimestampNanoseconds;
                _sideBeforeTouch = _crossOriginSide;
                confirmed = true;
            }

            if (confirmed)
            {
                _pendingCrossDirection = null;
                _pendingCrossOriginSide = null;
            }
            else
            {
                _pendingCrossDirection = upward ? 1 : -1;
                _pendingCrossOriginSide ??= _previousSide;
            }
        }
        else if (closeCross)
        {
            _pendingCrossDirection = crossedAbove ? 1 : -1;
            _pendingCrossOriginSide = _previousSide;
        }
        if (wickCross && CanConfirm(candle))
        {
            events.Add(CreateEvent(InteractionEventKinds.WickCross, candle, range));
        }

        if (first || side != _previousSide)
        {
            _stateStartedAt = candle.TimestampNanoseconds;
            _persistenceEmitted = false;
            _beyondCloses = 0;
        }
    }

    private void AddRejection(
        ICollection<PriceActionEvent> events,
        PriceActionCandle candle,
        InteractionTargetRange range,
        int side,
        decimal distance)
    {
        if (!_touchTimestamp.HasValue || side == 0 || distance < _options.MinimumDistance ||
            (_sideBeforeTouch.HasValue && side != _sideBeforeTouch) ||
            !DirectionAllows(side > 0 ? PriceDirection.Up : PriceDirection.Down))
        {
            return;
        }

        long duration = candle.TimestampNanoseconds - _touchTimestamp.Value;
        if (duration < _options.MinimumDurationNanoseconds ||
            (_options.MaximumDurationNanoseconds.HasValue &&
             duration > _options.MaximumDurationNanoseconds.Value))
        {
            if (_options.MaximumDurationNanoseconds.HasValue &&
                duration > _options.MaximumDurationNanoseconds.Value)
            {
                _touchTimestamp = null;
            }

            return;
        }

        events.Add(CreateEvent(
            InteractionEventKinds.Rejection,
            candle,
            range,
            new Dictionary<string, object?> { ["reaction_magnitude"] = distance }));
        _touchTimestamp = null;
    }

    private void AddPersistence(
        ICollection<PriceActionEvent> events,
        PriceActionCandle candle,
        InteractionTargetRange range,
        int side)
    {
        if (!_crossed || side == 0 || _persistenceEmitted || !candle.IsClosed ||
            !CanConfirm(candle) ||
            Penetration(candle.Close, range, side) < _options.MinimumDepth)
        {
            return;
        }

        _beyondCloses++;
        long duration = candle.TimestampNanoseconds - (_stateStartedAt ?? candle.TimestampNanoseconds);
        if (_beyondCloses < _options.RequiredCloses ||
            duration < _options.MinimumDurationNanoseconds)
        {
            return;
        }

        events.Add(CreateEvent(InteractionEventKinds.Persistence, candle, range));
        _persistenceEmitted = true;
    }

    private PriceActionEvent CreateEvent(
        string kind,
        PriceActionCandle candle,
        InteractionTargetRange range,
        IReadOnlyDictionary<string, object?>? extra = null)
    {
        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["target_id"] = _target.Id,
            ["lower"] = range.Lower,
            ["upper"] = range.Upper,
            ["penetration_depth"] = Penetration(
                SelectPrice(candle), range, Side(SelectPrice(candle), range)),
            ["maximum_excursion"] = _maximumExcursion,
            ["time_inside"] = _timeInside,
            ["time_outside"] = _timeOutside,
            ["returned_after_cross"] = _returnedAfterCross
        };
        if (extra is not null)
        {
            foreach ((string key, object? value) in extra)
            {
                data[key] = value;
            }
        }

        ConfirmationState state = _options.ConfirmationMode == ConfirmationMode.Explicit
            ? ConfirmationState.Provisional
            : ConfirmationState.Confirmed;
        return new PriceActionEvent(
            PriceObjectIdentity.Create(
                "interaction", candle.TimestampNanoseconds, $"{_target.Id:N}:{kind}",
                range.Lower, range.Upper),
            kind,
            candle.TimestampNanoseconds,
            candle.TimestampNanoseconds,
            state,
            state == ConfirmationState.Confirmed ? candle.TimestampNanoseconds : null,
            data);
    }

    private bool CanConfirm(PriceActionCandle candle) =>
        _options.ConfirmationMode != ConfirmationMode.OnBarClose || candle.IsClosed;

    private bool DirectionAllows(PriceDirection direction) =>
        _options.Direction == PriceDirection.Neutral || _options.Direction == direction;

    private decimal SelectPrice(PriceActionCandle candle) => _options.Source switch
    {
        InteractionPriceSource.Open => candle.Open,
        InteractionPriceSource.High => candle.High,
        InteractionPriceSource.Low => candle.Low,
        InteractionPriceSource.Close => candle.Close,
        InteractionPriceSource.Typical => (candle.High + candle.Low + candle.Close) / 3,
        _ => throw new InvalidOperationException($"Unsupported interaction price source '{_options.Source}'.")
    };

    private static int Side(decimal price, InteractionTargetRange range) =>
        price < range.Lower ? -1 : price > range.Upper ? 1 : 0;

    private static decimal Distance(decimal price, InteractionTargetRange range) =>
        price < range.Lower ? range.Lower - price : price > range.Upper ? price - range.Upper : 0;

    private static decimal Penetration(
        decimal price,
        InteractionTargetRange range,
        int side) => side switch
        {
            > 0 => Math.Max(0, price - range.Upper),
            < 0 => Math.Max(0, range.Lower - price),
            _ => Math.Min(price - range.Lower, range.Upper - price)
        };
}

public static class InteractionSummaries
{
    public static LevelInteractionSummary ForLevel(IEnumerable<PriceActionEvent> events)
    {
        PriceActionEvent[] values = events.OrderBy(item => item.DetectionTimestampNanoseconds).ToArray();
        PriceActionEvent[] touches = values.Where(item => item.Kind == InteractionEventKinds.Touch).ToArray();
        PriceActionEvent? rejection = values.LastOrDefault(item => item.Kind == InteractionEventKinds.Rejection);
        decimal? reaction = rejection?.Data is not null &&
            rejection.Data.TryGetValue("reaction_magnitude", out object? value) && value is decimal magnitude
                ? magnitude
                : null;
        return new LevelInteractionSummary(
            touches.Length,
            values.Count(item => item.Kind is InteractionEventKinds.CrossAbove or InteractionEventKinds.CrossBelow),
            values.Count(item => item.Kind == InteractionEventKinds.Rejection),
            touches.LastOrDefault()?.DetectionTimestampNanoseconds,
            reaction);
    }
}
