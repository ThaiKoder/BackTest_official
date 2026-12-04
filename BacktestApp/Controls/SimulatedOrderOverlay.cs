using Avalonia;
using Avalonia.Media;
using LucideAvalonia;
using LucideAvalonia.Enum;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

internal enum SimulatedOrderKind
{
    Market,
    Limit
}

internal enum SimulatedOrderSide : sbyte
{
    Sell = -1,
    Buy = 1
}

internal enum SimulatedOrderValueState : sbyte
{
    Negative = -1,
    Neutral = 0,
    Positive = 1
}

internal enum SimulatedOrderStatus : sbyte
{
    Draft = -1,
    Pending = 0,
    Active = 1
}

internal enum SimulatedOrderTriggerDirection : sbyte
{
    Below = -1,
    Above = 1
}

internal enum SimulatedOrderOutcome : sbyte
{
    Invalid = -1,
    StopLoss = 0,
    TakeProfit = 1,
    Cancelled = 2
}

internal sealed record SimulatedOrder(
    long Id,
    SimulatedOrderKind Kind,
    SimulatedOrderSide? Side,
    long PriceFixed,
    string Label,
    SimulatedOrderStatus Status,
    SimulatedOrderTriggerDirection? TriggerDirection,
    SimulatedOrderValueState ValueState,
    long UnrealizedPnlFixed)
{
    public int Quantity { get; init; } = 1;

    public bool CanMove =>
        Kind == SimulatedOrderKind.Limit && Status != SimulatedOrderStatus.Active;
}

internal sealed record CompletedSimulatedOrder(
    long OrderId,
    SimulatedOrderKind Kind,
    SimulatedOrderSide Side,
    SimulatedOrderOutcome Outcome,
    long EntryPriceFixed,
    long ExitPriceFixed,
    long RealizedPnlFixed);

internal readonly record struct SimulatedOrderStatistics(
    int StopLossCount,
    int TakeProfitCount,
    int InvalidCount,
    long NetStopLossTakeProfitValueFixed)
{
    public int ResolvedCount => StopLossCount + TakeProfitCount + InvalidCount;
    public double StopLossPercentage => GetPercentage(StopLossCount);
    public double TakeProfitPercentage => GetPercentage(TakeProfitCount);
    public double InvalidPercentage => GetPercentage(InvalidCount);

    private double GetPercentage(int count) =>
        ResolvedCount == 0 ? 0 : count * 100.0 / ResolvedCount;
}

internal enum SimulatedOrderAxisKind
{
    StopLoss,
    TakeProfit
}

internal sealed record SimulatedOrderAxis(
    long ParentOrderId,
    SimulatedOrderAxisKind Kind,
    long PriceFixed);

/// <summary>
/// Owns the lightweight visual state, rendering and hit targets of simulated
/// orders. Prices remain fixed-point integers and no market data is recalculated.
/// </summary>
internal sealed class SimulatedOrderOverlay
{
    private const double OrderLabelHeight = 22;
    private const double OrderNameWidth = 116;
    private const double AxisNameWidth = 120;
    private const double ButtonWidth = 22;
    private const double ElementSpacing = 3;
    private const double CloseIconHalfSize = 5;

    private static readonly IBrush AccentBrush =
        new SolidColorBrush(ChartPalette.Accent);
    private static readonly Pen OrderPen = new(AccentBrush, 2);
    private static readonly Pen YellowAxisPen = new(
        new SolidColorBrush(ChartPalette.SimulatedOrderYellow),
        2);
    private static readonly Pen GreenAxisPen = new(
        new SolidColorBrush(ChartPalette.SimulatedOrderGreen),
        2);
    private static readonly LucideIconNames[] ActionIconNames =
        [LucideIconNames.Shield, LucideIconNames.Target];
    private static readonly Color[] ActionColors =
        [ChartPalette.SimulatedOrderYellow, ChartPalette.SimulatedOrderGreen];

    private readonly List<SimulatedOrder> _orders = new();
    private readonly List<SimulatedOrderAxis> _axes = new(2);
    private readonly List<CompletedSimulatedOrder> _history = new();
    private readonly IImage?[] _iconImages = new IImage?[5];
    private readonly Pen?[] _closeIconPens = new Pen?[5];
    private long _nextId = 1;
    private int _stopLossCount;
    private int _takeProfitCount;
    private int _invalidCount;
    private long _netStopLossTakeProfitValueFixed;

    public IReadOnlyList<SimulatedOrder> Orders => _orders;
    public IReadOnlyList<SimulatedOrderAxis> Axes => _axes;
    public IReadOnlyList<CompletedSimulatedOrder> History => _history;
    public SimulatedOrderStatistics Statistics => new(
        _stopLossCount,
        _takeProfitCount,
        _invalidCount,
        _netStopLossTakeProfitValueFixed);

    public void ResetStatistics()
    {
        _stopLossCount = 0;
        _takeProfitCount = 0;
        _invalidCount = 0;
        _netStopLossTakeProfitValueFixed = 0;
    }
    internal static double LineThickness => OrderPen.Thickness;
    internal static Color LineColor => ChartPalette.Accent;
    internal static bool IsLineSolid => OrderPen.DashStyle is null;
    internal static LucideIconNames CloseIconName => LucideIconNames.X;
    internal static double CloseIconStrokeThickness => 3;
    internal static Color CloseIconColor => ChartAxisLabelRenderer.Shared
        .GetStyle(ChartAxisLabelVariant.Accent).Foreground;
    internal static IReadOnlyList<LucideIconNames> ReservedActionIconNames =>
        ActionIconNames;
    internal static IReadOnlyList<Color> ReservedActionColors => ActionColors;

    public SimulatedOrder AddMarket(
        SimulatedOrderSide side,
        long priceFixed,
        int quantity = 1)
        => Add(
            SimulatedOrderKind.Market,
            side,
            priceFixed,
            SimulatedOrderStatus.Active,
            triggerDirection: null,
            quantity);

    public SimulatedOrder AddMarket(
        SimulatedOrderSide side,
        long priceFixed,
        long tickSizeFixed,
        int? stopLossTicks,
        int? takeProfitTicks,
        int quantity = 1)
    {
        ValidateExitConfiguration(
            tickSizeFixed,
            stopLossTicks,
            takeProfitTicks);
        SimulatedOrder order = AddMarket(side, priceFixed, quantity);
        AddExitAxes(order, tickSizeFixed, stopLossTicks, takeProfitTicks);
        return order;
    }

    public SimulatedOrder AddLimitDraft(
        SimulatedOrderSide side,
        long priceFixed,
        int quantity = 1)
    {
        SimulatedOrder draft = Add(
            SimulatedOrderKind.Limit,
            side,
            priceFixed,
            SimulatedOrderStatus.Draft,
            triggerDirection: null,
            quantity);
        int index = _orders.Count - 1;
        draft = draft with { Label = $"{side.ToString().ToUpperInvariant()} LIMIT DRAFT" };
        _orders[index] = draft;
        return draft;
    }

    public bool UpdateLimitDraft(
        long orderId,
        SimulatedOrderSide side,
        long priceFixed,
        long currentPriceFixed,
        int quantity = 1)
    {
        if (quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantity));

        int index = _orders.FindIndex(order =>
            order.Id == orderId && order.Status == SimulatedOrderStatus.Draft);
        if (index < 0)
            return false;

        SimulatedOrderTriggerDirection? direction =
            TryGetTriggerDirection(priceFixed, currentPriceFixed, out var trigger)
                ? trigger
                : null;
        _orders[index] = _orders[index] with
        {
            Side = side,
            PriceFixed = priceFixed,
            Quantity = quantity,
            Label = $"{side.ToString().ToUpperInvariant()} LIMIT DRAFT",
            TriggerDirection = direction
        };
        return true;
    }

    public bool ConfirmLimitDraft(
        long orderId,
        long currentPriceFixed,
        long tickSizeFixed,
        int? stopLossTicks,
        int? takeProfitTicks)
    {
        int index = _orders.FindIndex(order =>
            order.Id == orderId && order.Status == SimulatedOrderStatus.Draft);
        if (index < 0 || _orders[index].Side is not SimulatedOrderSide side)
            return false;

        SimulatedOrder order = _orders[index];
        bool hasTrigger = TryGetTriggerDirection(
            order.PriceFixed,
            currentPriceFixed,
            out SimulatedOrderTriggerDirection trigger);
        SimulatedOrder confirmed = order with
        {
            Label = $"{side.ToString().ToUpperInvariant()} LIMIT #{order.Id}",
            Status = hasTrigger
                ? SimulatedOrderStatus.Pending
                : SimulatedOrderStatus.Active,
            TriggerDirection = hasTrigger ? trigger : null
        };

        AddExitAxes(confirmed, tickSizeFixed, stopLossTicks, takeProfitTicks);
        _orders[index] = confirmed;
        return true;
    }

    public bool CancelLimitDraft(long orderId)
    {
        int index = _orders.FindIndex(order =>
            order.Id == orderId && order.Status == SimulatedOrderStatus.Draft);
        if (index < 0)
            return false;

        _orders.RemoveAt(index);
        _axes.RemoveAll(axis => axis.ParentOrderId == orderId);
        return true;
    }

    public bool SynchronizeLimitDraftAxes(
        long orderId,
        long tickSizeFixed,
        int? stopLossTicks,
        int? takeProfitTicks)
    {
        SimulatedOrder? draft = _orders.Find(order =>
            order.Id == orderId && order.Status == SimulatedOrderStatus.Draft);
        if (draft is null)
            return false;

        AddExitAxes(draft, tickSizeFixed, stopLossTicks, takeProfitTicks);
        return true;
    }

    public bool TryAddLimit(
        SimulatedOrderSide side,
        long limitPriceFixed,
        long currentPriceFixed,
        out SimulatedOrder? order,
        int quantity = 1)
    {
        if (!TryGetTriggerDirection(
                limitPriceFixed,
                currentPriceFixed,
                out SimulatedOrderTriggerDirection triggerDirection))
        {
            order = null;
            return false;
        }

        order = Add(
            SimulatedOrderKind.Limit,
            side,
            limitPriceFixed,
            SimulatedOrderStatus.Pending,
            triggerDirection,
            quantity);
        return true;
    }

    private SimulatedOrder Add(
        SimulatedOrderKind kind,
        SimulatedOrderSide? side,
        long priceFixed,
        SimulatedOrderStatus status,
        SimulatedOrderTriggerDirection? triggerDirection,
        int quantity)
    {
        if (quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantity));

        long id = _nextId++;
        string prefix = side is null
            ? kind.ToString().ToUpperInvariant()
            : $"{side.Value.ToString().ToUpperInvariant()} {kind.ToString().ToUpperInvariant()}";
        var order = new SimulatedOrder(
            id,
            kind,
            side,
            priceFixed,
            $"{prefix} #{id}",
            status,
            triggerDirection,
            SimulatedOrderValueState.Neutral,
            0)
        {
            Quantity = quantity
        };
        _orders.Add(order);
        return order;
    }

    public bool Move(long orderId, long priceFixed, long currentPriceFixed)
    {
        int index = _orders.FindIndex(order => order.Id == orderId);
        if (index < 0 || !_orders[index].CanMove)
            return false;

        bool hasTrigger = TryGetTriggerDirection(
            priceFixed,
            currentPriceFixed,
            out SimulatedOrderTriggerDirection triggerDirection);
        if (!hasTrigger && _orders[index].Status != SimulatedOrderStatus.Draft)
            return false;

        SimulatedOrder moved = _orders[index] with
        {
            PriceFixed = priceFixed,
            TriggerDirection = hasTrigger ? triggerDirection : null
        };
        if (moved.Status != SimulatedOrderStatus.Draft &&
            _axes.Any(axis =>
                axis.ParentOrderId == orderId &&
                !IsValidAxisPrice(moved, axis.Kind, axis.PriceFixed)))
        {
            return false;
        }

        _orders[index] = moved;
        return true;
    }

    public bool SetAxisPrice(
        long parentOrderId,
        SimulatedOrderAxisKind kind,
        long priceFixed)
    {
        SimulatedOrder? parent = _orders.Find(order => order.Id == parentOrderId);
        if (parent is null)
            throw new ArgumentOutOfRangeException(nameof(parentOrderId));
        if (!IsValidAxisPrice(parent, kind, priceFixed))
            return false;

        int index = _axes.FindIndex(axis =>
            axis.ParentOrderId == parentOrderId && axis.Kind == kind);
        var axis = new SimulatedOrderAxis(parentOrderId, kind, priceFixed);
        if (index >= 0)
            _axes[index] = axis;
        else
            _axes.Add(axis);
        return true;
    }

    public bool MoveAxis(
        long parentOrderId,
        SimulatedOrderAxisKind kind,
        long priceFixed)
    {
        int index = _axes.FindIndex(axis =>
            axis.ParentOrderId == parentOrderId && axis.Kind == kind);
        SimulatedOrder? parent = _orders.Find(order => order.Id == parentOrderId);
        if (index < 0 || parent is null ||
            !IsValidAxisPrice(parent, kind, priceFixed))
            return false;

        _axes[index] = _axes[index] with { PriceFixed = priceFixed };
        return true;
    }

    public bool CloseAxis(long parentOrderId, SimulatedOrderAxisKind kind)
    {
        int index = _axes.FindIndex(axis =>
            axis.ParentOrderId == parentOrderId && axis.Kind == kind);
        if (index < 0)
            return false;

        _axes.RemoveAt(index);
        return true;
    }

    public void EvaluateOrders(long open, long high, long low, long close)
    {
        _ = open;
        for (int index = _orders.Count - 1; index >= 0; index--)
        {
            SimulatedOrder order = _orders[index];
            if (order.Side is null)
                continue;

            if (order.Status == SimulatedOrderStatus.Draft)
                continue;

            if (order.Kind == SimulatedOrderKind.Limit &&
                order.Status == SimulatedOrderStatus.Pending)
            {
                bool crossed = order.TriggerDirection switch
                {
                    SimulatedOrderTriggerDirection.Above =>
                        high >= order.PriceFixed,
                    SimulatedOrderTriggerDirection.Below =>
                        low <= order.PriceFixed,
                    _ => false
                };
                if (crossed)
                {
                    (SimulatedOrderAxis? pendingSl,
                        SimulatedOrderAxis? pendingTp,
                        bool pendingSlHit,
                        bool pendingTpHit) = GetExitHits(order, high, low);
                    if (pendingSlHit && pendingTpHit)
                    {
                        RecordCompletion(
                            order,
                            SimulatedOrderOutcome.Invalid,
                            close);
                        _orders.RemoveAt(index);
                        _axes.RemoveAll(axis => axis.ParentOrderId == order.Id);
                        continue;
                    }

                    _ = pendingSl;
                    _ = pendingTp;
                    _orders[index] = order with { Status = SimulatedOrderStatus.Active };
                }

                continue;
            }

            long pnl = GetPnl(order.Side.Value, order.PriceFixed, close);
            _orders[index] = order with
            {
                UnrealizedPnlFixed = pnl,
                ValueState = pnl switch
                {
                    > 0 => SimulatedOrderValueState.Positive,
                    < 0 => SimulatedOrderValueState.Negative,
                    _ => SimulatedOrderValueState.Neutral
                }
            };

            (SimulatedOrderAxis? sl,
                SimulatedOrderAxis? tp,
                bool slHit,
                bool tpHit) = GetExitHits(order, high, low);
            if (!slHit && !tpHit)
                continue;

            SimulatedOrderOutcome outcome;
            long exitPrice;
            if (slHit && tpHit)
            {
                outcome = SimulatedOrderOutcome.Invalid;
                exitPrice = close;
            }
            else if (slHit)
            {
                outcome = SimulatedOrderOutcome.StopLoss;
                exitPrice = sl!.PriceFixed;
            }
            else
            {
                outcome = SimulatedOrderOutcome.TakeProfit;
                exitPrice = tp!.PriceFixed;
            }

            RecordCompletion(order, outcome, exitPrice);
            _orders.RemoveAt(index);
            _axes.RemoveAll(axis => axis.ParentOrderId == order.Id);
        }
    }

    public bool CloseOrder(long orderId, long currentPriceFixed)
    {
        int index = _orders.FindIndex(order => order.Id == orderId);
        if (index < 0)
            return false;

        SimulatedOrder order = _orders[index];
        if (order.Status == SimulatedOrderStatus.Active && order.Side is not null)
        {
            RecordCompletion(
                order,
                SimulatedOrderOutcome.Cancelled,
                currentPriceFixed);
        }
        _orders.RemoveAt(index);
        _axes.RemoveAll(axis => axis.ParentOrderId == orderId);
        return true;
    }

    public void CloseAll(long currentPriceFixed)
    {
        for (int index = 0; index < _orders.Count; index++)
        {
            SimulatedOrder order = _orders[index];
            if (order.Status == SimulatedOrderStatus.Active && order.Side is not null)
            {
                RecordCompletion(
                    order,
                    SimulatedOrderOutcome.Cancelled,
                    currentPriceFixed);
            }
        }
        _orders.Clear();
        _axes.Clear();
    }

    private static bool IsValidAxisPrice(
        SimulatedOrder order,
        SimulatedOrderAxisKind kind,
        long priceFixed)
    {
        if (order.Side is null)
            return true;

        return (order.Side.Value, kind) switch
        {
            (SimulatedOrderSide.Buy, SimulatedOrderAxisKind.StopLoss) =>
                priceFixed < order.PriceFixed,
            (SimulatedOrderSide.Buy, SimulatedOrderAxisKind.TakeProfit) =>
                priceFixed > order.PriceFixed,
            (SimulatedOrderSide.Sell, SimulatedOrderAxisKind.StopLoss) =>
                priceFixed > order.PriceFixed,
            (SimulatedOrderSide.Sell, SimulatedOrderAxisKind.TakeProfit) =>
                priceFixed < order.PriceFixed,
            _ => false
        };
    }

    private void AddExitAxes(
        SimulatedOrder order,
        long tickSizeFixed,
        int? stopLossTicks,
        int? takeProfitTicks)
    {
        if (order.Side is not SimulatedOrderSide side)
            throw new InvalidOperationException("Exit axes require a directional order.");
        ValidateExitConfiguration(
            tickSizeFixed,
            stopLossTicks,
            takeProfitTicks);

        long direction = (sbyte)side;
        long? stopLossPrice = stopLossTicks is int slTicks
            ? checked(order.PriceFixed - direction * slTicks * tickSizeFixed)
            : null;
        long? takeProfitPrice = takeProfitTicks is int tpTicks
            ? checked(order.PriceFixed + direction * tpTicks * tickSizeFixed)
            : null;

        SynchronizeAxis(
            order.Id,
            SimulatedOrderAxisKind.StopLoss,
            stopLossPrice);
        SynchronizeAxis(
            order.Id,
            SimulatedOrderAxisKind.TakeProfit,
            takeProfitPrice);
    }

    private void SynchronizeAxis(
        long parentOrderId,
        SimulatedOrderAxisKind kind,
        long? priceFixed)
    {
        int index = _axes.FindIndex(axis =>
            axis.ParentOrderId == parentOrderId && axis.Kind == kind);
        if (priceFixed is not long price)
        {
            if (index >= 0)
                _axes.RemoveAt(index);
            return;
        }

        var axis = new SimulatedOrderAxis(parentOrderId, kind, price);
        if (index >= 0)
            _axes[index] = axis;
        else
            _axes.Add(axis);
    }

    private static void ValidateExitConfiguration(
        long tickSizeFixed,
        int? stopLossTicks,
        int? takeProfitTicks)
    {
        if (tickSizeFixed <= 0)
            throw new ArgumentOutOfRangeException(nameof(tickSizeFixed));
        if (stopLossTicks is <= 0)
            throw new ArgumentOutOfRangeException(nameof(stopLossTicks));
        if (takeProfitTicks is <= 0)
            throw new ArgumentOutOfRangeException(nameof(takeProfitTicks));
    }

    private void RecordCompletion(
        SimulatedOrder order,
        SimulatedOrderOutcome outcome,
        long exitPriceFixed)
    {
        SimulatedOrderSide side = order.Side ??
            throw new InvalidOperationException("Only directional orders can complete.");
        var completed = new CompletedSimulatedOrder(
            order.Id,
            order.Kind,
            side,
            outcome,
            order.PriceFixed,
            exitPriceFixed,
            GetPnl(side, order.PriceFixed, exitPriceFixed));
        _history.Add(completed);
        switch (outcome)
        {
            case SimulatedOrderOutcome.StopLoss:
                _stopLossCount++;
                _netStopLossTakeProfitValueFixed = checked(
                    _netStopLossTakeProfitValueFixed + completed.RealizedPnlFixed);
                break;
            case SimulatedOrderOutcome.TakeProfit:
                _takeProfitCount++;
                _netStopLossTakeProfitValueFixed = checked(
                    _netStopLossTakeProfitValueFixed + completed.RealizedPnlFixed);
                break;
            case SimulatedOrderOutcome.Invalid:
                _invalidCount++;
                break;
        }
    }

    private (SimulatedOrderAxis? StopLoss,
        SimulatedOrderAxis? TakeProfit,
        bool StopLossHit,
        bool TakeProfitHit) GetExitHits(
        SimulatedOrder order,
        long high,
        long low)
    {
        SimulatedOrderAxis? sl = _axes.Find(axis =>
            axis.ParentOrderId == order.Id &&
            axis.Kind == SimulatedOrderAxisKind.StopLoss);
        SimulatedOrderAxis? tp = _axes.Find(axis =>
            axis.ParentOrderId == order.Id &&
            axis.Kind == SimulatedOrderAxisKind.TakeProfit);
        bool slHit = sl is not null && (order.Side == SimulatedOrderSide.Buy
            ? low <= sl.PriceFixed
            : high >= sl.PriceFixed);
        bool tpHit = tp is not null && (order.Side == SimulatedOrderSide.Buy
            ? high >= tp.PriceFixed
            : low <= tp.PriceFixed);
        return (sl, tp, slHit, tpHit);
    }

    private static bool TryGetTriggerDirection(
        long limitPriceFixed,
        long currentPriceFixed,
        out SimulatedOrderTriggerDirection direction)
    {
        if (limitPriceFixed == currentPriceFixed)
        {
            direction = default;
            return false;
        }

        direction = limitPriceFixed > currentPriceFixed
            ? SimulatedOrderTriggerDirection.Above
            : SimulatedOrderTriggerDirection.Below;
        return true;
    }

    private static long GetPnl(
        SimulatedOrderSide side,
        long entryPriceFixed,
        long exitPriceFixed) =>
        side == SimulatedOrderSide.Buy
            ? checked(exitPriceFixed - entryPriceFixed)
            : checked(entryPriceFixed - exitPriceFixed);

    public bool TryCloseAt(
        Point point,
        Rect plot,
        Func<double, double> priceToY,
        long currentPriceFixed)
    {
        for (int index = _orders.Count - 1; index >= 0; index--)
        {
            SimulatedOrder order = _orders[index];
            Rect? bounds = GetOrderBounds(order, plot, priceToY);
            if (bounds is not null && GetCloseBounds(bounds.Value).Contains(point))
                return CloseOrder(order.Id, currentPriceFixed);
        }

        for (int index = _axes.Count - 1; index >= 0; index--)
        {
            SimulatedOrderAxis axis = _axes[index];
            Rect? bounds = GetAxisBounds(axis, plot, priceToY);
            if (bounds is not null &&
                GetAxisCloseBounds(bounds.Value).Contains(point))
            {
                return CloseAxis(axis.ParentOrderId, axis.Kind);
            }
        }

        return false;
    }

    public bool TryBeginMove(
        Point point,
        Rect plot,
        Func<double, double> priceToY,
        out long orderId)
    {
        for (int index = _orders.Count - 1; index >= 0; index--)
        {
            SimulatedOrder order = _orders[index];
            Rect? bounds = GetOrderBounds(order, plot, priceToY);
            if (bounds is null || !GetNameBounds(bounds.Value).Contains(point))
                continue;

            if (order.CanMove)
            {
                orderId = order.Id;
                return true;
            }

            orderId = 0;
            return false;
        }

        orderId = 0;
        return false;
    }

    public bool TryBeginAxisMove(
        Point point,
        Rect plot,
        Func<double, double> priceToY,
        out long parentOrderId,
        out SimulatedOrderAxisKind kind)
    {
        for (int index = _axes.Count - 1; index >= 0; index--)
        {
            SimulatedOrderAxis axis = _axes[index];
            Rect? bounds = GetAxisBounds(axis, plot, priceToY);
            if (bounds is null || !GetAxisNameBounds(bounds.Value).Contains(point))
                continue;

            parentOrderId = axis.ParentOrderId;
            kind = axis.Kind;
            return true;
        }

        parentOrderId = 0;
        kind = default;
        return false;
    }

    public bool TryBeginAxisDrag(
        Point point,
        Rect plot,
        Func<double, double> priceToY,
        out long orderId,
        out int actionIndex)
    {
        for (int orderIndex = _orders.Count - 1; orderIndex >= 0; orderIndex--)
        {
            SimulatedOrder order = _orders[orderIndex];
            Rect? bounds = GetOrderBounds(order, plot, priceToY);
            if (bounds is null)
                continue;

            for (int index = 0; index < ActionIconNames.Length; index++)
            {
                if (!GetActionBounds(bounds.Value, index).Contains(point))
                    continue;

                orderId = order.Id;
                actionIndex = index;
                return true;
            }
        }

        orderId = 0;
        actionIndex = -1;
        return false;
    }

    public void Render(
        DrawingContext context,
        Rect plot,
        Func<double, double> priceToY,
        Func<double, string> formatPrice)
    {
        for (int index = 0; index < _axes.Count; index++)
        {
            DrawAxis(context, plot, priceToY, formatPrice, _axes[index]);
        }

        for (int index = 0; index < _orders.Count; index++)
        {
            SimulatedOrder order = _orders[index];
            double price = order.PriceFixed / (double)MarketDataFormat.FixedPointScale;
            double y = priceToY(price);
            if (y >= plot.Top && y <= plot.Bottom)
            {
                context.DrawLine(
                    OrderPen,
                    new Point(plot.Left, y),
                    new Point(plot.Right, y));
                DrawPriceLabel(
                    context,
                    plot,
                    y,
                    formatPrice(price),
                    ChartAxisLabelVariant.Accent);
            }

            DrawOrderLabel(context, plot, ClampLabelY(plot, y), order);
        }
    }

    private void DrawAxis(
        DrawingContext context,
        Rect plot,
        Func<double, double> priceToY,
        Func<double, string> formatPrice,
        SimulatedOrderAxis axis)
    {
        double price = axis.PriceFixed / (double)MarketDataFormat.FixedPointScale;
        double y = priceToY(price);
        bool warning = axis.Kind == SimulatedOrderAxisKind.StopLoss;
        if (y >= plot.Top && y <= plot.Bottom)
        {
            context.DrawLine(
                warning ? YellowAxisPen : GreenAxisPen,
                new Point(plot.Left, y),
                new Point(plot.Right, y));
            DrawPriceLabel(
                context,
                plot,
                y,
                formatPrice(price),
                warning
                    ? ChartAxisLabelVariant.Warning
                    : ChartAxisLabelVariant.Positive);
        }

        DrawAxisLabel(
            context,
            plot,
            ClampLabelY(plot, y),
            axis,
            warning
                ? ChartAxisLabelVariant.Warning
                : ChartAxisLabelVariant.Positive);
    }

    private void DrawAxisLabel(
        DrawingContext context,
        Rect plot,
        double y,
        SimulatedOrderAxis axis,
        ChartAxisLabelVariant variant)
    {
        Rect bounds = CreateAxisBounds(plot, y);
        Rect nameBounds = GetAxisNameBounds(bounds);
        ChartAxisLabelRenderer renderer = ChartAxisLabelRenderer.Shared;
        renderer.Draw(
            context,
            GetAxisLabel(axis.ParentOrderId, axis.Kind),
            nameBounds,
            variant);

        Rect closeBounds = GetAxisCloseBounds(bounds);
        renderer.DrawSurface(context, closeBounds, variant);
        DrawCloseIcon(context, closeBounds, variant);
    }

    internal Point GetCloseTargetCenter(
        long orderId,
        Rect plot,
        Func<double, double> priceToY)
    {
        SimulatedOrder order = _orders.Single(order => order.Id == orderId);
        Rect bounds = GetOrderBounds(order, plot, priceToY) ??
            throw new InvalidOperationException("Order is outside the visible plot.");
        return GetCloseBounds(bounds).Center;
    }

    internal Point GetNameTargetCenter(
        long orderId,
        Rect plot,
        Func<double, double> priceToY)
    {
        SimulatedOrder order = _orders.Single(order => order.Id == orderId);
        Rect bounds = GetOrderBounds(order, plot, priceToY) ??
            throw new InvalidOperationException("Order is outside the visible plot.");
        return GetNameBounds(bounds).Center;
    }

    internal Point GetActionTargetCenter(
        long orderId,
        int actionIndex,
        Rect plot,
        Func<double, double> priceToY)
    {
        if ((uint)actionIndex >= ActionIconNames.Length)
            throw new ArgumentOutOfRangeException(nameof(actionIndex));

        SimulatedOrder order = _orders.Single(order => order.Id == orderId);
        Rect bounds = GetOrderBounds(order, plot, priceToY) ??
            throw new InvalidOperationException("Order is outside the visible plot.");
        return GetActionBounds(bounds, actionIndex).Center;
    }

    internal Point GetAxisNameTargetCenter(
        long parentOrderId,
        SimulatedOrderAxisKind kind,
        Rect plot,
        Func<double, double> priceToY)
    {
        SimulatedOrderAxis axis = _axes.Single(axis =>
            axis.ParentOrderId == parentOrderId && axis.Kind == kind);
        Rect bounds = GetAxisBounds(axis, plot, priceToY) ??
            throw new InvalidOperationException("Axis is outside the visible plot.");
        return GetAxisNameBounds(bounds).Center;
    }

    internal string GetAxisLabel(
        long parentOrderId,
        SimulatedOrderAxisKind kind)
    {
        SimulatedOrder order = _orders.Single(order =>
            order.Id == parentOrderId);
        SimulatedOrderAxis axis = _axes.Single(axis =>
            axis.ParentOrderId == parentOrderId && axis.Kind == kind);
        SimulatedOrderSide side = order.Side ??
            throw new InvalidOperationException(
                "Potential PnL requires a directional order.");
        decimal potentialPnl = NqFuturesContract.CalculatePnlUsd(
            side,
            order.PriceFixed,
            axis.PriceFixed,
            order.Quantity);
        string prefix = kind == SimulatedOrderAxisKind.StopLoss ? "SL" : "TP";
        return $"{prefix} {NqFuturesContract.FormatSignedPnlUsd(potentialPnl)}";
    }

    internal Point GetAxisCloseTargetCenter(
        long parentOrderId,
        SimulatedOrderAxisKind kind,
        Rect plot,
        Func<double, double> priceToY)
    {
        SimulatedOrderAxis axis = _axes.Single(axis =>
            axis.ParentOrderId == parentOrderId && axis.Kind == kind);
        Rect bounds = GetAxisBounds(axis, plot, priceToY) ??
            throw new InvalidOperationException("Axis is outside the visible plot.");
        return GetAxisCloseBounds(bounds).Center;
    }

    private static void DrawPriceLabel(
        DrawingContext context,
        Rect plot,
        double y,
        string priceLabel,
        ChartAxisLabelVariant variant)
    {
        ChartAxisLabelRenderer renderer = ChartAxisLabelRenderer.Shared;
        renderer.DrawMeasured(
            context,
            priceLabel,
            variant,
            size => new Rect(
                0,
                y - size.Height / 2,
                plot.Left - 2,
                size.Height));
    }

    private void DrawOrderLabel(
        DrawingContext context,
        Rect plot,
        double y,
        SimulatedOrder order)
    {
        Rect bounds = CreateOrderBounds(plot, y);
        ChartAxisLabelRenderer renderer = ChartAxisLabelRenderer.Shared;
        Rect nameBounds = GetNameBounds(bounds);
        renderer.Draw(
            context,
            order.Label,
            nameBounds,
            ChartAxisLabelVariant.Accent);

        for (int index = 0; index < ActionIconNames.Length; index++)
        {
            Rect actionBounds = GetActionBounds(bounds, index);
            ChartAxisLabelVariant variant = index == 0
                ? ChartAxisLabelVariant.Warning
                : ChartAxisLabelVariant.Positive;
            renderer.DrawSurface(context, actionBounds, variant);
            DrawIcon(
                context,
                ActionIconNames[index],
                index + 1,
                actionBounds,
                variant);
        }

        Rect closeBounds = GetCloseBounds(bounds);
        renderer.DrawSurface(context, closeBounds, ChartAxisLabelVariant.Accent);
        DrawCloseIcon(
            context,
            closeBounds,
            ChartAxisLabelVariant.Accent);
    }

    private static Rect? GetOrderBounds(
        SimulatedOrder order,
        Rect plot,
        Func<double, double> priceToY)
    {
        double price = order.PriceFixed / (double)MarketDataFormat.FixedPointScale;
        double y = priceToY(price);
        return CreateOrderBounds(plot, ClampLabelY(plot, y));
    }

    private static Rect? GetAxisBounds(
        SimulatedOrderAxis axis,
        Rect plot,
        Func<double, double> priceToY)
    {
        double price = axis.PriceFixed / (double)MarketDataFormat.FixedPointScale;
        double y = priceToY(price);
        return CreateAxisBounds(plot, ClampLabelY(plot, y));
    }

    private static double ClampLabelY(Rect plot, double y) =>
        Math.Clamp(
            y,
            plot.Top + OrderLabelHeight / 2,
            plot.Bottom - OrderLabelHeight / 2);

    private static Rect CreateOrderBounds(Rect plot, double y)
    {
        double totalWidth = OrderNameWidth +
                            (ButtonWidth + ElementSpacing) * 3;
        double left = plot.Left + 12;
        return new Rect(
            left,
            y - OrderLabelHeight / 2,
            totalWidth,
            OrderLabelHeight);
    }

    private static Rect CreateAxisBounds(Rect plot, double y)
    {
        double totalWidth = AxisNameWidth + ElementSpacing + ButtonWidth;
        return new Rect(
            plot.Left + 12,
            y - OrderLabelHeight / 2,
            totalWidth,
            OrderLabelHeight);
    }

    private static Rect GetCloseBounds(Rect bounds) => new(
        bounds.Right - ButtonWidth,
        bounds.Top,
        ButtonWidth,
        bounds.Height);

    private static Rect GetNameBounds(Rect bounds) => new(
        bounds.Left,
        bounds.Top,
        OrderNameWidth,
        bounds.Height);

    private static Rect GetActionBounds(Rect bounds, int actionIndex) => new(
        bounds.Left + OrderNameWidth + ElementSpacing +
        actionIndex * (ButtonWidth + ElementSpacing),
        bounds.Top,
        ButtonWidth,
        bounds.Height);

    private static Rect GetAxisNameBounds(Rect bounds) => new(
        bounds.Left,
        bounds.Top,
        AxisNameWidth,
        bounds.Height);

    private static Rect GetAxisCloseBounds(Rect bounds) => new(
        bounds.Right - ButtonWidth,
        bounds.Top,
        ButtonWidth,
        bounds.Height);

    private void DrawIcon(
        DrawingContext context,
        LucideIconNames iconName,
        int slot,
        Rect buttonBounds,
        ChartAxisLabelVariant variant)
    {
        IImage image = GetIconImage(iconName, slot, variant);

        var iconBounds = new Rect(
            buttonBounds.Center.X - 7,
            buttonBounds.Center.Y - 7,
            14,
            14);
        context.DrawImage(image, iconBounds);
    }

    private void DrawCloseIcon(
        DrawingContext context,
        Rect buttonBounds,
        ChartAxisLabelVariant variant)
    {
        int slot = (int)variant;
        Pen pen = _closeIconPens[slot] ??= new Pen(
            new SolidColorBrush(
                ChartAxisLabelRenderer.Shared.GetStyle(variant).Foreground),
            CloseIconStrokeThickness,
            lineCap: PenLineCap.Round,
            lineJoin: PenLineJoin.Round);
        var segments = GetCloseIconSegments(buttonBounds);
        context.DrawLine(pen, segments.FirstStart, segments.FirstEnd);
        context.DrawLine(pen, segments.SecondStart, segments.SecondEnd);
    }

    internal static (
        Point FirstStart,
        Point FirstEnd,
        Point SecondStart,
        Point SecondEnd) GetCloseIconSegments(Rect bounds)
    {
        Point center = bounds.Center;
        return (
            new Point(center.X - CloseIconHalfSize, center.Y - CloseIconHalfSize),
            new Point(center.X + CloseIconHalfSize, center.Y + CloseIconHalfSize),
            new Point(center.X + CloseIconHalfSize, center.Y - CloseIconHalfSize),
            new Point(center.X - CloseIconHalfSize, center.Y + CloseIconHalfSize));
    }

    private IImage GetIconImage(
        LucideIconNames iconName,
        int slot,
        ChartAxisLabelVariant variant)
    {
        if (_iconImages[slot] is IImage existing)
            return existing;

        ChartAxisLabelStyle style = ChartAxisLabelRenderer.Shared.GetStyle(
            variant);
        IImage image = CreateIconImage(iconName, style.Foreground);
        _iconImages[slot] = image;
        return image;
    }

    internal static IImage CreateIconImage(
        LucideIconNames iconName,
        Color color)
    {
        var icon = new Lucide
        {
            Icon = iconName
        };
        var source = (DrawingImage)icon.IconSource!;
        var sourceGroup = (DrawingGroup)source.Drawing!;
        var targetGroup = new DrawingGroup
        {
            ClipGeometry = sourceGroup.ClipGeometry,
            Transform = sourceGroup.Transform
        };
        var brush = new SolidColorBrush(color);
        for (int index = 0; index < sourceGroup.Children.Count; index++)
        {
            if (sourceGroup.Children[index] is not GeometryDrawing geometry)
                continue;

            targetGroup.Children.Add(new GeometryDrawing
            {
                Geometry = geometry.Geometry,
                Brush = geometry.Brush,
                Pen = new Pen(brush, geometry.Pen?.Thickness ?? 1.5)
            });
        }

        return new DrawingImage(targetGroup);
    }
}
