using Avalonia;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

public sealed partial class CandleChartControl
{
    private const long NqTickSizeFixed = NqFuturesContract.TickSizeFixed;

    private readonly SimulatedOrderOverlay _simulatedOrders = new();
    private long? _contextMenuPriceFixed;
    private long? _movingLimitOrderId;
    private long? _limitDraftOrderId;
    private int? _limitDraftStopLossTicks;
    private int? _limitDraftTakeProfitTicks;
    private (long OrderId, int ActionIndex)? _draggedOrderAxis;
    private (long ParentOrderId, SimulatedOrderAxisKind Kind)? _movingChildAxis;

    internal event Action<long>? LimitDraftPriceChanged;
    internal event Action<SimulatedOrderAxisKind, int?>?
        LimitDraftExitTicksChanged;
    internal event Action<SimulatedOrderStatistics>?
        SimulatedOrderStatisticsChanged;
    internal SimulatedOrderStatistics SimulatedOrderStatistics =>
        _simulatedOrders.Statistics;

    internal void ResetSimulatedOrderStatistics()
    {
        _simulatedOrders.ResetStatistics();
        SimulatedOrderStatisticsChanged?.Invoke(_simulatedOrders.Statistics);
    }

    internal bool PlaceMarketOrderAtLastDisplayedPrice(
        SimulatedOrderSide side,
        int? stopLossTicks = null,
        int? takeProfitTicks = null,
        long tickSizeFixed = NqTickSizeFixed,
        int quantity = 1)
    {
        int lastDisplayedIndex = GetLastDisplayedCandleIndex();
        if (lastDisplayedIndex < 0)
            return false;

        _simulatedOrders.AddMarket(
            side,
            GetC(lastDisplayedIndex),
            tickSizeFixed,
            stopLossTicks,
            takeProfitTicks,
            quantity);
        InvalidateVisual();
        return true;
    }

    internal bool PlaceLimitOrderAtContextPrice(SimulatedOrderSide side)
    {
        if (_contextMenuPriceFixed is not long priceFixed)
            return false;

        if (!_simulatedOrders.TryAddLimit(
                side,
                priceFixed,
                GetLastDisplayedCloseFixed(),
                out _))
        {
            return false;
        }

        InvalidateVisual();
        return true;
    }

    internal bool BeginOrUpdateLimitDraft(
        SimulatedOrderSide side,
        long priceFixed,
        int quantity = 1)
    {
        if (_limitDraftOrderId is long existingId &&
            _simulatedOrders.UpdateLimitDraft(
                existingId,
                side,
                priceFixed,
                GetLastDisplayedCloseFixed(),
                quantity))
        {
            InvalidateVisual();
            return true;
        }

        SimulatedOrder draft = _simulatedOrders.AddLimitDraft(
            side,
            priceFixed,
            quantity);
        _limitDraftOrderId = draft.Id;
        InvalidateVisual();
        return true;
    }

    internal bool SynchronizeLimitDraftExits(
        int? stopLossTicks,
        int? takeProfitTicks)
    {
        _limitDraftStopLossTicks = stopLossTicks;
        _limitDraftTakeProfitTicks = takeProfitTicks;
        bool synchronized = SynchronizeLimitDraftAxes();
        if (synchronized)
            InvalidateVisual();
        return synchronized;
    }

    internal bool ConfirmLimitDraft(
        SimulatedOrderSide side,
        long priceFixed,
        int? stopLossTicks,
        int? takeProfitTicks,
        int quantity = 1)
    {
        if (_limitDraftOrderId is not long orderId ||
            !_simulatedOrders.UpdateLimitDraft(
                orderId,
                side,
                priceFixed,
                GetLastDisplayedCloseFixed(),
                quantity) ||
            !_simulatedOrders.ConfirmLimitDraft(
                orderId,
                GetLastDisplayedCloseFixed(),
                NqTickSizeFixed,
                stopLossTicks,
                takeProfitTicks))
        {
            return false;
        }

        _limitDraftOrderId = null;
        _limitDraftStopLossTicks = null;
        _limitDraftTakeProfitTicks = null;
        InvalidateVisual();
        return true;
    }

    internal void CancelLimitDraft()
    {
        if (_limitDraftOrderId is not long orderId)
            return;

        _simulatedOrders.CancelLimitDraft(orderId);
        _limitDraftOrderId = null;
        _limitDraftStopLossTicks = null;
        _limitDraftTakeProfitTicks = null;
        _movingLimitOrderId = null;
        InvalidateVisual();
    }

    public void CloseAllSimulatedOrders()
    {
        if (_simulatedOrders.Orders.Count == 0 && _simulatedOrders.Axes.Count == 0)
            return;

        _movingLimitOrderId = null;
        _limitDraftOrderId = null;
        _limitDraftStopLossTicks = null;
        _limitDraftTakeProfitTicks = null;
        _draggedOrderAxis = null;
        _movingChildAxis = null;
        _simulatedOrders.CloseAll(GetLastDisplayedCloseFixed());
        InvalidateVisual();
    }

    private long GetLastDisplayedCloseFixed()
    {
        int index = GetLastDisplayedCandleIndex();
        return index >= 0 ? GetC(index) : 0;
    }

    internal long GetCurrentOrderPriceFixed() => GetLastDisplayedCloseFixed();

    private void EvaluateSimulatedOrdersAfterNext(
        long previousCutoffTimestampNs,
        long currentCutoffTimestampNs)
    {
        if (currentCutoffTimestampNs <= previousCutoffTimestampNs ||
            previousCutoffTimestampNs == long.MaxValue ||
            _simulatedOrders.Orders.Count == 0)
        {
            return;
        }

        SimulatedOrderStatistics before = _simulatedOrders.Statistics;
        int evaluationSeconds = Math.Min(
            _replayStepSeconds,
            GetActiveCandleDurationSeconds());
        _replayTimeline.ForEachAggregate(
            previousCutoffTimestampNs + 1,
            currentCutoffTimestampNs,
            evaluationSeconds,
            candle => _simulatedOrders.EvaluateOrders(
                candle.O,
                candle.H,
                candle.L,
                candle.C));
        SimulatedOrderStatistics after = _simulatedOrders.Statistics;
        if (after != before)
            SimulatedOrderStatisticsChanged?.Invoke(after);
        InvalidateVisual();
    }

    private void CaptureContextMenuPrice(Point point, Rect plot)
    {
        _contextMenuPriceFixed = plot.Contains(point)
            ? PriceAtYToFixed(point.Y, plot)
            : null;
    }

    private long PriceAtYToFixed(double y, Rect plot)
    {
        double visibleSpan = _pricePerPixel * plot.Height;
        double visibleMinimum = _centerPrice - visibleSpan / 2.0;
        double normalized = (plot.Bottom - y) / plot.Height;
        double price = visibleMinimum + normalized * visibleSpan;
        return checked((long)Math.Round(
            price * MarketDataFormat.FixedPointScale,
            MidpointRounding.AwayFromZero));
    }

    private double PriceToYForCurrentView(double price, Rect plot)
    {
        double visibleSpan = _pricePerPixel * plot.Height;
        double visibleMinimum = _centerPrice - visibleSpan / 2.0;
        double normalized = (price - visibleMinimum) / visibleSpan;
        return plot.Bottom - normalized * plot.Height;
    }

    internal IReadOnlyList<SimulatedOrder> Test_SimulatedOrders =>
        _simulatedOrders.Orders;
    internal long? Test_ContextMenuPriceFixed => _contextMenuPriceFixed;
    internal long? Test_MovingLimitOrderId => _movingLimitOrderId;
    internal (long OrderId, int ActionIndex)? Test_DraggedOrderAxis =>
        _draggedOrderAxis;
    internal (long ParentOrderId, SimulatedOrderAxisKind Kind)?
        Test_MovingChildAxis => _movingChildAxis;
    internal IReadOnlyList<SimulatedOrderAxis> Test_SimulatedOrderAxes =>
        _simulatedOrders.Axes;
    internal IReadOnlyList<CompletedSimulatedOrder> Test_CompletedOrders =>
        _simulatedOrders.History;

    internal bool Test_MoveLimitDraftAxis(
        SimulatedOrderAxisKind kind,
        int ticks)
    {
        if (_limitDraftOrderId is not long orderId || ticks <= 0)
            return false;

        SimulatedOrder order = _simulatedOrders.Orders.First(order =>
            order.Id == orderId);
        long direction = (sbyte)order.Side!.Value;
        long priceFixed = kind == SimulatedOrderAxisKind.StopLoss
            ? checked(order.PriceFixed - direction * ticks * NqTickSizeFixed)
            : checked(order.PriceFixed + direction * ticks * NqTickSizeFixed);
        return TrySetLimitDraftAxis(orderId, kind, priceFixed);
    }

    private bool SynchronizeLimitDraftAxes()
    {
        return _limitDraftOrderId is long orderId &&
               _simulatedOrders.SynchronizeLimitDraftAxes(
                   orderId,
                   NqTickSizeFixed,
                   _limitDraftStopLossTicks,
                   _limitDraftTakeProfitTicks);
    }

    private bool TrySetLimitDraftAxis(
        long parentOrderId,
        SimulatedOrderAxisKind kind,
        long requestedPriceFixed)
    {
        if (_limitDraftOrderId != parentOrderId)
            return false;

        SimulatedOrder draft = _simulatedOrders.Orders.First(order =>
            order.Id == parentOrderId);
        long difference = requestedPriceFixed - draft.PriceFixed;
        long expectedDirection = (sbyte)draft.Side!.Value *
                                 (kind == SimulatedOrderAxisKind.TakeProfit ? 1 : -1);
        if (difference == 0 || Math.Sign(difference) != Math.Sign(expectedDirection))
            return false;

        int ticks = checked((int)Math.Max(
            1,
            Math.Round(
                Math.Abs(difference) / (double)NqTickSizeFixed,
                MidpointRounding.AwayFromZero)));
        long snappedPrice = checked(
            draft.PriceFixed + expectedDirection * ticks * NqTickSizeFixed);
        if (!_simulatedOrders.SetAxisPrice(parentOrderId, kind, snappedPrice))
            return false;

        if (kind == SimulatedOrderAxisKind.StopLoss)
            _limitDraftStopLossTicks = ticks;
        else
            _limitDraftTakeProfitTicks = ticks;
        LimitDraftExitTicksChanged?.Invoke(kind, ticks);
        InvalidateVisual();
        return true;
    }

    private void SynchronizeClosedLimitDraftAxes()
    {
        if (_limitDraftOrderId is not long orderId)
            return;

        if (_limitDraftStopLossTicks is not null &&
            !_simulatedOrders.Axes.Any(axis =>
                axis.ParentOrderId == orderId &&
                axis.Kind == SimulatedOrderAxisKind.StopLoss))
        {
            _limitDraftStopLossTicks = null;
            LimitDraftExitTicksChanged?.Invoke(
                SimulatedOrderAxisKind.StopLoss,
                null);
        }

        if (_limitDraftTakeProfitTicks is not null &&
            !_simulatedOrders.Axes.Any(axis =>
                axis.ParentOrderId == orderId &&
                axis.Kind == SimulatedOrderAxisKind.TakeProfit))
        {
            _limitDraftTakeProfitTicks = null;
            LimitDraftExitTicksChanged?.Invoke(
                SimulatedOrderAxisKind.TakeProfit,
                null);
        }
    }

    internal void Test_SetContextMenuPrice(long priceFixed)
        => _contextMenuPriceFixed = priceFixed;

    internal Point Test_GetOrderCloseTargetCenter(long orderId)
    {
        Rect plot = Test_GetPlotRect();
        return _simulatedOrders.GetCloseTargetCenter(
            orderId,
            plot,
            price => PriceToYForCurrentView(price, plot));
    }

    internal Point Test_GetOrderNameTargetCenter(long orderId)
    {
        Rect plot = Test_GetPlotRect();
        return _simulatedOrders.GetNameTargetCenter(
            orderId,
            plot,
            price => PriceToYForCurrentView(price, plot));
    }

    internal Point Test_GetOrderActionTargetCenter(long orderId, int actionIndex)
    {
        Rect plot = Test_GetPlotRect();
        return _simulatedOrders.GetActionTargetCenter(
            orderId,
            actionIndex,
            plot,
            price => PriceToYForCurrentView(price, plot));
    }

    internal long Test_PriceAtYFixed(double y)
        => PriceAtYToFixed(y, Test_GetPlotRect());

    internal bool Test_SetOrderAxis(
        long parentOrderId,
        SimulatedOrderAxisKind kind,
        long priceFixed) =>
        _simulatedOrders.SetAxisPrice(parentOrderId, kind, priceFixed);

    internal Point Test_GetAxisNameTargetCenter(
        long parentOrderId,
        SimulatedOrderAxisKind kind)
    {
        Rect plot = Test_GetPlotRect();
        return _simulatedOrders.GetAxisNameTargetCenter(
            parentOrderId,
            kind,
            plot,
            price => PriceToYForCurrentView(price, plot));
    }

    internal Point Test_GetAxisCloseTargetCenter(
        long parentOrderId,
        SimulatedOrderAxisKind kind)
    {
        Rect plot = Test_GetPlotRect();
        return _simulatedOrders.GetAxisCloseTargetCenter(
            parentOrderId,
            kind,
            plot,
            price => PriceToYForCurrentView(price, plot));
    }
}
