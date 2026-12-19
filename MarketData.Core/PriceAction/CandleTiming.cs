namespace MarketData.Core.PriceAction;

/// <summary>What a temporal constraint of a candle fixes. A candle without constraint has no <see cref="CandleTiming"/>.</summary>
public enum CandleTimingMode : byte
{
    /// <summary>A time of day, whatever the date.</summary>
    Time,
    /// <summary>A calendar date, whatever the time.</summary>
    Date,
    DateTime
}

public enum CandleTimingPosition : byte
{
    Before,
    After
}

/// <summary>Dynamic link to another candle, by identity: neither its date nor its time is ever copied.</summary>
public sealed record CandleTimingRelation(Guid CandleId, CandleTimingPosition Position);

/// <summary>
/// Temporal constraint of one candle of a sequence, read in an explicit time zone. With a
/// <see cref="Relation"/> (time of day only), the candle is the nearest one at <see cref="Time"/> strictly before or
/// after the referenced candle.
/// </summary>
public sealed record CandleTiming(
    CandleTimingMode Mode,
    string Zone,
    TimeOnly? Time = null,
    DateOnly? Date = null,
    CandleTimingRelation? Relation = null)
{
    public bool UsesTime => Mode != CandleTimingMode.Date;
    public bool UsesDate => Mode != CandleTimingMode.Time;
}
