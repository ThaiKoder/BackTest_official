namespace MarketData.Core.PriceAction;

public readonly record struct PriceActionCandle(
    long TimestampNanoseconds,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    decimal Volume,
    bool IsClosed = true)
{
    public bool IsValid =>
        High >= Low &&
        High >= Open &&
        High >= Close &&
        Low <= Open &&
        Low <= Close;
}
