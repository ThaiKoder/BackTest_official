// Outils de dessin manuel : intégration au graphique principal (entrées, accroche, rendu, menu).

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using System;
using System.Collections.Generic;

namespace BacktestApp.Controls;

public sealed partial class CandleChartControl
{
    private static readonly Cursor DrawingCursor = new(StandardCursorType.Cross);

    private readonly ManualDrawingController _manual = new();
    private readonly ChartModifierTracker _modifiers = new();
    private readonly SnapSource _snapSource;
    private readonly Dictionary<ManualLineAppearance, Pen> _manualPens = new();
    private readonly Func<long, double> _snapTimestampToX;
    private readonly Func<long, double> _snapPriceToY;
    private Rect _snapPlot;
    private Point? _manualPointer;       // dernière position libre de la souris
    private CandleSnapHit? _manualSnap;  // point d'accroche ciblé (distinct de la position libre)
    private bool _suppressContextMenu;
    private bool _manualToolWasActive;
    private TopLevel? _manualKeyHost;

    /// <summary>Levé lorsque l'outil Ligne est activé ou désactivé.</summary>
    public event EventHandler? ManualToolStateChanged;

    public bool IsLineToolActive => _manual.IsDrawing;

    internal ManualDrawingController Test_Manual => _manual;
    internal ChartModifierTracker Test_Modifiers => _modifiers;
    internal CandleSnapHit? Test_ManualSnap => _manualSnap;
    internal ContextMenu? Test_LastManualMenu { get; private set; }
    internal void Test_SimulateHostDeactivated() => OnManualHostDeactivated(this, EventArgs.Empty);

    private sealed class SnapSource(CandleChartControl chart) : ICandleSnapSource
    {
        public int LastIndex => chart.GetLastDisplayedCandleIndex();
        public long TimestampNs(int index) => chart.GetTs(index);
        public long Open(int index) => chart.GetO(index);
        public long High(int index) => chart.GetH(index);
        public long Low(int index) => chart.GetL(index);
        public long Close(int index) => chart.GetC(index);
    }

    /// <summary>Active l'outil Ligne, ou l'annule s'il est déjà actif.</summary>
    public void ToggleLineTool()
    {
        if (_manual.IsDrawing)
        {
            CancelManualInteraction();
            return;
        }
        IsRewindMode = false;
        _manual.ActivateLineTool();
        _manualPointer = _crosshair.IsVisible ? _crosshair.PointerPosition : null;
        RefreshManualPreview();
        Focus();
    }

    private void CancelManualInteraction()
    {
        _manualSnap = null;
        _manual.CancelInteraction();
        InvalidateVisual();
    }

    // =========================
    // Conversions de coordonnées
    // =========================
    private ChartPoint FreePointAt(Point pixel, Rect plot)
    {
        double x = Math.Clamp(pixel.X, plot.Left, plot.Right);
        double y = Math.Clamp(pixel.Y, plot.Top, plot.Bottom);
        long ns = checked((long)Math.Round(
            ScreenXToWorldTime(x, plot) * MarketData.Core.MarketDataFormat.NanosecondsPerSecond,
            MidpointRounding.AwayFromZero));
        return new ChartPoint(ns, PriceAtYToFixed(y, plot));
    }

    private Point ManualToPixel(ChartPoint point, Rect plot) => new(
        WorldTimeToScreenX(TsNsToEpochSeconds(point.TimestampNs), plot),
        PriceToYForCurrentView(point.PriceFixed / PriceScale, plot));

    private double SnapTimestampToX(long ns) =>
        WorldTimeToScreenX(TsNsToEpochSeconds(ns), _snapPlot);

    private double SnapPriceToY(long priceFixed) =>
        PriceToYForCurrentView(priceFixed / PriceScale, _snapPlot);

    private long CurrentDataTimestampNs()
    {
        if (_replayState.VisibleThroughTimestampNs is long cutoff) return cutoff;
        int last = GetLastDisplayedCandleIndex();
        return last >= 0 ? GetTs(last) : 0;
    }

    /// <summary>
    /// Point effectif = accroche (CTRL réellement maintenue et cible disponible)
    /// sinon position libre. La position libre n'est jamais remplacée.
    /// </summary>
    private ChartPoint ResolveEffectivePoint(Point mouse, Rect plot)
    {
        ChartPoint free = FreePointAt(mouse, plot);
        _manualSnap = null;
        if (_modifiers.IsControlDown && _manual.AcceptsSnap && _windowLoaded > 0)
        {
            _snapPlot = plot;
            var clamped = new Point(
                Math.Clamp(mouse.X, plot.Left, plot.Right),
                Math.Clamp(mouse.Y, plot.Top, plot.Bottom));
            _manualSnap = CandleSnapResolver.Resolve(
                _snapSource,
                clamped,
                free.TimestampNs,
                ChartInteractionMetrics.SnapDistancePx,
                ComputeBodyWidthWindow(),
                _snapTimestampToX,
                _snapPriceToY);
        }
        return _manualSnap?.Point ?? free;
    }

    /// <summary>Recalcule prévisualisation ou déplacement depuis la dernière position souris connue.</summary>
    private void RefreshManualPreview()
    {
        if (!_manual.AcceptsSnap || _manualPointer is not Point pointer || _windowLoaded <= 0)
        {
            if (_manualSnap is not null)
            {
                _manualSnap = null;
                InvalidateVisual();
            }
            return;
        }
        Rect plot = GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));
        if (plot.Width <= 0 || plot.Height <= 0) return;

        ChartPoint effective = ResolveEffectivePoint(pointer, plot);
        if (_manual.IsDragging) _manual.UpdateDrag(effective);
        else if (_manual.State == ManualDrawingState.DrawingLineAwaitingSecondPoint)
            _manual.SetPreview(effective);
        InvalidateVisual();
    }

    private void OnManualChanged()
    {
        bool active = _manual.IsDrawing;
        if (!active) Cursor = null;
        InvalidateVisual();
        if (active != _manualToolWasActive)
        {
            _manualToolWasActive = active;
            ManualToolStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // =========================
    // Souris
    // =========================
    private bool TryHandleManualCancelOnRightPress(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed || !_manual.IsInteracting)
            return false;
        _suppressContextMenu = true;   // le relâchement ne doit pas ouvrir de menu
        CancelManualInteraction();
        e.Handled = true;
        return true;
    }

    /// <summary>Clic gauche pendant le dessin : valide le point suivant.</summary>
    private bool TryHandleManualDrawingPress(PointerPressedEventArgs e, Point p, Rect plot)
    {
        if (!_manual.IsDrawing || !plot.Contains(p)) return false;

        _modifiers.SyncFromModifiers(e.KeyModifiers);
        _manualPointer = p;
        ChartPoint effective = ResolveEffectivePoint(p, plot);
        ManualLine? created = _manual.CommitPoint(effective, CurrentDataTimestampNs());
        _manualSnap = null;
        if (_manual.IsDrawing) RefreshManualPreview();
        InvalidateVisual();
        Focus();
        e.Handled = true;
        return true;
    }

    /// <summary>Hors dessin : sélection, désélection ou saisie d'un point de contrôle.</summary>
    private bool TryHandleManualSelectionPress(PointerPressedEventArgs e, Point p, Rect plot)
    {
        if (_manual.IsInteracting || !plot.Contains(p)) return false;

        ManualDrawingHit hit = _manual.HitTest(p, pt => ManualToPixel(pt, plot));
        if (hit.IsControlPoint && _manual.BeginDrag(hit.Line!, hit.ControlPoint))
        {
            _modifiers.SyncFromModifiers(e.KeyModifiers);
            _manualPointer = p;
            e.Pointer.Capture(this);
            Focus();
            RefreshManualPreview();
            e.Handled = true;
            return true;
        }
        if (hit.Line is not null)
        {
            _manual.Select(hit.Line);
            Focus();
            e.Handled = true;
            return true;
        }
        if (_manual.Selected is not null) _manual.Select(null);
        return false;   // zone vide : le déplacement du graphique reste disponible
    }

    private bool TryHandleManualMove(PointerEventArgs e, Point p, Rect plot)
    {
        if (!_manual.AcceptsSnap) return false;
        _modifiers.SyncFromModifiers(e.KeyModifiers);
        _manualPointer = p;
        RefreshManualPreview();
        Cursor = _manual.IsDrawing && plot.Contains(p) ? DrawingCursor : null;
        return _manual.IsDragging;
    }

    private bool TryHandleManualRelease(PointerReleasedEventArgs e, Point p)
    {
        if (!_manual.IsDragging) return false;
        _modifiers.SyncFromModifiers(e.KeyModifiers);
        _manualPointer = p;
        RefreshManualPreview();
        _manual.EndDrag();
        _manualSnap = null;
        InvalidateVisual();
        return true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_manual.IsDragging) _manual.CancelDrag();
        _manualSnap = null;
    }

    private void HandleManualPointerExited()
    {
        _manualPointer = null;
        if (_manualSnap is not null) _manualSnap = null;
        if (_manual.IsDrawing) Cursor = null;
    }

    // =========================
    // Menu contextuel
    // =========================
    private void OnManualContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_suppressContextMenu || _manual.IsInteracting)
        {
            _suppressContextMenu = false;
            e.Handled = true;
            return;
        }
        if (e.TryGetPosition(this, out Point p))
        {
            Rect plot = GetPlotRect(new Rect(0, 0, Bounds.Width, Bounds.Height));
            if (plot.Contains(p))
            {
                ManualDrawingHit hit = _manual.HitTest(p, pt => ManualToPixel(pt, plot));
                if (hit.Line is not null)
                {
                    _manual.Select(hit.Line);
                    ShowManualLineMenu(hit.Line);
                    e.Handled = true;
                    return;
                }
            }
        }
    }

    private static readonly Color[] MenuColors =
    {
        Color.FromRgb(0x4D, 0xA3, 0xFF), Color.FromRgb(0xFF, 0xFF, 0xFF),
        Color.FromRgb(0xF5, 0xC5, 0x42), Color.FromRgb(0xFF, 0x8A, 0x3D),
        Color.FromRgb(0xFF, 0x5C, 0x5C), Color.FromRgb(0x3D, 0xD6, 0x8C),
        Color.FromRgb(0xB3, 0x7B, 0xFF), Color.FromRgb(0x9A, 0xA5, 0xB1)
    };

    private void ShowManualLineMenu(ManualLine line)
    {
        var menu = new ContextMenu();
        menu.Classes.Add("chart-context");

        var styleItem = new MenuItem { Header = "Line style" };
        foreach (ManualLineDash dash in Enum.GetValues<ManualLineDash>())
        {
            ManualLineDash value = dash;
            var item = new MenuItem
            {
                Header = MenuPreview(line.Appearance.Color, 2, value, value.ToString(), line.Appearance.Dash == value)
            };
            item.Click += (_, _) => _manual.SetAppearance(line, line.Appearance with { Dash = value });
            styleItem.Items.Add(item);
        }
        menu.Items.Add(styleItem);

        var colorItem = new MenuItem { Header = "Color" };
        foreach (Color color in MenuColors)
        {
            Color value = color;
            var swatch = new Border
            {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(value),
                BorderThickness = new Thickness(line.Appearance.Color == value ? 2 : 0),
                BorderBrush = Brushes.White
            };
            var item = new MenuItem { Header = swatch };
            item.Click += (_, _) => _manual.SetAppearance(line, line.Appearance with { Color = value });
            colorItem.Items.Add(item);
        }
        var custom = new MenuItem { Header = "Custom…" };
        custom.Click += (_, _) => ShowManualColorPicker(line);
        colorItem.Items.Add(custom);
        menu.Items.Add(colorItem);

        var thicknessItem = new MenuItem { Header = "Thickness" };
        foreach (double thickness in ManualLineAppearance.Thicknesses)
        {
            double value = thickness;
            var item = new MenuItem
            {
                Header = MenuPreview(line.Appearance.Color, value, ManualLineDash.Solid,
                    $"{value:0} px", Math.Abs(line.Appearance.Thickness - value) < 1e-9)
            };
            item.Click += (_, _) => _manual.SetAppearance(line, line.Appearance with { Thickness = value });
            thicknessItem.Items.Add(item);
        }
        menu.Items.Add(thicknessItem);

        menu.Items.Add(new Separator());
        var delete = new MenuItem { Header = "Delete" };
        delete.Click += (_, _) => DeleteSelectedManualObject(line);
        menu.Items.Add(delete);

        Test_LastManualMenu = menu;
        menu.Open(this);
    }

    private static Control MenuPreview(
        Color color, double thickness, ManualLineDash dash, string text, bool current)
    {
        var line = new Line
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(34, 0),
            Stroke = new SolidColorBrush(color), StrokeThickness = thickness,
            StrokeDashArray = dash switch
            {
                ManualLineDash.Dashed => new Avalonia.Collections.AvaloniaList<double> { 4, 3 },
                ManualLineDash.Dotted => new Avalonia.Collections.AvaloniaList<double> { 1, 2 },
                _ => null
            },
            VerticalAlignment = VerticalAlignment.Center
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children =
            {
                line,
                new TextBlock { Text = current ? $"{text}  ✓" : text, VerticalAlignment = VerticalAlignment.Center }
            }
        };
    }

    private void ShowManualColorPicker(ManualLine line)
    {
        var view = new ColorView { Color = line.Appearance.Color, IsAlphaVisible = false, Width = 280 };
        view.ColorChanged += (_, args) =>
            _manual.SetAppearance(line, line.Appearance with { Color = Color.FromRgb(args.NewColor.R, args.NewColor.G, args.NewColor.B) });
        var flyout = new Flyout { Content = view, Placement = PlacementMode.Pointer };
        flyout.ShowAt(this);
    }

    /// <summary>Point d'entrée unique de suppression (touche Suppr et menu).</summary>
    private bool DeleteSelectedManualObject(ManualLine? line = null)
    {
        bool deleted = line is null ? _manual.DeleteSelected() : _manual.Delete(line);
        if (deleted) InvalidateVisual();
        return deleted;
    }

    // =========================
    // Clavier (niveau fenêtre : CTRL doit être suivi même sans focus sur le graphique)
    // =========================
    private void AttachManualKeyHost()
    {
        TopLevel? host = TopLevel.GetTopLevel(this);
        if (ReferenceEquals(host, _manualKeyHost)) return;
        DetachManualKeyHost();
        if (host is null) return;
        _manualKeyHost = host;
        host.AddHandler(KeyDownEvent, OnManualKeyDownTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        host.AddHandler(KeyUpEvent, OnManualKeyUpTunnel, RoutingStrategies.Tunnel, handledEventsToo: true);
        host.AddHandler(KeyDownEvent, OnManualKeyDownBubble, RoutingStrategies.Bubble);
        if (host is WindowBase window) window.Deactivated += OnManualHostDeactivated;
    }

    private void DetachManualKeyHost()
    {
        if (_manualKeyHost is null) return;
        _manualKeyHost.RemoveHandler(KeyDownEvent, OnManualKeyDownTunnel);
        _manualKeyHost.RemoveHandler(KeyUpEvent, OnManualKeyUpTunnel);
        _manualKeyHost.RemoveHandler(KeyDownEvent, OnManualKeyDownBubble);
        if (_manualKeyHost is WindowBase window) window.Deactivated -= OnManualHostDeactivated;
        _manualKeyHost = null;
    }

    private void OnManualKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        if (_modifiers.OnKeyDown(e.Key, e.KeyModifiers)) OnControlStateChanged();
    }

    private void OnManualKeyUpTunnel(object? sender, KeyEventArgs e)
    {
        if (_modifiers.OnKeyUp(e.Key, e.KeyModifiers)) OnControlStateChanged();
    }

    /// <summary>CTRL pressée/relâchée : actualisation immédiate, sans mouvement de souris.</summary>
    private void OnControlStateChanged()
    {
        if (_manual.AcceptsSnap) RefreshManualPreview();
        else if (_manualSnap is not null)
        {
            _manualSnap = null;
            InvalidateVisual();
        }
    }

    private void OnManualKeyDownBubble(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _manual.IsInteracting)
        {
            CancelManualInteraction();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && _manual.Selected is not null &&
                 TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not TextBox)
        {
            if (DeleteSelectedManualObject()) e.Handled = true;
        }
    }

    /// <summary>Perte de focus : plus aucun état d'accroche ni de déplacement obsolète.</summary>
    private void OnManualHostDeactivated(object? sender, EventArgs e)
    {
        _modifiers.Reset();
        if (_manual.IsDragging) _manual.CancelDrag();
        _manualSnap = null;
        if (_manual.AcceptsSnap) RefreshManualPreview();
        else InvalidateVisual();
    }

    // =========================
    // Rendu (représente l'état, ne le modifie pas)
    // =========================
    private Pen ManualPen(ManualLineAppearance appearance)
    {
        if (_manualPens.TryGetValue(appearance, out Pen? pen)) return pen;
        DashStyle? dash = appearance.Dash switch
        {
            ManualLineDash.Dashed => new DashStyle(new double[] { 4, 3 }, 0),
            ManualLineDash.Dotted => new DashStyle(new double[] { 1, 2.5 }, 0),
            _ => null
        };
        pen = new Pen(new SolidColorBrush(appearance.Color), appearance.Thickness, dash,
            appearance.Dash == ManualLineDash.Dotted ? PenLineCap.Round : PenLineCap.Flat);
        _manualPens[appearance] = pen;
        return pen;
    }

    private void DrawManualDrawings(DrawingContext ctx, Rect plot)
    {
        IReadOnlyList<ManualLine> lines = _manual.Lines;
        for (int i = 0; i < lines.Count; i++)
        {
            ManualLine line = lines[i];
            Point a = ManualToPixel(line.First, plot);
            Point b = ManualToPixel(line.Second, plot);
            if (ReferenceEquals(line, _manual.Selected))
            {
                Color c = line.Appearance.Color;
                ctx.DrawLine(
                    new Pen(new SolidColorBrush(Color.FromArgb(70, c.R, c.G, c.B)),
                        line.Appearance.Thickness + 6),
                    a, b);
            }
            ctx.DrawLine(ManualPen(line.Appearance), a, b);
        }

        if (_manual.Selected is { } selected)
        {
            DrawControlPoint(ctx, ManualToPixel(selected.First, plot), selected.Appearance.Color);
            DrawControlPoint(ctx, ManualToPixel(selected.Second, plot), selected.Appearance.Color);
        }

        if (_manual.PendingFirst is ChartPoint first)
        {
            Point a = ManualToPixel(first, plot);
            if (_manual.Preview is ChartPoint preview)
                ctx.DrawLine(ManualPen(ManualLineAppearance.Default), a, ManualToPixel(preview, plot));
            DrawControlPoint(ctx, a, ManualLineAppearance.Default.Color);
        }

        if (_manualSnap is CandleSnapHit snap && _modifiers.IsControlDown && _manual.AcceptsSnap)
            DrawSnapIndicator(ctx, snap);
    }

    private static void DrawControlPoint(DrawingContext ctx, Point center, Color color)
    {
        ctx.DrawEllipse(
            new SolidColorBrush(Colors.White),
            new Pen(new SolidColorBrush(color), 2),
            center,
            ChartInteractionMetrics.ControlPointDrawRadiusPx,
            ChartInteractionMetrics.ControlPointDrawRadiusPx);
    }

    private static readonly Pen SnapPen = new(new SolidColorBrush(Color.FromRgb(0xFF, 0xD1, 0x4D)), 2);

    private static void DrawSnapIndicator(DrawingContext ctx, CandleSnapHit snap)
    {
        if (snap.IsBodyBorder)
        {
            ctx.DrawLine(SnapPen, new Point(snap.BodyLeft, snap.Anchor.Y), new Point(snap.BodyRight, snap.Anchor.Y));
        }
        else
        {
            ctx.DrawEllipse(null, SnapPen, snap.Anchor, 6, 6);
        }
    }
}
