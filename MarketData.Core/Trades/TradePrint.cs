namespace MarketData.Core.Trades;

/// <summary>Aggressor side of an executed trade.</summary>
public enum TradeSide : byte
{
    Unknown = 0,
    Buy = 1,
    Sell = 2
}

/// <summary>
/// One executed trade (TRADE record): timestamp in Unix nanoseconds, fixed-point price
/// (<see cref="MarketDataFormat.FixedPointScale"/>), size and aggressor side. The symbol is an index in
/// the symbol table of the tape that holds the trade.
/// </summary>
public readonly record struct TradePrint(long TimestampNs, long Price, uint Size, TradeSide Side, ushort SymbolIndex = 0)
{
    public double PriceValue => Price / (double)MarketDataFormat.FixedPointScale;

    /// <summary>Maps a Databento aggressor side (<c>B</c>, <c>A</c>, <c>N</c>) to a <see cref="TradeSide"/>.</summary>
    public static TradeSide SideFromDatabento(char side) => side switch
    {
        'B' => TradeSide.Buy,
        'A' => TradeSide.Sell,
        _ => TradeSide.Unknown
    };
}
