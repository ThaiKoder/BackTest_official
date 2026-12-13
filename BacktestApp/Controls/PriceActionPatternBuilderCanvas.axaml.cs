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
    private readonly PatternPresetLibrary _presets = new();
    private CandleSequencePreview _configured = CandleSequencePreview.Create(previousCandleCount: 0);

    internal CandleSequencePreview Sequence => CurrentCandle.Sequence;
    internal event Action<Guid, CandleZoneSelection>? ZoneClicked;
    internal double Test_Zoom => _zoom;
    internal Vector Test_Offset => PatternScroll.Offset;

    public PriceActionPatternBuilderCanvas()
    {
        InitializeComponent();
        CurrentCandle.IsInteractionEnabled = true;
        CurrentCandle.IsDirectionMenuEnabled = true;
        CurrentCandle.IsPreviousCandleCountMenuEnabled = true;
        CurrentCandle.SettingsRequested += CurrentCandle_SettingsRequested;
        CurrentCandle.AddConditionMenu(id => OpenConditions(id, true));
        CurrentCandle.ZoneClicked += (_, selection) =>
        {
            ZoomText.Text = $"{_zoom:P0} · {selection.MarketReference} = {selection.PreviewValue}";
            ZoneClicked?.Invoke(Sequence.Id, selection);
        };
        CurrentCandle.DirectionRequested += CurrentCandle_DirectionRequested;
        CurrentCandle.PreviousCandleCountRequested += CurrentCandle_PreviousCandleCountRequested;
        UpdatePreview();
        UpdateZoom();
    }

    private async void PatternPresetsButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            await new PatternPresetWindow(_presets, Sequence).ShowDialog(owner);
            UpdatePreview();
        }
    }

    internal void Test_SetNavigation(double zoom, Vector offset)
    {
        SetZoom(zoom);
        PatternScroll.Offset = offset;
    }

    internal void Test_SetPreviousCandleCount(int count) => ResizeSequence(count);

    private void ResizeSequence(int count)
    {
        if (_presets.Conditions.Comparisons().Any(c => c.RequiredHistory(Sequence) > count))
        {
            ZoomText.Text = "Réduction impossible · bougie utilisée dans Conditions";
            return;
        }
        _configured = _configured.Resize(count);
        UpdatePreview();
        ShowNavigationHint();
    }

    internal void SetDirection(Guid candleId, CandleDirectionConstraint direction)
    {
        CandlePreviewConfiguration candle = _configured.Candles.Single(item =>
            item.Id == candleId);
        ApplySettings(candle with { Direction = direction });
    }

    private void ApplySettings(CandlePreviewConfiguration candle)
    {
        _configured = _configured.UpdateCandle(candle);
        UpdatePreview();
        ShowNavigationHint();
    }

    private void ConditionsButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        OpenConditions(Sequence.Candles.Single(c => c.BarsAgo == 0).Id, false);

    private async void OpenConditions(Guid id, bool create)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var dialog = new PatternRuleWindow(_presets, Sequence, id, _presets.Conditions, create);
        if (await dialog.ShowDialog<PatternRule?>(owner) is { } root) ApplyConditions(root);
    }

    private void ApplyConditions(PatternRule root)
    {
        if (ReferenceEquals(root, _presets.Conditions)) return;
        _presets.Conditions = root;
        var links = root.Leaves().ToLookup(rule => rule.Comparison!.CandleId, rule => rule.Id.ToString("D"));
        _configured = _configured with
        {
            Candles = _configured.Candles.Select(c => c with { FilterReferences = links[c.Id].ToArray() }).ToArray()
        };
        ConditionsButton.Content = $"Conditions ({root.Comparisons().Count()})";
        UpdatePreview();
        ShowNavigationHint();
    }

    private void UpdatePreview()
    {
        var result = PatternGeometrySolver.Solve(_configured, _presets);
        CurrentCandle.Sequence = result.Sequence;
        PreviewStatus.Text = $"Prévisualisation · {result.Message}" +
            (_presets.Conditions.Children.IsEmpty ? " · directions seules" : "");
        ToolTip.SetTip(PreviewStatus, PreviewStatus.Text);
    }

    private async void CurrentCandle_SettingsRequested(object? sender, Guid candleId)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        CandlePreviewConfiguration candle = _configured.Candles.Single(item => item.Id == candleId);
        var dialog = new CandlePreviewSettingsWindow(candle, patternBuilder: true);
        var draft = _presets.Conditions;
        void AddAction(string label, bool create)
        {
            var button = new Button { Content = label, Margin = new Thickness(2) };
            button.Click += async (_, _) =>
            {
                if (dialog.CreateResult() is not { } pending) return;
                var editor = new PatternRuleWindow(_presets, _configured.UpdateCandle(pending), candleId, draft, create);
                draft = await editor.ShowDialog<PatternRule?>(dialog) ?? draft;
            };
            dialog.ConditionActions.Children.Add(button);
        }
        AddAction("Ajouter une comparaison…", true);
        AddAction("Ajouter un filtre…", true);
        AddAction("Conditions du pattern", false);
        if (await dialog.ShowDialog<CandlePreviewConfiguration?>(owner) is { } updated)
        {
            _configured = _configured.UpdateCandle(updated with { FilterReferences = candle.FilterReferences });
            if (ReferenceEquals(draft, _presets.Conditions)) UpdatePreview();
            else ApplyConditions(draft);
            ShowNavigationHint();
        }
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
            SetDirection(candleId, value);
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
            ResizeSequence(value);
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
        ShowNavigationHint();
    }

    private void ShowNavigationHint() =>
        ZoomText.Text = $"{_zoom:P0} · drag to move · Ctrl+wheel to zoom";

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
