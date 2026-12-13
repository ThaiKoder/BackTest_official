using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BacktestApp.Views;
using MarketData.Core.PriceAction;
using System;
using System.Linq;

namespace BacktestApp.Controls;

internal sealed partial class PriceActionPatternBuilderCanvas : UserControl
{
    private const double MinimumZoom = 0.5;
    private const double MaximumZoom = 1.8;
    private const double ZoomStep = 0.1;

    private bool _isPanning;
    private Point _panStart;
    private Vector _panOffset;
    private double _zoom = 1;

    internal CandleSequencePreview Sequence => CurrentCandle.Sequence;
    internal double Test_Zoom => _zoom;
    internal Vector Test_Offset => PatternScroll.Offset;

    public PriceActionPatternBuilderCanvas()
    {
        InitializeComponent();
        CurrentCandle.Sequence = CandleSequencePreview.Create(previousCandleCount: 0);
        CurrentCandle.IsInteractionEnabled = true;
        CurrentCandle.IsDirectionMenuEnabled = true;
        CurrentCandle.IsPreviousCandleCountMenuEnabled = true;
        CurrentCandle.IsSettingsMenuEnabled = false;
        CurrentCandle.DirectionRequested += CurrentCandle_DirectionRequested;
        CurrentCandle.PreviousCandleCountRequested += CurrentCandle_PreviousCandleCountRequested;
        UpdateZoom();
    }

    internal void Test_SetNavigation(double zoom, Vector offset)
    {
        SetZoom(zoom);
        PatternScroll.Offset = offset;
    }

    internal void Test_SetPreviousCandleCount(int count) =>
        CurrentCandle.Sequence = CurrentCandle.Sequence.Resize(count);

    internal void Test_SetDirection(Guid candleId, CandleDirectionConstraint direction)
    {
        CandlePreviewConfiguration candle = CurrentCandle.Sequence.Candles.Single(item =>
            item.Id == candleId);
        CurrentCandle.Sequence = CurrentCandle.Sequence.UpdateCandle(candle with
        {
            Direction = direction
        });
    }

    private async void CurrentCandle_DirectionRequested(object? sender, Guid candleId)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        CandlePreviewConfiguration candle = CurrentCandle.Sequence.Candles.Single(item =>
            item.Id == candleId);
        var dialog = new CandleDirectionWindow(candle);
        CandleDirectionConstraint? direction =
            await dialog.ShowDialog<CandleDirectionConstraint?>(owner);
        if (direction is CandleDirectionConstraint value)
        {
            Test_SetDirection(candleId, value);
        }
    }

    private async void CurrentCandle_PreviousCandleCountRequested(object? sender, EventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var dialog = new PreviousCandleCountWindow(CurrentCandle.Sequence.PreviousCandleCount);
        int? count = await dialog.ShowDialog<int?>(owner);
        if (count is int value)
        {
            CurrentCandle.Sequence = CurrentCandle.Sequence.Resize(value);
        }
    }

    private void ZoomOutButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        SetZoom(_zoom - ZoomStep);

    private void ZoomInButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        SetZoom(_zoom + ZoomStep);

    private void CenterButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        CenterCurrentCandle();

    private void SetZoom(double value)
    {
        _zoom = Math.Clamp(value, MinimumZoom, MaximumZoom);
        UpdateZoom();
    }

    private void UpdateZoom()
    {
        PatternCanvas.RenderTransform = new ScaleTransform(_zoom, _zoom);
        PatternCanvas.RenderTransformOrigin = RelativePoint.TopLeft;
        ZoomText.Text = $"{_zoom:P0} · drag to move · Ctrl+wheel to zoom";
    }

    private void CenterCurrentCandle()
    {
        double candleCenterX = Canvas.GetLeft(CurrentCandle) + CurrentCandle.Width / 2;
        double candleCenterY = Canvas.GetTop(CurrentCandle) + CurrentCandle.Height / 2;
        PatternScroll.Offset = new Vector(
            Math.Max(0, candleCenterX * _zoom - PatternScroll.Viewport.Width / 2),
            Math.Max(0, candleCenterY * _zoom - PatternScroll.Viewport.Height / 2));
    }

    private void PatternCanvas_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(PatternCanvas);
        if (point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed &&
            point.Properties.PointerUpdateKind != PointerUpdateKind.MiddleButtonPressed)
        {
            return;
        }

        _isPanning = true;
        _panStart = e.GetPosition(PatternScroll);
        _panOffset = PatternScroll.Offset;
        e.Pointer.Capture(PatternCanvas);
        e.Handled = true;
    }

    private void PatternCanvas_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPanning)
        {
            return;
        }

        Point current = e.GetPosition(PatternScroll);
        Vector delta = current - _panStart;
        PatternScroll.Offset = new Vector(
            Math.Max(0, _panOffset.X - delta.X),
            Math.Max(0, _panOffset.Y - delta.Y));
        e.Handled = true;
    }

    private void PatternCanvas_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        EndPan(e.Pointer);
        e.Handled = true;
    }

    private void PatternCanvas_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) =>
        _isPanning = false;

    private void EndPan(IPointer pointer)
    {
        if (!_isPanning)
        {
            return;
        }

        _isPanning = false;
        pointer.Capture(null);
    }

    private void PatternCanvas_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        SetZoom(_zoom + Math.Sign(e.Delta.Y) * ZoomStep);
        e.Handled = true;
    }
}
