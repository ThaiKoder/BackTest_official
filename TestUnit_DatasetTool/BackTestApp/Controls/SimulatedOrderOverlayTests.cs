using Avalonia.Headless.XUnit;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;
using LucideAvalonia.Enum;
using Avalonia.Media;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class SimulatedOrderOverlayTests
{
    [AvaloniaFact]
    public void Lucide_Action_Icon_Is_Recolored_To_The_Axis_Text_Color()
    {
        Color expected = SimulatedOrderOverlay.CloseIconColor;
        var image = Assert.IsType<DrawingImage>(
            SimulatedOrderOverlay.CreateIconImage(
                LucideIconNames.Shield,
                expected));
        var group = Assert.IsType<DrawingGroup>(image.Drawing);

        Assert.NotEmpty(group.Children);
        Assert.All(group.Children.OfType<GeometryDrawing>(), drawing =>
            Assert.Equal(expected,
                Assert.IsType<SolidColorBrush>(drawing.Pen!.Brush).Color));
    }

    [AvaloniaFact]
    public void Close_Icon_Uses_Two_Visible_Diagonal_Strokes()
    {
        var bounds = new Avalonia.Rect(100, 50, 22, 22);

        var segments = SimulatedOrderOverlay.GetCloseIconSegments(bounds);

        Assert.Equal(3, SimulatedOrderOverlay.CloseIconStrokeThickness);
        var pairs = new[]
        {
            (segments.FirstStart, segments.FirstEnd),
            (segments.SecondStart, segments.SecondEnd)
        };
        Assert.All(pairs, pair =>
        {
            Assert.True(bounds.Contains(pair.Item1));
            Assert.True(bounds.Contains(pair.Item2));
            Assert.NotEqual(pair.Item1, pair.Item2);
        });
        Assert.True(segments.FirstStart.X < segments.FirstEnd.X);
        Assert.True(segments.FirstStart.Y < segments.FirstEnd.Y);
        Assert.True(segments.SecondStart.X > segments.SecondEnd.X);
        Assert.True(segments.SecondStart.Y < segments.SecondEnd.Y);
    }

    [AvaloniaFact]
    public void Add_And_Close_Preserve_The_Exact_FixedPoint_Price()
    {
        var overlay = new SimulatedOrderOverlay();

        SimulatedOrder first = overlay.AddMarket(
            SimulatedOrderSide.Buy,
            26_750_125_000_000L);
        Assert.True(overlay.TryAddLimit(
            SimulatedOrderSide.Sell,
            26_749_500_000_000L,
            26_750_000_000_000L,
            out SimulatedOrder? second));

        Assert.Equal(26_750_125_000_000L, first.PriceFixed);
        Assert.Equal("BUY MARKET #1", first.Label);
        Assert.False(first.CanMove);
        Assert.Equal("SELL LIMIT #2", second!.Label);
        Assert.True(second.CanMove);
        Assert.Equal(SimulatedOrderStatus.Pending, second.Status);
        Assert.Equal([first, second], overlay.Orders);
        Assert.Equal(2, SimulatedOrderOverlay.LineThickness);
        Assert.Equal(ChartPalette.Accent, SimulatedOrderOverlay.LineColor);
        Assert.True(SimulatedOrderOverlay.IsLineSolid);
        Assert.Equal(LucideIconNames.X, SimulatedOrderOverlay.CloseIconName);
        Assert.Equal(
            ChartAxisLabelRenderer.Shared
                .GetStyle(ChartAxisLabelVariant.Accent).Foreground,
            SimulatedOrderOverlay.CloseIconColor);
        Assert.Equal(
            [LucideIconNames.Shield, LucideIconNames.Target],
            SimulatedOrderOverlay.ReservedActionIconNames);
        Assert.Equal(
            [ChartPalette.SimulatedOrderYellow, ChartPalette.SimulatedOrderGreen],
            SimulatedOrderOverlay.ReservedActionColors);

        Assert.True(overlay.CloseOrder(first.Id, 26_752_000_000_000L));
        Assert.Equal([second], overlay.Orders);
    }

    [AvaloniaFact]
    public void Market_Exits_Are_Placed_In_Ticks_On_The_Correct_Side()
    {
        const long tickSize = 250_000_000L;
        const long entry = 26_750_000_000_000L;
        var overlay = new SimulatedOrderOverlay();

        SimulatedOrder buy = overlay.AddMarket(
            SimulatedOrderSide.Buy,
            entry,
            tickSize,
            stopLossTicks: 32,
            takeProfitTicks: 75);
        SimulatedOrder sell = overlay.AddMarket(
            SimulatedOrderSide.Sell,
            entry,
            tickSize,
            stopLossTicks: 32,
            takeProfitTicks: 75);

        Assert.Contains(overlay.Axes, axis =>
            axis.ParentOrderId == buy.Id &&
            axis.Kind == SimulatedOrderAxisKind.StopLoss &&
            axis.PriceFixed == entry - 32 * tickSize);
        Assert.Contains(overlay.Axes, axis =>
            axis.ParentOrderId == buy.Id &&
            axis.Kind == SimulatedOrderAxisKind.TakeProfit &&
            axis.PriceFixed == entry + 75 * tickSize);
        Assert.Contains(overlay.Axes, axis =>
            axis.ParentOrderId == sell.Id &&
            axis.Kind == SimulatedOrderAxisKind.StopLoss &&
            axis.PriceFixed == entry + 32 * tickSize);
        Assert.Contains(overlay.Axes, axis =>
            axis.ParentOrderId == sell.Id &&
            axis.Kind == SimulatedOrderAxisKind.TakeProfit &&
            axis.PriceFixed == entry - 75 * tickSize);
    }

    [AvaloniaFact]
    public void Market_And_Limit_Exit_Labels_Show_Signed_Potential_Pnl_In_Usd()
    {
        const long entry = 26_750L * MarketData.Core.MarketDataFormat.FixedPointScale;
        const long twentyFivePoints =
            25L * MarketData.Core.MarketDataFormat.FixedPointScale;
        var overlay = new SimulatedOrderOverlay();
        SimulatedOrder market = overlay.AddMarket(
            SimulatedOrderSide.Buy,
            entry);
        Assert.True(overlay.SetAxisPrice(
            market.Id,
            SimulatedOrderAxisKind.StopLoss,
            entry - twentyFivePoints));
        Assert.True(overlay.SetAxisPrice(
            market.Id,
            SimulatedOrderAxisKind.TakeProfit,
            entry + twentyFivePoints));

        Assert.Equal(
            "SL -500 USD",
            overlay.GetAxisLabel(market.Id, SimulatedOrderAxisKind.StopLoss));
        Assert.Equal(
            "TP +500 USD",
            overlay.GetAxisLabel(market.Id, SimulatedOrderAxisKind.TakeProfit));

        Assert.True(overlay.TryAddLimit(
            SimulatedOrderSide.Sell,
            entry,
            entry - MarketData.Core.MarketDataFormat.FixedPointScale,
            out SimulatedOrder? limit));
        Assert.True(overlay.SetAxisPrice(
            limit!.Id,
            SimulatedOrderAxisKind.StopLoss,
            entry + twentyFivePoints));
        Assert.True(overlay.SetAxisPrice(
            limit.Id,
            SimulatedOrderAxisKind.TakeProfit,
            entry - twentyFivePoints));

        Assert.Equal(
            "SL -500 USD",
            overlay.GetAxisLabel(limit.Id, SimulatedOrderAxisKind.StopLoss));
        Assert.Equal(
            "TP +500 USD",
            overlay.GetAxisLabel(limit.Id, SimulatedOrderAxisKind.TakeProfit));

        Assert.True(overlay.MoveAxis(
            limit.Id,
            SimulatedOrderAxisKind.StopLoss,
            entry + twentyFivePoints / 2));
        Assert.Equal(
            "SL -250 USD",
            overlay.GetAxisLabel(limit.Id, SimulatedOrderAxisKind.StopLoss));
    }

    [AvaloniaFact]
    public void Limit_Draft_Stays_Temporary_Until_Confirmed_At_The_Input_Price()
    {
        const long current = 26_750_000_000_000L;
        const long moved = 26_748_000_000_000L;
        const long tickSize = 250_000_000L;
        var overlay = new SimulatedOrderOverlay();

        SimulatedOrder draft = overlay.AddLimitDraft(
            SimulatedOrderSide.Buy,
            current);
        Assert.Equal(SimulatedOrderStatus.Draft, draft.Status);

        overlay.EvaluateOrders(current, current + 10_000_000_000L,
            current - 10_000_000_000L, current);
        Assert.Equal(SimulatedOrderStatus.Draft, overlay.Orders.Single().Status);
        Assert.True(overlay.UpdateLimitDraft(
            draft.Id,
            SimulatedOrderSide.Buy,
            moved,
            current));
        Assert.True(overlay.SynchronizeLimitDraftAxes(
            draft.Id,
            tickSize,
            stopLossTicks: 8,
            takeProfitTicks: 12));
        Assert.Equal(2, overlay.Axes.Count);

        Assert.True(overlay.ConfirmLimitDraft(
            draft.Id,
            current,
            tickSize,
            stopLossTicks: 8,
            takeProfitTicks: 12));
        SimulatedOrder confirmed = Assert.Single(overlay.Orders);
        Assert.Equal(moved, confirmed.PriceFixed);
        Assert.Equal(SimulatedOrderStatus.Pending, confirmed.Status);
        Assert.Equal(2, overlay.Axes.Count);
        Assert.Equal(
            2,
            overlay.Axes.Select(axis => (axis.ParentOrderId, axis.Kind)).Distinct().Count());
    }

    [AvaloniaFact]
    public void Limit_Draft_At_Current_Price_Activates_On_Confirmation_And_Can_Cancel()
    {
        const long current = 26_750_000_000_000L;
        var overlay = new SimulatedOrderOverlay();
        SimulatedOrder cancelled = overlay.AddLimitDraft(
            SimulatedOrderSide.Sell,
            current);

        Assert.True(overlay.CancelLimitDraft(cancelled.Id));
        Assert.Empty(overlay.Orders);
        Assert.Empty(overlay.History);

        SimulatedOrder active = overlay.AddLimitDraft(
            SimulatedOrderSide.Sell,
            current);
        Assert.True(overlay.ConfirmLimitDraft(
            active.Id,
            current,
            250_000_000L,
            stopLossTicks: null,
            takeProfitTicks: null));
        Assert.Equal(
            SimulatedOrderStatus.Active,
            Assert.Single(overlay.Orders).Status);
    }

    [AvaloniaFact]
    public void CloseAll_Removes_Every_Order_Without_Recalculation()
    {
        var overlay = new SimulatedOrderOverlay();
        overlay.AddMarket(SimulatedOrderSide.Buy, 26_750_000_000_000L);
        Assert.True(overlay.TryAddLimit(
            SimulatedOrderSide.Sell,
            26_740_000_000_000L,
            26_750_000_000_000L,
            out _));
        SimulatedOrder first = overlay.Orders[0];
        SimulatedOrder second = overlay.Orders[1];
        overlay.SetAxisPrice(
            first.Id,
            SimulatedOrderAxisKind.StopLoss,
            26_755_000_000_000L);
        overlay.SetAxisPrice(
            first.Id,
            SimulatedOrderAxisKind.TakeProfit,
            26_765_000_000_000L);
        overlay.SetAxisPrice(
            second.Id,
            SimulatedOrderAxisKind.StopLoss,
            26_770_000_000_000L);

        Assert.True(overlay.CloseOrder(first.Id, 26_752_000_000_000L));
        Assert.DoesNotContain(overlay.Axes, axis => axis.ParentOrderId == first.Id);
        Assert.Single(overlay.Axes, axis => axis.ParentOrderId == second.Id);

        overlay.CloseAll(26_775_000_000_000L);

        Assert.Empty(overlay.Orders);
        Assert.Empty(overlay.Axes);
    }

    [AvaloniaFact]
    public void Close_Target_Remains_Inside_The_Plot_When_Price_Is_Offscreen()
    {
        var overlay = new SimulatedOrderOverlay();
        SimulatedOrder order = overlay.AddMarket(SimulatedOrderSide.Buy, 100);
        var plot = new Avalonia.Rect(50, 20, 600, 300);

        Avalonia.Point above = overlay.GetCloseTargetCenter(
            order.Id,
            plot,
            _ => plot.Top - 500);
        Avalonia.Point below = overlay.GetCloseTargetCenter(
            order.Id,
            plot,
            _ => plot.Bottom + 500);

        Assert.True(plot.Contains(above));
        Assert.True(plot.Contains(below));
        Assert.Equal(above.X, below.X);
    }
}
