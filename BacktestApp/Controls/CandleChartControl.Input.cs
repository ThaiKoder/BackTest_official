//UI input

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using MarketData.Core;
using System;
using System.Diagnostics;
using System.Globalization;
using BacktestApp.Controls;

namespace BacktestApp.Controls;

public sealed partial class CandleChartControl
{
    private readonly ChartCrosshair _crosshair = new();

    public event EventHandler? RewindModeChanged;

    public bool IsRewindMode
    {
        get => _crosshair.Mode == ChartCrosshairMode.Rewind;
        set
        {
            ChartCrosshairMode mode = value
                ? ChartCrosshairMode.Rewind
                : ChartCrosshairMode.Standard;
            if (_crosshair.Mode == mode) return;
            _crosshair.Mode = mode;
            InvalidateVisual();
            RewindModeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // =========================
    // Pointer interaction
    // =========================
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (TryHandleManualCancelOnRightPress(e)) return;
        base.OnPointerPressed(e);

        PointerPoint currentPoint = e.GetCurrentPoint(this);
        var plot = GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));
        var p = e.GetPosition(this);

        if (currentPoint.Properties.IsRightButtonPressed)
        {
            CaptureContextMenuPrice(p, plot);
            return;
        }

        if (!currentPoint.Properties.IsLeftButtonPressed)
            return;

        if (TryHandleManualDrawingPress(e, p, plot))
            return;

        if (_simulatedOrders.TryCloseAt(
                p,
                plot,
                price => PriceToYForCurrentView(price, plot),
                GetLastDisplayedCloseFixed()))
        {
            SynchronizeClosedLimitDraftAxes();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_simulatedOrders.TryBeginMove(
                p,
                plot,
                price => PriceToYForCurrentView(price, plot),
                out long orderId))
        {
            _movingLimitOrderId = orderId;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (_simulatedOrders.TryBeginAxisMove(
                p,
                plot,
                price => PriceToYForCurrentView(price, plot),
                out long axisParentOrderId,
                out SimulatedOrderAxisKind axisKind))
        {
            _movingChildAxis = (axisParentOrderId, axisKind);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (_simulatedOrders.TryBeginAxisDrag(
                p,
                plot,
                price => PriceToYForCurrentView(price, plot),
                out long reservedOrderId,
                out int actionIndex))
        {
            _draggedOrderAxis = (reservedOrderId, actionIndex);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (TryHandleManualSelectionPress(e, p, plot))
            return;

        // met à jour le crosshair immédiatement
        UpdateHoveredCandleForPointer(p, plot);

        if (IsRewindMode && plot.Contains(p))
        {
            int hoveredCandleIndex = _crosshair.HoveredCandleIndex;
            IsRewindMode = false;
            TryJumpToPreviousCandleEnd(hoveredCandleIndex);
            bool selectionChanged = _crosshair.HoveredCandleIndex >= 0;
            _crosshair.Hide();
            UpdateHoveredCandle(-1, selectionChanged);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        bool inYAxis = p.X < plot.Left && p.Y >= plot.Top && p.Y <= plot.Bottom;
        bool inXAxis = p.Y > plot.Bottom && p.X >= plot.Left && p.X <= plot.Right;

        _lastPoint = p;

        if (inYAxis)
        {
            _isZoomingY = true;
            _yZoomAnchorT = (plot.Bottom - p.Y) / plot.Height;
            _yZoomAnchorPrice = YToPrice(p.Y, plot);

            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (inXAxis)
        {
            _isZoomingX = true;
            _xZoomAnchorT = (p.X - plot.Left) / plot.Width;
            _xZoomAnchorTime = ScreenXToWorldTime(p.X, plot);

            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        _isPanning = true;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _suppressContextMenu = false;
        TryHandleManualRelease(e, e.GetPosition(this));

        _isPanning = false;
        _isZoomingX = false;
        _isZoomingY = false;
        _movingLimitOrderId = null;
        _draggedOrderAxis = null;
        _movingChildAxis = null;
        e.Pointer.Capture(null);

        var plot = GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));
        var p = e.GetPosition(this);

        UpdateHoveredCandleForPointer(p, plot);

        InvalidateVisual();

        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (_windowLoaded <= 0) return;

        var plot = GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));
        var p = e.GetPosition(this);

        if (TryHandleManualMove(e, p, plot))
        {
            e.Handled = true;
            return;
        }

        if (_draggedOrderAxis is { } draggedAxis)
        {
            SimulatedOrderAxisKind kind = draggedAxis.ActionIndex == 0
                ? SimulatedOrderAxisKind.StopLoss
                : SimulatedOrderAxisKind.TakeProfit;
            long priceFixed = PriceAtYToFixed(
                Math.Clamp(p.Y, plot.Top, plot.Bottom),
                plot);
            if (!TrySetLimitDraftAxis(draggedAxis.OrderId, kind, priceFixed))
            {
                _simulatedOrders.SetAxisPrice(
                    draggedAxis.OrderId,
                    kind,
                    priceFixed);
            }
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_movingChildAxis is { } movingAxis)
        {
            long priceFixed = PriceAtYToFixed(
                Math.Clamp(p.Y, plot.Top, plot.Bottom),
                plot);
            if (!TrySetLimitDraftAxis(
                    movingAxis.ParentOrderId,
                    movingAxis.Kind,
                    priceFixed))
            {
                _simulatedOrders.MoveAxis(
                    movingAxis.ParentOrderId,
                    movingAxis.Kind,
                    priceFixed);
            }
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_movingLimitOrderId is long movingOrderId)
        {
            long priceFixed = PriceAtYToFixed(
                Math.Clamp(p.Y, plot.Top, plot.Bottom),
                plot);
            bool moved = _simulatedOrders.Move(
                movingOrderId,
                priceFixed,
                GetLastDisplayedCloseFixed());
            if (moved && movingOrderId == _limitDraftOrderId)
            {
                SynchronizeLimitDraftAxes();
                LimitDraftPriceChanged?.Invoke(priceFixed);
            }
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        // Mise à jour crosshair
        bool wasInPlot = _crosshair.IsVisible;
        UpdateHoveredCandleForPointer(p, plot);

        // --- Hover quand on ne pan/zoom pas ---
        if (!_isPanning && !_isZoomingX && !_isZoomingY)
        {
            // redraw si entrée/sortie ou déplacement dans le plot
            if (_crosshair.IsVisible || wasInPlot != _crosshair.IsVisible)
                InvalidateVisual();

            return;
        }

        // --- Pan/Zoom existant ---
        var dx = p.X - _lastPoint.X;
        var dy = p.Y - _lastPoint.Y;
        _lastPoint = p;

        if (_isZoomingY)
        {
            double factor = Math.Exp(dy * 0.01);
            double newPPP = Clamp(_pricePerPixel * factor, 1e-9, 1e9);

            double newSpan = plot.Height * newPPP;
            _pricePerPixel = newPPP;

            _centerPrice = _yZoomAnchorPrice - (_yZoomAnchorT - 0.5) * newSpan;

            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_isZoomingX)
        {
            double factor = Math.Exp(-dx * 0.01);
            _secondsPerPixel = Clamp(_secondsPerPixel * factor, 1e-6, 1e6);
            ClampZoomToGapWindow(plot);

            double newSpan = plot.Width * _secondsPerPixel;
            _centerTimeSec = _xZoomAnchorTime - (_xZoomAnchorT - 0.5) * newSpan;
            EnsureWindowAroundView(plot);

            InvalidateVisual();
            e.Handled = true;
            return;
        }

        _centerTimeSec -= dx * _secondsPerPixel;
        _centerPrice += dy * _pricePerPixel;

        EnsureWindowAroundView(plot);

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        HandleManualPointerExited();

        bool selectionChanged = _crosshair.HoveredCandleIndex >= 0;
        _crosshair.Hide();
        UpdateHoveredCandle(-1, selectionChanged);
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (_windowLoaded <= 0) return;

        var plot = GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));
        if (plot.Width <= 0 || plot.Height <= 0) return;

        var mouse = e.GetPosition(this);

        var anchor = plot.Contains(mouse)
            ? mouse
            : new Point(plot.Left + plot.Width / 2, plot.Top + plot.Height / 2);

        double t0 = ScreenXToWorldTime(anchor.X, plot);

        double factor = e.Delta.Y > 0 ? 1.10 : 1.0 / 1.10;
        _secondsPerPixel = Clamp(_secondsPerPixel / factor, 1e-6, 1e6);

        ClampZoomToGapWindow(plot);

        double t1 = ScreenXToWorldTime(anchor.X, plot);
        _centerTimeSec += (t0 - t1);

        EnsureWindowAroundView(plot);
        UpdateHoveredCandleForPointer(mouse, plot);
        RefreshManualPreview();

        InvalidateVisual();
        e.Handled = true;
    }

    private void UpdateHoveredCandleForPointer(Point mouse, Rect plot)
    {
        bool isVisible = _windowLoaded > 0 && plot.Contains(mouse);
        int hoverIndex = isVisible
            ? FindClosestIndexInWindow(ScreenXToWorldTime(mouse.X, plot))
            : -1;
        bool selectionChanged = hoverIndex != _crosshair.HoveredCandleIndex;
        _crosshair.UpdatePointer(mouse, isVisible, hoverIndex);
        UpdateHoveredCandle(hoverIndex, selectionChanged);
    }

    private void UpdateHoveredCandle(int newHoverIndex, bool selectionChanged)
    {
        if (newHoverIndex < 0)
        {
            CandleReadoutText = string.Empty;
            CandleOpenText = string.Empty;
            CandleHighText = string.Empty;
            CandleLowText = string.Empty;
            CandleCloseText = string.Empty;
            CandleVolumeText = string.Empty;
            CandleChangeText = string.Empty;
            return;
        }

        long ts = GetTs(newHoverIndex);
        double o = GetO(newHoverIndex) / PriceScale;
        double h = GetH(newHoverIndex) / PriceScale;
        double l = GetL(newHoverIndex) / PriceScale;
        double c = GetC(newHoverIndex) / PriceScale;
        uint v = GetV(newHoverIndex);
        double change = c - o;
        double changePercent = Math.Abs(o) > 1e-12 ? (change / o) * 100.0 : 0.0;

        CandleOpenText = FormatReadoutPrice(o);
        CandleHighText = FormatReadoutPrice(h);
        CandleLowText = FormatReadoutPrice(l);
        CandleCloseText = FormatReadoutPrice(c);
        CandleVolumeText = v.ToString(CultureInfo.InvariantCulture);
        CandleChangeText = string.Create(
            CultureInfo.InvariantCulture,
            $"{change:+0.########;-0.########;0} " +
            $"({changePercent:+0.00;-0.00;0.00}%)");

        CandleReadoutText =
            $"O{CandleOpenText}  H{CandleHighText}  " +
            $"L{CandleLowText}  C{CandleCloseText}  V{CandleVolumeText}  " +
            CandleChangeText;
        CandleReadoutBrush = c >= o ? UpBrush : DownBrush;

        // Symbol: 1 byte (ton format actuel)
        byte sym = GetSym(newHoverIndex);

        if (selectionChanged)
        {
            DebugMessage.Write($"[HOVER] i={newHoverIndex} " +
                $"date(UTC)={FormatTsUtc(ts)} " +
                $"O={o} H={h} L={l} C={c} V={v} Sym={sym}");
        }
    }

    private static string FormatReadoutPrice(double price)
        => price.ToString("0.########", CultureInfo.InvariantCulture);

    private static string FormatTsUtc(long tsNs)
    {
        long sec = tsNs / MarketDataFormat.NanosecondsPerSecond;
        long nsRemainder = tsNs - sec * MarketDataFormat.NanosecondsPerSecond;
        var dto = DateTimeOffset.FromUnixTimeSeconds(sec).ToUniversalTime();
        return $"{dto:yyyy-MM-dd HH:mm:ss} (+{nsRemainder}ns)";
    }
}
