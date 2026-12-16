namespace DatasetTool;

public enum CvdSourceSchema : byte
{
    Mbo,
    Mbp10,
    Trades
}

public enum CvdResetMode : byte
{
    None,
    Daily,
    Weekly,
    Rth,
    Eth,
    Custom
}

public enum CvdDisplayMode : byte
{
    Line,
    Candles
}

public enum CvdRolloverPolicy : byte
{
    SeparateContracts,
    ResetOnContractChange,
    CarryAcrossContractChange
}

[Flags]
public enum DatabentoFlags : byte
{
    None = 0,
    Reserved = 1,
    PublisherSpecific = 2,
    MaybeBadBook = 4,
    BadTsRecv = 8,
    MarketByPrice = 16,
    Snapshot = 32,
    TopOfBook = 64,
    Last = 128
}

public readonly record struct CvdInstrumentKey(
    ushort PublisherId,
    uint InstrumentId,
    string Symbol);

public readonly record struct CvdMarketEvent(
    long TsEventNs,
    CvdInstrumentKey Instrument,
    char Action,
    char Side,
    uint Size,
    uint Sequence,
    DatabentoFlags Flags,
    CvdSourceSchema SourceSchema);

public sealed record CvdOptions(
    long TimeframeNanoseconds,
    CvdSourceSchema SourceSchema,
    CvdResetMode ResetMode,
    TimeZoneInfo TimeZone,
    CvdDisplayMode DisplayMode,
    TimeOnly? CustomResetTime = null,
    DayOfWeek WeeklyStart = DayOfWeek.Monday,
    long DeduplicationWindowNanoseconds = 60_000_000_000,
    int MaxDeduplicationEntries = 250_000,
    CvdRolloverPolicy RolloverPolicy = CvdRolloverPolicy.SeparateContracts,
    string? ContinuousSeriesSymbol = null)
{
    public void Validate()
    {
        if (TimeframeNanoseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(TimeframeNanoseconds));
        if (TimeZone is null)
            throw new ArgumentNullException(nameof(TimeZone));
        if (DeduplicationWindowNanoseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(DeduplicationWindowNanoseconds));
        if (MaxDeduplicationEntries <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxDeduplicationEntries));
        if (ResetMode == CvdResetMode.Custom && CustomResetTime is null)
            throw new ArgumentException(
                "A custom reset time is required for a custom reset.",
                nameof(CustomResetTime));
        if (RolloverPolicy != CvdRolloverPolicy.SeparateContracts &&
            string.IsNullOrWhiteSpace(ContinuousSeriesSymbol))
        {
            throw new ArgumentException(
                "A continuous-series symbol is required for a rollover policy.",
                nameof(ContinuousSeriesSymbol));
        }
    }
}

public static class CvdTimeZones
{
    private static readonly IReadOnlyDictionary<string, string> WindowsIds =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["America/Chicago"] = "Central Standard Time",
            ["America/New_York"] = "Eastern Standard Time",
            ["Europe/Paris"] = "Romance Standard Time",
            ["UTC"] = "UTC"
        };

    public static TimeZoneInfo Resolve(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (!WindowsIds.TryGetValue(id, out string? windowsId))
            throw new ArgumentOutOfRangeException(nameof(id), id, "Unsupported CVD timezone.");
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById(windowsId);
        }
    }
}

public readonly record struct CvdCandle(
    long TimestampNs,
    CvdInstrumentKey Instrument,
    CvdSourceSchema SourceSchema,
    long Open,
    long High,
    long Low,
    long Close,
    ulong BuyVolume,
    ulong SellVolume,
    ulong UnknownVolume,
    long Delta,
    ulong Volume,
    ulong TradeCount,
    bool IsPotentiallyIncomplete)
{
    public void Validate()
    {
        long classifiedDelta = checked(
            checked((long)BuyVolume) - checked((long)SellVolume));
        if (Delta != classifiedDelta)
            throw new InvalidDataException("CVD delta does not match classified volume.");
        if (Close != checked(Open + Delta))
            throw new InvalidDataException("CVD close does not match open plus delta.");
        if (Volume != checked(BuyVolume + SellVolume + UnknownVolume))
            throw new InvalidDataException("CVD volume does not match its components.");
        if (Low > Open || Open > High || Low > Close || Close > High)
            throw new InvalidDataException("CVD OHLC bounds are inconsistent.");
    }
}

public enum CvdDataQualityIssueKind : byte
{
    SequenceGap,
    MaybeBadBook,
    BadReceiveTimestamp,
    PublisherSpecific,
    LateEvent
}

public readonly record struct CvdDataQualityIssue(
    CvdDataQualityIssueKind Kind,
    CvdInstrumentKey Instrument,
    long TimestampNs,
    uint Sequence,
    string Message);
