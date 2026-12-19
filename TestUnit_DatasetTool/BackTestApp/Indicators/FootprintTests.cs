using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core.Trades;

namespace TestUnit_DatasetTool.BackTestApp.Indicators;

public sealed class FootprintTests
{
    private const long Tick = 250_000_000;
    private const long Price = 20_000_000_000_000;

    [Fact]
    public void Grouping_conserves_unknown_volume_and_signed_delta()
    {
        var o = new FootprintOptions { Group = 2 };
        var bar = new FootprintBar(o.Step);
        bar.Add(new(0, Price, 5, TradePrint.SideFromDatabento('A')));
        bar.Add(new(1, Price + Tick, 3, TradePrint.SideFromDatabento('B')));
        bar.Add(new(2, Price, 7, TradePrint.SideFromDatabento('N')));
        bar.Add(new(3, Price + 2 * Tick, 14, TradeSide.Sell));
        bar.Finish(o);
        Assert.Equal(2, bar.Rows.Length);
        Assert.Equal(29, bar.Total);
        Assert.Equal(-16, bar.Delta);
        var row = Assert.IsType<FootprintLevel>(bar.Poc);
        Assert.Equal((Price, 5L, 3L, 7L, 15L, -2L, 3L),
            (row.Price, row.Bid, row.Ask, row.Unknown, row.Total, row.Delta, row.Count));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Stacks_require_consecutive_diagonals_with_a_real_denominator(bool buying)
    {
        var bar = new FootprintBar(Tick);
        for (int i = 0; i < 6; i++)
        {
            long price = Price + (i == 5 ? 7 : i) * Tick * (buying ? 1 : -1);
            bar.Add(new(i, price, 2, buying ? TradeSide.Sell : TradeSide.Buy));
            bar.Add(new(i, price, i == 4 ? 5u : 6u, buying ? TradeSide.Buy : TradeSide.Sell));
        }
        bar.Finish(new());
        var rows = buying ? bar.Rows : bar.Rows.Reverse().ToArray();
        Assert.Equal(new double?[] { null, 300, 300, 300, 250, null },
            rows.Select(r => buying ? r.AskRatio : r.BidRatio));
        Assert.Equal([false, true, true, true, false, false], rows.Select(r => buying ? r.AskStack : r.BidStack));
    }

    [Fact]
    public void Replay_extension_matches_history_without_duplicate_mbo_or_other_contracts()
    {
        using var data = new TemporaryBinaryDataset();
        long t = new DateTimeOffset(2026, 11, 2, 15, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000;
        using (var writer = new MboBinaryWriter(data.PathFor("glbx-mdp3-20261102.mbo.bin")))
        {
            var trade = new MboEvent(t, t, 160, 1, 42, 'T', 'B', Price, 6, 0, 0, 0, 0, 1, "NQZ6");
            writer.Write(trade);
            writer.Write(trade);
            writer.Write(new(t, t, 160, 1, 42, 'F', 'A', Price, 6, 0, 1, 0, 0, 2, "NQZ6"));
            writer.Write(new(t, t, 160, 1, 43, 'T', 'A', Price, 9, 0, 1, 0, 0, 3, "NQH7"));
            writer.Write(new(t+1, t+1, 160, 1, 42, 'T', 'A', Price, 2, 0, 1, 0, 0, 4, "NQZ6"));
            writer.Complete();
        }
        var source = new FootprintSource(data.DirectoryPath, "mbo", "NQ front contract");
        var first = source.Read(t, t+1, new(), default);
        var next = source.Read(t+1, t+2, new(), default, first);
        var full = source.Read(t, t+2, new(), default);
        Assert.Equal(6, first.Total);
        Assert.Equal((8L, 4L, 2L), (next.Total, next.Delta, next.Rows.Single().Count));
        Assert.Equal((full.Total, full.Delta), (next.Total, next.Delta));
    }

    [AvaloniaFact]
    public async Task Chart_loads_trades_and_rewind_hides_cached_future_volume()
    {
        using var data = new TemporaryBinaryDataset();
        long t = new DateTimeOffset(2026, 11, 2, 15, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000;
        using (var writer = new TradesBinaryWriter(data.PathFor("glbx-mdp3-20261102.trades.bin")))
        {
            writer.Write(new(t, t, 0, 1, 42, 'T', 'A', 0, Price, 8, 0, 0, 1, "ESZ6"));
            writer.Write(new(t+1, t+1, 0, 1, 42, 'T', 'B', 0, Price, 3, 0, 0, 2, "ESZ6"));
            writer.Complete();
        }
        var indicator = new FootprintIndicator();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        indicator.Connect(data.DirectoryPath, "trades", "ESZ6", () => ready.TrySetResult());
        foreach (var cutoff in new long?[] { null, t, t+1 })
        {
            ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            indicator.BeginFrame(1_000_000_000, null);
            Assert.Null(indicator.GetBar(t, cutoff));
            using (var ctx = new DrawingGroup().Open())
                indicator.Render(ctx, new Rect(0, 0, 600, 400), _ => 0, p => p);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            indicator.BeginFrame(1_000_000_000, null);
            var bar = Assert.IsType<FootprintBar>(indicator.GetBar(t, cutoff));
            Assert.Equal(cutoff == t ? 8 : 11, bar.Total);
            Assert.Equal(cutoff == t ? -8 : -5, bar.Delta);
        }
    }

    [AvaloniaFact]
    public void Settings_are_detached_and_all_enabled_modes_draw_at_both_zoom_levels()
    {
        var indicator = new FootprintIndicator();
        var editor = new IndicatorSettingsWindow(new("Footprint", new(true, null, null, indicator.Options),
            60, 1, false, false, "Graphique"));
        var result = editor.Test_CreateResult()!.Footprint!;
        Assert.NotSame(indicator.Options, result);
        Assert.Equal(indicator.Options, result);
        var bar = new FootprintBar(Tick);
        bar.Add(new(0, Price, 7, TradeSide.Buy));
        bar.Finish(result);
        var plot = new Rect(0, 0, 600, 400);
        foreach (var mode in Enum.GetValues<FootprintMode>().Take(5))
        {
            indicator.Configure(result with { Mode = mode });
            var drawing = new DrawingGroup();
            using (var ctx = drawing.Open())
            {
                indicator.BeginFrame(1_000_000_000, new Point(300, 120));
                foreach (double pitch in new[] { 4d, 120d })
                    indicator.DrawBar(ctx, plot, bar, 300, pitch, 120, p => 120 + (20000 - p) * 80);
            }
            Assert.NotEmpty(drawing.Children);
        }
    }
}
