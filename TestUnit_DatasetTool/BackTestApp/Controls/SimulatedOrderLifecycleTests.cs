using Avalonia.Headless.XUnit;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class SimulatedOrderLifecycleTests
{
    [AvaloniaTheory]
    [InlineData((int)SimulatedOrderSide.Buy, 90, true)]
    [InlineData((int)SimulatedOrderSide.Buy, 100, false)]
    [InlineData((int)SimulatedOrderSide.Buy, 110, true)]
    [InlineData((int)SimulatedOrderSide.Sell, 110, true)]
    [InlineData((int)SimulatedOrderSide.Sell, 100, false)]
    [InlineData((int)SimulatedOrderSide.Sell, 90, true)]
    public void Limit_Placement_Depends_On_The_Current_Price(
        int sideValue,
        long limitPrice,
        bool expected)
    {
        var overlay = new SimulatedOrderOverlay();

        bool added = overlay.TryAddLimit(
            (SimulatedOrderSide)sideValue,
            limitPrice,
            currentPriceFixed: 100,
            out SimulatedOrder? order);

        Assert.Equal(expected, added);
        Assert.Equal(expected, order is not null);
        Assert.Equal(expected ? 1 : 0, overlay.Orders.Count);
    }

    [AvaloniaTheory]
    [InlineData((int)SimulatedOrderSide.Buy, 110, 109, 95, false)]
    [InlineData((int)SimulatedOrderSide.Buy, 110, 110, 95, true)]
    [InlineData((int)SimulatedOrderSide.Buy, 90, 105, 91, false)]
    [InlineData((int)SimulatedOrderSide.Buy, 90, 105, 90, true)]
    [InlineData((int)SimulatedOrderSide.Sell, 110, 109, 95, false)]
    [InlineData((int)SimulatedOrderSide.Sell, 110, 110, 95, true)]
    [InlineData((int)SimulatedOrderSide.Sell, 90, 105, 91, false)]
    [InlineData((int)SimulatedOrderSide.Sell, 90, 105, 90, true)]
    public void Pending_Limit_Triggers_Only_After_Crossing_Its_Line(
        int sideValue,
        long limitPrice,
        long high,
        long low,
        bool expectedTriggered)
    {
        var overlay = new SimulatedOrderOverlay();
        Assert.True(overlay.TryAddLimit(
            (SimulatedOrderSide)sideValue,
            limitPriceFixed: limitPrice,
            currentPriceFixed: 100,
            out SimulatedOrder? order));

        overlay.EvaluateOrders(open: 100, high, low, close: 100);

        SimulatedOrder evaluated = Assert.Single(overlay.Orders);
        Assert.Equal(
            expectedTriggered
                ? SimulatedOrderStatus.Active
                : SimulatedOrderStatus.Pending,
            evaluated.Status);
        Assert.Equal(!expectedTriggered, evaluated.CanMove);
        Assert.Equal(order!.Id, evaluated.Id);
    }

    [AvaloniaFact]
    public void Moving_A_Pending_Limit_Across_Current_Price_Reverses_The_Trigger()
    {
        var overlay = new SimulatedOrderOverlay();
        Assert.True(overlay.TryAddLimit(
            SimulatedOrderSide.Buy,
            limitPriceFixed: 110,
            currentPriceFixed: 100,
            out SimulatedOrder? order));

        Assert.True(overlay.Move(
            order!.Id,
            priceFixed: 90,
            currentPriceFixed: 100));

        SimulatedOrder moved = Assert.Single(overlay.Orders);
        Assert.Equal(SimulatedOrderTriggerDirection.Below, moved.TriggerDirection);
        overlay.EvaluateOrders(open: 100, high: 120, low: 91, close: 105);
        Assert.Equal(
            SimulatedOrderStatus.Pending,
            Assert.Single(overlay.Orders).Status);
        overlay.EvaluateOrders(open: 105, high: 106, low: 90, close: 92);
        Assert.Equal(
            SimulatedOrderStatus.Active,
            Assert.Single(overlay.Orders).Status);
    }

    [AvaloniaFact]
    public void Triggered_Limit_Locks_Movement_And_Evaluates_Protection_Later()
    {
        var overlay = new SimulatedOrderOverlay();
        Assert.True(overlay.TryAddLimit(
            SimulatedOrderSide.Buy,
            limitPriceFixed: 110,
            currentPriceFixed: 100,
            out SimulatedOrder? order));
        Assert.True(overlay.SetAxisPrice(
            order!.Id,
            SimulatedOrderAxisKind.StopLoss,
            105));
        Assert.False(overlay.Move(
            order.Id,
            priceFixed: 104,
            currentPriceFixed: 100));

        overlay.EvaluateOrders(open: 100, high: 116, low: 99, close: 112);

        SimulatedOrder triggered = Assert.Single(overlay.Orders);
        Assert.Equal(SimulatedOrderStatus.Active, triggered.Status);
        Assert.False(triggered.CanMove);
        Assert.False(overlay.Move(triggered.Id, 89, currentPriceFixed: 100));
        Assert.Empty(overlay.History);

        overlay.EvaluateOrders(open: 112, high: 113, low: 104, close: 105);

        CompletedSimulatedOrder completed = Assert.Single(overlay.History);
        Assert.Equal(SimulatedOrderKind.Limit, completed.Kind);
        Assert.Equal(SimulatedOrderOutcome.StopLoss, completed.Outcome);
        Assert.Empty(overlay.Orders);
        Assert.Empty(overlay.Axes);
    }

    [AvaloniaFact]
    public void Sell_Limit_Mirrors_Buy_Limit_Activation_And_Protection()
    {
        var overlay = new SimulatedOrderOverlay();
        Assert.True(overlay.TryAddLimit(
            SimulatedOrderSide.Sell,
            limitPriceFixed: 90,
            currentPriceFixed: 100,
            out SimulatedOrder? order));
        Assert.True(overlay.SetAxisPrice(
            order!.Id,
            SimulatedOrderAxisKind.StopLoss,
            95));

        overlay.EvaluateOrders(open: 100, high: 101, low: 84, close: 88);

        SimulatedOrder triggered = Assert.Single(overlay.Orders);
        Assert.Equal(SimulatedOrderStatus.Active, triggered.Status);
        Assert.False(triggered.CanMove);
        Assert.Empty(overlay.History);

        overlay.EvaluateOrders(open: 88, high: 96, low: 87, close: 95);

        CompletedSimulatedOrder completed = Assert.Single(overlay.History);
        Assert.Equal(SimulatedOrderSide.Sell, completed.Side);
        Assert.Equal(SimulatedOrderOutcome.StopLoss, completed.Outcome);
        Assert.Equal(-5, completed.RealizedPnlFixed);
        Assert.Empty(overlay.Orders);
    }

    [AvaloniaFact]
    public void Manual_Close_Records_Only_An_Activated_Limit()
    {
        var overlay = new SimulatedOrderOverlay();
        Assert.True(overlay.TryAddLimit(
            SimulatedOrderSide.Buy,
            limitPriceFixed: 110,
            currentPriceFixed: 100,
            out SimulatedOrder? pending));

        Assert.True(overlay.CloseOrder(pending!.Id, currentPriceFixed: 95));
        Assert.Empty(overlay.History);

        Assert.True(overlay.TryAddLimit(
            SimulatedOrderSide.Buy,
            limitPriceFixed: 110,
            currentPriceFixed: 100,
            out SimulatedOrder? activated));
        overlay.EvaluateOrders(open: 100, high: 110, low: 99, close: 112);

        Assert.True(overlay.CloseOrder(activated!.Id, currentPriceFixed: 115));

        CompletedSimulatedOrder completed = Assert.Single(overlay.History);
        Assert.Equal(SimulatedOrderKind.Limit, completed.Kind);
        Assert.Equal(SimulatedOrderOutcome.Cancelled, completed.Outcome);
        Assert.Equal(5, completed.RealizedPnlFixed);
    }

    [AvaloniaFact]
    public void Buy_And_Sell_Expose_Opposite_Unrealized_Value_States()
    {
        var overlay = new SimulatedOrderOverlay();
        SimulatedOrder buy = overlay.AddMarket(SimulatedOrderSide.Buy, 100);
        SimulatedOrder sell = overlay.AddMarket(SimulatedOrderSide.Sell, 100);

        overlay.EvaluateOrders(open: 100, high: 112, low: 98, close: 110);

        SimulatedOrder evaluatedBuy = overlay.Orders.Single(order => order.Id == buy.Id);
        SimulatedOrder evaluatedSell = overlay.Orders.Single(order => order.Id == sell.Id);
        Assert.Equal(SimulatedOrderValueState.Positive, evaluatedBuy.ValueState);
        Assert.Equal(10, evaluatedBuy.UnrealizedPnlFixed);
        Assert.Equal(SimulatedOrderValueState.Negative, evaluatedSell.ValueState);
        Assert.Equal(-10, evaluatedSell.UnrealizedPnlFixed);
    }

    [AvaloniaTheory]
    [InlineData((int)SimulatedOrderSide.Buy, (int)SimulatedOrderAxisKind.StopLoss, 90, true)]
    [InlineData((int)SimulatedOrderSide.Buy, (int)SimulatedOrderAxisKind.StopLoss, 110, false)]
    [InlineData((int)SimulatedOrderSide.Buy, (int)SimulatedOrderAxisKind.TakeProfit, 110, true)]
    [InlineData((int)SimulatedOrderSide.Buy, (int)SimulatedOrderAxisKind.TakeProfit, 90, false)]
    [InlineData((int)SimulatedOrderSide.Buy, (int)SimulatedOrderAxisKind.StopLoss, 100, false)]
    [InlineData((int)SimulatedOrderSide.Buy, (int)SimulatedOrderAxisKind.TakeProfit, 100, false)]
    [InlineData((int)SimulatedOrderSide.Sell, (int)SimulatedOrderAxisKind.StopLoss, 110, true)]
    [InlineData((int)SimulatedOrderSide.Sell, (int)SimulatedOrderAxisKind.StopLoss, 90, false)]
    [InlineData((int)SimulatedOrderSide.Sell, (int)SimulatedOrderAxisKind.TakeProfit, 90, true)]
    [InlineData((int)SimulatedOrderSide.Sell, (int)SimulatedOrderAxisKind.TakeProfit, 110, false)]
    [InlineData((int)SimulatedOrderSide.Sell, (int)SimulatedOrderAxisKind.StopLoss, 100, false)]
    [InlineData((int)SimulatedOrderSide.Sell, (int)SimulatedOrderAxisKind.TakeProfit, 100, false)]
    public void Sl_And_Tp_Are_Created_Only_On_The_Valid_Side(
        int sideValue,
        int kindValue,
        long price,
        bool expected)
    {
        var side = (SimulatedOrderSide)sideValue;
        var kind = (SimulatedOrderAxisKind)kindValue;
        var overlay = new SimulatedOrderOverlay();
        SimulatedOrder order = overlay.AddMarket(side, 100);

        bool created = overlay.SetAxisPrice(order.Id, kind, price);

        Assert.Equal(expected, created);
        Assert.Equal(expected ? 1 : 0, overlay.Axes.Count);
    }

    [AvaloniaTheory]
    [InlineData((int)SimulatedOrderSide.Buy, 105, 89, (int)SimulatedOrderOutcome.StopLoss)]
    [InlineData((int)SimulatedOrderSide.Buy, 111, 95, (int)SimulatedOrderOutcome.TakeProfit)]
    [InlineData((int)SimulatedOrderSide.Buy, 111, 89, (int)SimulatedOrderOutcome.Invalid)]
    [InlineData((int)SimulatedOrderSide.Sell, 111, 95, (int)SimulatedOrderOutcome.StopLoss)]
    [InlineData((int)SimulatedOrderSide.Sell, 105, 89, (int)SimulatedOrderOutcome.TakeProfit)]
    [InlineData((int)SimulatedOrderSide.Sell, 111, 89, (int)SimulatedOrderOutcome.Invalid)]
    public void Candle_Range_Triggers_Sl_Tp_Or_Invalid(
        int sideValue,
        long high,
        long low,
        int expectedValue)
    {
        var side = (SimulatedOrderSide)sideValue;
        var expected = (SimulatedOrderOutcome)expectedValue;
        var overlay = new SimulatedOrderOverlay();
        SimulatedOrder order = overlay.AddMarket(side, 100);
        long sl = side == SimulatedOrderSide.Buy ? 90 : 110;
        long tp = side == SimulatedOrderSide.Buy ? 110 : 90;
        Assert.True(overlay.SetAxisPrice(order.Id, SimulatedOrderAxisKind.StopLoss, sl));
        Assert.True(overlay.SetAxisPrice(order.Id, SimulatedOrderAxisKind.TakeProfit, tp));

        overlay.EvaluateOrders(open: 100, high, low, close: 101);

        CompletedSimulatedOrder completed = Assert.Single(overlay.History);
        Assert.Equal(expected, completed.Outcome);
        Assert.DoesNotContain(overlay.Orders, active => active.Id == order.Id);
        Assert.DoesNotContain(overlay.Axes, axis => axis.ParentOrderId == order.Id);
        Assert.Equal(typeof(sbyte), Enum.GetUnderlyingType(typeof(SimulatedOrderOutcome)));
    }

    [AvaloniaTheory]
    [InlineData((int)SimulatedOrderSide.Buy, 110, 105, 115)]
    [InlineData((int)SimulatedOrderSide.Sell, 90, 95, 85)]
    public void Pending_Limit_That_Triggers_And_Hits_Sl_And_Tp_Is_Invalid(
        int sideValue,
        long limitPrice,
        long stopLossPrice,
        long takeProfitPrice)
    {
        var overlay = new SimulatedOrderOverlay();
        Assert.True(overlay.TryAddLimit(
            (SimulatedOrderSide)sideValue,
            limitPrice,
            currentPriceFixed: 100,
            out SimulatedOrder? pending));
        Assert.True(overlay.SetAxisPrice(
            pending!.Id,
            SimulatedOrderAxisKind.StopLoss,
            stopLossPrice));
        Assert.True(overlay.SetAxisPrice(
            pending.Id,
            SimulatedOrderAxisKind.TakeProfit,
            takeProfitPrice));

        overlay.EvaluateOrders(open: 100, high: 116, low: 84, close: 101);

        CompletedSimulatedOrder completed = Assert.Single(overlay.History);
        Assert.Equal(SimulatedOrderOutcome.Invalid, completed.Outcome);
        Assert.Empty(overlay.Orders);
        Assert.Empty(overlay.Axes);
    }

    [AvaloniaFact]
    public void Statistics_Count_Resolved_Outcomes_And_Net_Sl_Tp_Value()
    {
        var overlay = new SimulatedOrderOverlay();

        CompleteMarketOrder(overlay, SimulatedOrderOutcome.TakeProfit);
        CompleteMarketOrder(overlay, SimulatedOrderOutcome.StopLoss);
        CompleteMarketOrder(overlay, SimulatedOrderOutcome.Invalid);

        SimulatedOrderStatistics statistics = overlay.Statistics;
        Assert.Equal(1, statistics.StopLossCount);
        Assert.Equal(1, statistics.TakeProfitCount);
        Assert.Equal(1, statistics.InvalidCount);
        Assert.Equal(3, statistics.ResolvedCount);
        Assert.Equal(100.0 / 3.0, statistics.StopLossPercentage, 8);
        Assert.Equal(100.0 / 3.0, statistics.TakeProfitPercentage, 8);
        Assert.Equal(100.0 / 3.0, statistics.InvalidPercentage, 8);
        Assert.Equal(0, statistics.NetStopLossTakeProfitValueFixed);
    }

    [AvaloniaFact]
    public void Reset_Statistics_Keeps_History_And_Counts_Future_Outcomes()
    {
        var overlay = new SimulatedOrderOverlay();
        CompleteMarketOrder(overlay, SimulatedOrderOutcome.TakeProfit);

        overlay.ResetStatistics();

        Assert.Equal(default, overlay.Statistics);
        Assert.Single(overlay.History);

        CompleteMarketOrder(overlay, SimulatedOrderOutcome.StopLoss);
        Assert.Equal(1, overlay.Statistics.StopLossCount);
        Assert.Equal(0, overlay.Statistics.TakeProfitCount);
        Assert.Equal(-10, overlay.Statistics.NetStopLossTakeProfitValueFixed);
        Assert.Equal(2, overlay.History.Count);
    }

    [AvaloniaFact]
    public void Optional_Limits_Only_Trigger_When_Configured_And_Hit()
    {
        var withoutLimitsOverlay = new SimulatedOrderOverlay();
        SimulatedOrder withoutLimits = withoutLimitsOverlay.AddMarket(
            SimulatedOrderSide.Buy,
            100);
        withoutLimitsOverlay.EvaluateOrders(
            open: 100,
            high: 111,
            low: 89,
            close: 101);
        Assert.Contains(
            withoutLimitsOverlay.Orders,
            order => order.Id == withoutLimits.Id);

        var stopLossOverlay = new SimulatedOrderOverlay();
        SimulatedOrder onlyStopLoss = stopLossOverlay.AddMarket(
            SimulatedOrderSide.Buy,
            100);
        Assert.True(stopLossOverlay.SetAxisPrice(
            onlyStopLoss.Id,
            SimulatedOrderAxisKind.StopLoss,
            90));
        stopLossOverlay.EvaluateOrders(
            open: 100,
            high: 111,
            low: 95,
            close: 105);
        Assert.Single(stopLossOverlay.Orders);
        stopLossOverlay.EvaluateOrders(
            open: 105,
            high: 106,
            low: 89,
            close: 91);
        Assert.Equal(
            SimulatedOrderOutcome.StopLoss,
            Assert.Single(stopLossOverlay.History).Outcome);

        var takeProfitOverlay = new SimulatedOrderOverlay();
        SimulatedOrder onlyTakeProfit = takeProfitOverlay.AddMarket(
            SimulatedOrderSide.Buy,
            100);
        Assert.True(takeProfitOverlay.SetAxisPrice(
            onlyTakeProfit.Id,
            SimulatedOrderAxisKind.TakeProfit,
            110));
        takeProfitOverlay.EvaluateOrders(
            open: 100,
            high: 105,
            low: 89,
            close: 95);
        Assert.Single(takeProfitOverlay.Orders);
        takeProfitOverlay.EvaluateOrders(
            open: 95,
            high: 111,
            low: 94,
            close: 109);
        Assert.Equal(
            SimulatedOrderOutcome.TakeProfit,
            Assert.Single(takeProfitOverlay.History).Outcome);
    }

    [AvaloniaFact]
    public void Manual_Close_Records_Pnl_And_Removes_Child_Axes()
    {
        var overlay = new SimulatedOrderOverlay();
        SimulatedOrder order = overlay.AddMarket(SimulatedOrderSide.Buy, 100);
        Assert.True(overlay.SetAxisPrice(
            order.Id,
            SimulatedOrderAxisKind.StopLoss,
            90));

        Assert.True(overlay.CloseOrder(order.Id, currentPriceFixed: 94));

        CompletedSimulatedOrder completed = Assert.Single(overlay.History);
        Assert.Equal(SimulatedOrderOutcome.Cancelled, completed.Outcome);
        Assert.Equal(-6, completed.RealizedPnlFixed);
        Assert.Empty(overlay.Axes);
    }

    private static void CompleteMarketOrder(
        SimulatedOrderOverlay overlay,
        SimulatedOrderOutcome outcome)
    {
        SimulatedOrder order = overlay.AddMarket(SimulatedOrderSide.Buy, 100);
        Assert.True(overlay.SetAxisPrice(
            order.Id,
            SimulatedOrderAxisKind.StopLoss,
            90));
        Assert.True(overlay.SetAxisPrice(
            order.Id,
            SimulatedOrderAxisKind.TakeProfit,
            110));
        (long High, long Low) range = outcome switch
        {
            SimulatedOrderOutcome.TakeProfit => (111, 95),
            SimulatedOrderOutcome.StopLoss => (105, 89),
            SimulatedOrderOutcome.Invalid => (111, 89),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome))
        };

        overlay.EvaluateOrders(100, range.High, range.Low, 100);
    }
}
