using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BacktestApp.Views;
using BacktestApp.Windowing;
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
    private PatternPresetLibrary _presets = new();
    private CandleSequencePreview _configured = CandleSequencePreview.Create(previousCandleCount: 0);

    // Editors bound to the current document: closed when the document is replaced (load, undo, redo).
    private readonly PopupScope _documentEditors = new();
    // Incremented on every document change; a result computed on an older revision is not applied.
    private int _revision;

    internal CandleSequencePreview Sequence => CurrentCandle.Sequence;
    internal event Action<Guid, CandleZoneSelection>? ZoneClicked;
    internal double Test_Zoom => _zoom;
    internal Vector Test_Offset => PatternScroll.Offset;

    public PriceActionPatternBuilderCanvas()
    {
        InitializeComponent();
        InitializeRectangles();
        PatternName.TextChanged += (_, _) => UpdatePatternStatus();
        CurrentCandle.IsPreviousCandleCountMenuEnabled = true;
        CurrentCandle.SettingsRequested += CurrentCandle_SettingsRequested;
        CurrentCandle.AddConditionMenu(id => OpenConditions(id, true));
        CurrentCandle.ZoneClicked += (_, selection) =>
        {
            if (PickRectangleAnchor(selection)) return;
            ZoomText.Text = $"{_zoom:P0} · {selection.MarketReference} = {selection.PreviewValue}";
            ZoneClicked?.Invoke(Sequence.Id, selection);
        };
        CurrentCandle.PreviousCandleCountRequested += CurrentCandle_PreviousCandleCountRequested;
        UpdatePreview();
        UpdateZoom();
        UpdatePatternStatus();
    }

    private void PatternPresetsButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        _documentEditors.Add(WindowManager.OpenOrActivate(this, (this, nameof(PatternPresetWindow)), () =>
        {
            // Changes are applied live: each one is recorded for undo and refreshes the preview.
            var window = new PatternPresetWindow(_presets, Sequence, IsPresetReferenced);
            PatternDocument? before = null;
            window.Changing += () => before = CapturePattern();
            window.Changed += () =>
            {
                if (before is not null && !before.Presets.SequenceEqual(_presets.Items)) RecordChange(before);
                UpdatePreview();
            };
            return window;
        }));

    private bool IsPresetReferenced(Guid id)
    {
        var drawings = _rectangles.Select(r => r.Options);
        if (RectanglePanel.IsVisible) drawings = drawings.Append(_options);
        return drawings.SelectMany(r => r.Terms()).SelectMany(t => t.Nodes())
            .Any(t => t.Reference == id);
    }

    /// <summary>True when no change happened since <paramref name="revision"/>; otherwise explains why a result is ignored.</summary>
    private bool IsCurrentRevision(int revision)
    {
        if (revision == _revision) return true;
        UpdatePatternStatus("Modification ignorée · le pattern a changé depuis l’ouverture de l’éditeur");
        return false;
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
        if (count == _configured.PreviousCandleCount) return;
        var resized = _configured.Resize(count);
        try
        {
            foreach (var r in _rectangles)
            {
                r.Validate(resized);
                r.Options.Validate(resized, _presets, [r.Id]);
            }
        }
        catch (Exception ex) when (ex is System.IO.InvalidDataException or InvalidOperationException)
        {
            UpdatePatternStatus("Bougie utilisée par un dessin");
            return;
        }
        RecordChange(CapturePattern());
        _configured = resized;
        UpdatePreview();
        ShowNavigationHint();
    }

    internal CandlePreviewConfiguration ConfiguredCandle(Guid candleId) =>
        _configured.Candles.Single(item => item.Id == candleId);

    internal void ApplySettings(CandlePreviewConfiguration candle, PatternRule? draft = null)
    {
        var updated = _configured.UpdateCandle(candle);
        RecordChange(CapturePattern());
        _configured = updated;
        if (draft != null && !ReferenceEquals(draft, _presets.Conditions))
        {
            ApplyConditions(draft);
            return;
        }
        UpdatePreview();
        ShowNavigationHint();
    }

    private void ConditionsButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        OpenConditions(Sequence.Candles.Single(c => c.BarsAgo == 0).Id, false);

    private async void OpenConditions(Guid id, bool create)
    {
        var key = (this, nameof(OpenConditions));
        if (WindowManager.TryActivate(this, key)) return;
        int revision = _revision;
        var editor = _documentEditors.Add(WindowManager.Open(this,
            new PatternRuleWindow(_presets, Sequence, id, _presets.Conditions, create), key));
        if (await editor.Result is { } root && !ReferenceEquals(root, _presets.Conditions) &&
            IsCurrentRevision(revision))
        {
            RecordChange(CapturePattern());
            ApplyConditions(root);
        }
    }

    private void ApplyConditions(PatternRule root)
    {
        if (ReferenceEquals(root, _presets.Conditions)) return;
        _presets.Conditions = root;
        _configured = PatternDocument.Link(_configured, root);
        ConditionsButton.Content = $"Conditions ({root.Comparisons().Count()})";
        UpdatePreview();
        ShowNavigationHint();
    }

    internal Func<CandleChartControl?>? MarketChart { get; set; }

    private void PatternHistory_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var chart = MarketChart?.Invoke();
        var history = chart?.CaptureClosedHistory();
        if (history is not { Length: > 0 })
        {
            MarketStatus.Text = "Indisponible · Aucune bougie clôturée chargée.";
            return;
        }
        // A snapshot of the pattern is analysed: several histories may stay open side by side.
        WindowManager.Open(this, new PatternHistoryWindow(CapturePattern(), history, chart!.ActiveCandleDurationNanoseconds));
    }

    private void EvaluateMarket_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (MarketChart?.Invoke() is not { } chart)
        {
            MarketStatus.Text = "Indisponible · Aucun graphique principal.";
            return;
        }
        var (current, result) = chart.EvaluateDisplayedPattern(_configured, _presets);
        if (current is not { } candle)
        {
            MarketStatus.Text = result.Label;
            return;
        }
        var time = DateTimeOffset.FromUnixTimeMilliseconds(candle.TimestampNanoseconds / 1_000_000);
        string state = candle.IsClosed ? "" : " (partielle)";
        MarketStatus.Text = $"Test ponctuel · N {time:yyyy-MM-dd HH:mm:ss} UTC{state} · {result.Label}\n" +
            $"O {candle.Open}   H {candle.High}   L {candle.Low}   C {candle.Close}";
    }

    private void UpdatePreview()
    {
        MarketStatus.Text = "";
        var result = PatternGeometrySolver.Solve(_configured, _presets);
        CurrentCandle.Sequence = result.Sequence;
        UpdateRectanglePreview();
        PreviewStatus.Text = $"Prévisualisation · {result.Message}" +
            (_presets.Conditions.Children.IsEmpty ? " · directions seules" : "");
        // Keep exact subpixel changes inspectable without altering the shared scale.
        var details = Sequence.Candles.Zip(_configured.Candles)
            .Where(pair => pair.First != pair.Second || pair.First.FilterReferences?.Count > 0)
            .Reverse().Take(8).Select(pair =>
            {
                var c = pair.First;
                decimal bodyLow = Math.Min(c.Open, c.Close);
                decimal bodyHigh = Math.Max(c.Open, c.Close);
                decimal shift = bodyLow - Math.Min(pair.Second.Open, pair.Second.Close);
                return $"{c.ReferenceLabel} · ΔY {shift:G29} · H {c.High:G29} · L {c.Low:G29}\n" +
                    $"Corps {bodyHigh - bodyLow:G29} · Mèche haute {c.High - bodyHigh:G29} · Mèche basse {bodyLow - c.Low:G29}";
            });
        ToolTip.SetTip(PreviewStatus, string.Join("\n", details.Prepend(PreviewStatus.Text)));
    }

    private async void CurrentCandle_SettingsRequested(object? sender, Guid candleId)
    {
        var key = (this, nameof(CandlePreviewSettingsWindow), candleId);
        if (WindowManager.TryActivate(this, key)) return;
        int revision = _revision;
        CandlePreviewConfiguration candle = ConfiguredCandle(candleId);
        var dialog = new CandlePreviewSettingsWindow(candle);
        var draft = _presets.Conditions;
        void AddAction(string label, bool create)
        {
            var button = new Button { Content = label, Margin = new Thickness(2) };
            button.Click += async (_, _) =>
            {
                // The settings window is the caller, hence the parent of the conditions editor.
                if (WindowManager.TryActivate(dialog, nameof(PatternRuleWindow))) return;
                if (dialog.CreateResult() is not { } pending) return;
                var editor = WindowManager.Open(dialog,
                    new PatternRuleWindow(_presets, _configured.UpdateCandle(pending), candleId, draft, create),
                    nameof(PatternRuleWindow));
                draft = await editor.Result ?? draft;
            };
            dialog.ConditionActions.Children.Add(button);
        }
        AddAction("Ajouter une comparaison…", true);
        AddAction("Conditions du pattern", false);
        var settings = _documentEditors.Add(WindowManager.Open(this, dialog, key));
        if (await settings.Result is { } updated && IsCurrentRevision(revision))
        {
            ApplySettings(updated, draft);
        }
    }

    private async void CurrentCandle_PreviousCandleCountRequested(object? sender, EventArgs e)
    {
        var key = (this, nameof(PreviousCandleCountWindow));
        if (WindowManager.TryActivate(this, key)) return;
        var dialog = WindowManager.Open(this,
            new PreviousCandleCountWindow(CurrentCandle.Sequence.PreviousCandleCount), key);
        // ResizeSequence validates the request against the pattern as it is when applied.
        if (await dialog.Result is int value)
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
        if (_rectangleLayer != null) DrawRectangles();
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
