using BacktestApp.Controls;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core.Trades;

namespace TestUnit_DatasetTool.BackTestApp.Indicators;

public sealed class FootprintIncrementalTests
{
    private const long Tick = 250_000_000;
    private const long Price = 6_000_000_000_000;

    [Fact]
    public void Updates_share_unchanged_rows_but_recompute_adjacent_ratios_and_stack_membership()
    {
        var settings = new FootprintOptions();
        var full = new FootprintBar(Tick);
        for (int i = 0; i < 10; i++)
        {
            full.Add(new(i, Price+i*Tick, 2, TradeSide.Sell));
            full.Add(new(i, Price+i*Tick, 6, TradeSide.Buy));
        }
        full.Finish(settings);
        var update = full.Copy();
        update.Add(new(11, Price+2*Tick, 2, TradeSide.Sell));
        update.Finish(settings);
        Assert.Same(full.Rows[9], update.Rows[9]);
        Assert.NotSame(full.Rows[2], update.Rows[2]);
        Assert.True(full.Rows[1].AskStack);
        Assert.False(update.Rows[1].AskStack);
        Assert.Equal(300, full.Rows[3].AskRatio);
        Assert.Equal(150, update.Rows[3].AskRatio);
        Assert.Same(update.Rows[2], update.Poc);
        Assert.Equal(80, full.Total);
        Assert.Equal(82, update.Total);
    }

    [Fact]
    public void Synthetic_ES_burst_matches_history_for_all_rows_at_replay_checkpoints()
    {
        using var data = new TemporaryBinaryDataset();
        long t = new DateTimeOffset(2026, 11, 2, 15, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000;
        const int count = 100_000;
        long expectedVolume = 0, expectedDelta = 0;
        var random = new Random(73);
        using (var writer = new TradesBinaryWriter(data.PathFor("glbx-mdp3-20261102.trades.bin")))
        {
            for (int i = 0; i < count; i++)
            {
                char side = "ABN"[random.Next(3)];
                uint size = (uint)random.Next(1, 21);
                long price = Price + Tick * random.Next(-40, 41);
                long time = t + i * 10_000L;
                writer.Write(new(time, time, 0, 1, 42, 'T', side, 0, price, size, 0, 0, (uint)i, "ESZ6"));
                expectedVolume += size;
                expectedDelta += side == 'B' ? size : side == 'A' ? -(long)size : 0;
            }
            writer.Complete();
        }
        var options = new FootprintOptions { Mode = FootprintMode.Absorption, Group = 2, Ratio = 130, Stack = 2 };
        var history = new FootprintSource(data.DirectoryPath, "trades", "ESZ6");
        var replay = new FootprintSource(data.DirectoryPath, "trades", "ESZ6");
        FootprintBar? current = null;
        long start = t;
        for (int i = 1; i <= 100; i++)
        {
            long end = t + i * 10_000_000L;
            current = replay.Read(start, end, options, default, current);
            start = end;
            if (i % 10 != 0) continue;
            var expected = history.Read(t, end, options, default);
            Assert.Equal(expected.Poc!.Price, current.Poc!.Price);
            Assert.Equal(expected.Rows.Length, current.Rows.Length);
            for (int j = 0; j < expected.Rows.Length; j++)
            {
                var a = expected.Rows[j];
                var b = current.Rows[j];
                Assert.Equal((a.Price, a.Bid, a.Ask, a.Unknown, a.Count), (b.Price, b.Bid, b.Ask, b.Unknown, b.Count));
                Assert.Equal((a.AskRatio, a.BidRatio, a.AskStack, a.BidStack, a.Absorption),
                    (b.AskRatio, b.BidRatio, b.AskStack, b.BidStack, b.Absorption));
            }
        }
        Assert.Equal(expectedVolume, current!.Total);
        Assert.Equal(expectedDelta, current.Delta);
        Assert.Equal(count, current.Rows.Sum(r => r.Count));
    }
}
