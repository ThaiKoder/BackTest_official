using DatasetToolTest.TestInfrastructure;
using global::DatasetTool;
using MarketData.Core;
using MarketData.Core.Trades;

namespace DatasetToolTest.DatasetTool;

public sealed class TradeTapeCacheTests
{
    private static readonly long Start = new DateTimeOffset(2026, 11, 2, 15, 0, 0, TimeSpan.Zero)
        .ToUnixTimeSeconds() * MarketDataFormat.NanosecondsPerSecond;

    private static readonly Mbp10Level[] Levels = Enumerable.Repeat(new Mbp10Level(20_000, 20_001, 1, 1, 1, 1), 10).ToArray();

    private static Mbp10Event Mbp(long ts, char action, char side, long price, uint size, uint sequence, string symbol) =>
        new(ts, ts, 10, 1, 42, action, side, 0, price, size, 0, 0, sequence, symbol, Levels);

    [Fact]
    public void Mbp10_trades_keep_the_aggressor_side_and_skip_book_updates_and_duplicates()
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.PathFor("glbx-mdp3-20261102.mbp-10.bin");
        using (var writer = new Mbp10BinaryWriter(path))
        {
            writer.Write(Mbp(Start, 'T', 'B', 20_000 * MarketDataFormat.FixedPointScale, 7, 1, "NQZ6"));
            writer.Write(Mbp(Start + 1, 'A', 'B', 19_999 * MarketDataFormat.FixedPointScale, 3, 2, "NQZ6"));
            // Same event published twice: counted once.
            writer.Write(Mbp(Start + 2, 'T', 'A', 20_001 * MarketDataFormat.FixedPointScale, 2, 3, "NQZ6"));
            writer.Write(Mbp(Start + 2, 'T', 'A', 20_001 * MarketDataFormat.FixedPointScale, 2, 3, "NQZ6"));
            writer.Write(Mbp(Start + 3, 'T', 'N', 20_002 * MarketDataFormat.FixedPointScale, 4, 4, "NQH7"));
            writer.Complete();
        }

        var tape = TradeTapeCache.Extract(path, "mbp-10");

        Assert.Equal(3, tape.Count);
        Assert.Equal([TradeSide.Buy, TradeSide.Sell, TradeSide.Unknown], tape.Sides);
        Assert.Equal([7u, 2u, 4u], tape.Sizes);
        Assert.Equal(20_001d, tape[1].PriceValue);
        Assert.Equal("NQH7", tape.Symbols[tape.SymbolIndexes[2]]);
        Assert.Equal("NQZ6", tape.MostTradedOutright());
        Assert.Equal(2, tape.Select("NQZ6").Count);
        Assert.Single(tape.Select("NQZ6", Start + 1, Start + 3).Timestamps);
        Assert.Equal(new DateOnly(2026, 11, 2), TradeTapeCache.SourceDate(path));
    }

    [Fact]
    public void Mbo_trades_are_extracted_with_their_own_record_layout()
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.PathFor("glbx-mdp3-20261102.mbo.bin");
        using (var writer = new MboBinaryWriter(path))
        {
            writer.Write(new MboEvent(Start, Start, 160, 1, 42, 'T', 'B', 25_000 * MarketDataFormat.FixedPointScale, 6, 0, 0, 0, 0, 1, "NQZ6"));
            writer.Write(new MboEvent(Start + 1, Start + 1, 160, 1, 42, 'F', 'A', 25_000 * MarketDataFormat.FixedPointScale, 6, 0, 1, 0, 0, 2, "NQZ6"));
            writer.Write(new MboEvent(Start + 2, Start + 2, 160, 1, 42, 'T', 'A', 25_001 * MarketDataFormat.FixedPointScale, 2, 0, 2, 0, 0, 3, "NQZ6"));
            writer.Complete();
        }

        var tape = TradeTapeCache.Extract(path, "mbo");

        Assert.Equal(2, tape.Count);
        Assert.Equal([TradeSide.Buy, TradeSide.Sell], tape.Sides);
        Assert.Equal([6u, 2u], tape.Sizes);
        Assert.Equal(25_001d, tape[1].PriceValue);
        Assert.Equal([Start, Start + 2], tape.Timestamps);
    }

    [Fact]
    public void Load_writes_a_cache_next_to_the_source_and_reuses_it_until_the_source_changes()
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.PathFor("glbx-mdp3-20261102.mbp-10.bin");
        using (var writer = new Mbp10BinaryWriter(path))
        {
            writer.Write(Mbp(Start, 'T', 'B', 20_000 * MarketDataFormat.FixedPointScale, 7, 1, "NQZ6"));
            writer.Write(Mbp(Start + 5, 'T', 'A', 20_001 * MarketDataFormat.FixedPointScale, 3, 2, "NQZ6"));
            writer.Complete();
        }
        Assert.False(TradeTapeCache.IsCached(path));
        var progress = new List<int>();

        var first = TradeTapeCache.Load(path, "mbp-10", progress: progress.Add);

        Assert.True(File.Exists(TradeTapeCache.CachePath(path)));
        Assert.True(TradeTapeCache.IsCached(path));
        Assert.Equal(100, progress[^1]);
        var cached = TradeTapeCache.Load(path, "mbp-10");
        Assert.Equal(first.Timestamps, cached.Timestamps);
        Assert.Equal(first.Prices, cached.Prices);
        Assert.Equal(first.Sizes, cached.Sizes);
        Assert.Equal(first.Sides, cached.Sides);
        Assert.Equal(first.Symbols, cached.Symbols);

        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
        Assert.False(TradeTapeCache.IsCached(path));
        Assert.Equal(2, TradeTapeCache.Load(path, "mbp-10").Count);
        Assert.True(TradeTapeCache.IsCached(path));
    }

    [Fact]
    public void Tapes_are_concatenated_in_time_order_with_a_merged_symbol_table()
    {
        var a = new TradeTape.Builder();
        a.Add(Start + 10, 1, 1, TradeSide.Buy, 0);
        a.Add(Start, 2, 1, TradeSide.Sell, 0);
        var b = new TradeTape.Builder();
        b.Add(Start + 5, 3, 2, TradeSide.Unknown, 0);

        var tape = TradeTape.Concat([a.Build(["NQZ6"]), b.Build(["NQH7"])]);

        Assert.Equal([Start, Start + 5, Start + 10], tape.Timestamps);
        Assert.Equal("NQH7", tape.Symbols[tape.SymbolIndexes[1]]);
        Assert.Equal(1, tape.LowerBound(Start + 1));
        Assert.Equal(TradeSide.Unknown, TradePrint.SideFromDatabento('N'));
        Assert.Equal(TradeSide.Buy, TradePrint.SideFromDatabento('B'));
    }
}
