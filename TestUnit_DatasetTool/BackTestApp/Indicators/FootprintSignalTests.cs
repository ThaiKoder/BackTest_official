using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core.Trades;

namespace TestUnit_DatasetTool.BackTestApp.Indicators;

public sealed class FootprintSignalTests
{
    private const long P = 20_000_000_000_000, Tick = 250_000_000;
    private static readonly long Start = new DateTimeOffset(2026, 11, 2, 15, 0, 0, TimeSpan.Zero)
        .ToUnixTimeSeconds() * 1_000_000_000;
    private static MboEvent Order(long n, char action, ulong id, uint size = 40, char side = 'B') =>
        new(Start+n, Start+n, 160, 1, 42, action, side, P, size, 0, id, 0, 0, (uint)n, "NQZ6");

    [Theory]
    [InlineData(true, 2, true)]
    [InlineData(false, -2, true)]
    [InlineData(true, -2, false)]
    [InlineData(false, 2, false)]
    public void Absorption_requires_a_later_rejection_and_respects_direction(bool bid, int move, bool confirmed)
    {
        var detector = new AbsorptionDetector(new(), Tick);
        var signals = new List<FlowSignal>();
        var side = bid ? TradeSide.Sell : TradeSide.Buy;
        detector.Process(new(1, P, 60, side), signals.Add);
        detector.Process(new(2, P, 900, TradeSide.Unknown), signals.Add);
        Assert.Empty(signals);
        detector.Refill(P, bid, 3);
        detector.Process(new(4, P, 40, side), signals.Add);
        Assert.Equal(FlowState.Forming, Assert.Single(signals).State);
        detector.Process(new(5, P + move * Tick, 1, TradeSide.Unknown), signals.Add);
        Assert.Equal(2, signals.Count);
        Assert.Equal(confirmed ? FlowState.Confirmed : FlowState.Invalidated, signals[1].State);
        Assert.Equal((5L, bid, 100L, 2, 1), (signals[1].Time, signals[1].Bid, signals[1].Executed,
            signals[1].Attempts, signals[1].Refills));
    }

    [Fact]
    public void Window_dominance_and_score_reject_weak_evidence()
    {
        var detector = new AbsorptionDetector(new() { Score = 95 }, Tick);
        var signals = new List<FlowSignal>();
        detector.Process(new(0, P, 90, TradeSide.Buy), signals.Add);
        detector.Process(new(4_000_000_000, P, 10, TradeSide.Buy), signals.Add);
        detector.Process(new(4_000_000_001, P, 40, TradeSide.Sell), signals.Add);
        detector.Process(new(4_000_000_002, P, 90, TradeSide.Buy), signals.Add);
        detector.Process(new(4_000_000_003, P - 2*Tick, 1, TradeSide.Sell), signals.Add);
        Assert.Empty(signals);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Mbo_chain_needs_three_executed_reloads_and_is_causal_on_rewind(bool native)
    {
        using var data = new TemporaryBinaryDataset();
        using (var writer = new MboBinaryWriter(data.PathFor("glbx-mdp3-20261102.mbo.bin")))
        {
            ulong id = 50;
            writer.Write(Order(0, 'A', id));
            for (int i = 1; i <= 3; i++)
            {
                writer.Write(Order(i*10, 'T', 100, 40, 'A'));
                writer.Write(Order(i*10+1, 'F', id));
                if (!native) writer.Write(Order(i*10+2, 'C', id++));
                writer.Write(Order(i*10+3, native ? 'M' : 'A', id));
            }
            writer.Complete();
        }
        var source = new FootprintSource(data.DirectoryPath, "mbo", "NQZ6");
        var options = new FootprintOptions { Mode = FootprintMode.Icebergs };
        var full = source.Read(Start, Start+34, options, default);
        var row = Assert.Single(full.Rows);
        Assert.Equal((120L, 3L, 120L), (row.Bid, row.Count, row.BidAdded));
        Assert.Equal(native ? FlowState.Native : FlowState.Synthetic, row.Iceberg!.State);
        Assert.Equal((120L, 3, Start + 33), (row.Iceberg.Executed, row.Iceberg.Refills, row.Iceberg.Time));
        var before = source.Read(Start, Start+33, options, default);
        Assert.Null(before.Rows.Single().Iceberg);
        var advanced = source.Read(Start+33, Start+34, options, default, before);
        Assert.Equal(row.Iceberg, advanced.Rows.Single().Iceberg);
        Assert.Null(before.Rows.Single().Iceberg);
    }

    [Fact]
    public void Cancels_snapshots_resets_wrong_side_and_late_adds_cannot_create_an_iceberg()
    {
        var book = new FootprintBook(new());
        book.OnOrder(Order(0, 'A', 1));
        book.OnOrder(Order(1, 'C', 1));
        book.OnOrder(Order(2, 'A', 2));
        book.OnOrder(Order(3, 'F', 2, 40, 'A'));
        book.OnOrder(Order(4, 'M', 2));
        book.OnOrder(Order(5, 'F', 2));
        book.OnOrder(Order(6, 'R', 0));
        book.OnOrder(Order(7, 'A', 2) with { Flags = 32 });
        book.OnOrder(Order(8, 'F', 2));
        book.OnOrder(Order(300_000_009, 'M', 2));
        Assert.Empty(book.Events);
    }

    [Fact]
    public void Mbp10_requires_depletion_then_replenishment_at_the_same_level()
    {
        using var data = new TemporaryBinaryDataset();
        using (var writer = new Mbp10BinaryWriter(data.PathFor("glbx-mdp3-20261102.mbp-10.bin")))
        {
            void Depth(int n, char action, uint size, long price)
            {
                var levels = new Mbp10Level[10];
                levels[2] = new(price, P + Tick, size, 12, 1, 1);
                writer.Write(new(Start+n, Start+n, 10, 1, 42, action, 'A', 2, P, 110, 0, 0, (uint)n, "NQZ6", levels));
            }
            Depth(1, 'T', 150, P);
            Depth(2, 'C', 40, P);
            Depth(3, 'A', 130, P);
            Depth(4, 'A', 200, P + Tick);
            writer.Complete();
        }
        var source = new FootprintSource(data.DirectoryPath, "mbp-10", "NQZ6");
        var o = new FootprintOptions { Mode = FootprintMode.Absorption };
        var row = source.Read(Start, Start+5, o, default).Rows.Single();
        Assert.Equal((110L, 90L, 1), (row.Total, row.BidAdded, row.Refills));
        Assert.Null(row.Iceberg);
        Assert.Equal(0, source.Read(Start, Start+3, o, default).Rows.Single().Refills);
    }

    [Fact]
    public void Trades_show_no_future_confirmation_and_no_order_information()
    {
        using var data = new TemporaryBinaryDataset();
        using (var writer = new TradesBinaryWriter(data.PathFor("glbx-mdp3-20261102.trades.bin")))
        {
            writer.Write(new(Start, Start, 0, 1, 42, 'T', 'B', 0, P, 150, 0, 0, 1, "NQZ6"));
            writer.Write(new(Start+1, Start+1, 0, 1, 42, 'T', 'A', 0, P-2*Tick, 1, 0, 0, 2, "NQZ6"));
            writer.Complete();
        }
        var source = new FootprintSource(data.DirectoryPath, "trades", "NQZ6");
        var o = new FootprintOptions { Mode = FootprintMode.Absorption };
        var after = source.Read(Start, Start+2, o, default);
        var before = source.Read(Start, Start+1, o, default);
        Assert.Equal(FlowState.Confirmed, after.Rows.Last().Absorption!.State);
        Assert.Equal(FlowState.Forming, before.Rows.Single().Absorption!.State);
        Assert.Null(before.Rows.Single().Iceberg);
    }

    [AvaloniaFact]
    public void Source_capabilities_settings_and_signal_tooltips_follow_the_active_schema()
    {
        var indicator = new FootprintIndicator();
        foreach (var schema in new[] { "trades", "mbp-10", "mbo" })
        {
            indicator.Connect(".", schema, "NQZ6", null);
            Assert.True(indicator.Options.CanAbsorb);
            Assert.Equal(schema == "mbo", indicator.Options.CanDetectIcebergs);
            var editor = new IndicatorSettingsWindow(new("Footprint", new(true, null, null, indicator.Options),
                60, 1, false, false, "Graphique"));
            Assert.NotSame(indicator.Options.Detection, editor.Test_CreateResult()!.Footprint!.Detection);
            foreach (var mode in new[] { FootprintMode.Absorption, FootprintMode.Icebergs })
            {
                indicator.Configure(indicator.Options with { Mode = mode });
                if (mode == FootprintMode.Icebergs && schema != "mbo")
                {
                    Assert.Equal(FootprintMode.Absorption, indicator.Options.Mode);
                    continue;
                }
                var bar = new FootprintBar(Tick);
                bar.Add(new(Start, P, 120, TradeSide.Sell));
                bar.Apply(new FlowSignal(Start, P, true, mode == FootprintMode.Absorption ?
                    FlowState.Confirmed : FlowState.Native, 90, 120, 3, 3, 100, 50, 40));
                bar.Finish(indicator.Options);
                var drawing = new DrawingGroup();
                using var ctx = drawing.Open();
                var plot = new Rect(0, 0, 650, 400);
                indicator.BeginFrame(1000, new Point(275, 120));
                indicator.DrawBar(ctx, plot, bar, 300, 120, 120, p => 120 + (20000 - p) * 80);
                indicator.Render(ctx, plot, _ => 0, p => p);
                Assert.Contains("90/100", indicator.HoverText);
            }
        }
        indicator.Connect(".", "ohlcv", null, null);
        Assert.False(indicator.Options.UsesSignals);
    }
}
