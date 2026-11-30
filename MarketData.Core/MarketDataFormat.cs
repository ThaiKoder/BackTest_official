namespace MarketData.Core;

/// <summary>
/// Defines the shared units and binary layout used by every market-data component.
/// </summary>
public static class MarketDataFormat
{
    public const int CandleRecordSize = 45;
    public const int FileIndexRecordSize = sizeof(uint) * 2;

    public const long FixedPointScale = 1_000_000_000L;
    public const long NanosecondsPerSecond = 1_000_000_000L;
    public const long NanosecondsPerMinute = 60L * NanosecondsPerSecond;
    public const long NanosecondsPerHour = 60L * NanosecondsPerMinute;
    public const long NanosecondsPerDay = 24L * NanosecondsPerHour;
}
