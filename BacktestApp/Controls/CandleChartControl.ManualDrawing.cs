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
    private static readonly Cursor HoverCursor = new(StandardCursorType.Hand);

    private readonly ManualDrawingController _manual = new();
    private readonly ChartModifierTracker _modifiers = new();
    private readonly SnapSource _snapSource;
    private readonly ManualObjectRenderer _manualRenderer = new();
    private readonly Func<ChartPoint, Point> _manualToPixel;
    private readonly ManualObjectMenu _manualMenuBuilder;
    private readonly Func<long, double> _snapTimestampToX;
    private readonly Func<long, double> _snapPriceToY;
    private Rect _snapPlot;
    private Point? _manualPointer;       // dernière position libre de la souris
    private CandleSnapHit? _manualSnap;  // point d'accroche ciblé (distinct de la position libre)
    private bool _suppressContextMenu;
    private ManualDrawingKind? _manualActiveTool;
    private TopLevel? _manualKeyHost;

    /// <summary>Levé lorsque l'outil Ligne est activé ou désactivé.</summary>
    public event EventHandler? ManualToolStateChanged;

    internal ManualDrawingKind? ActiveDrawingTool => _manual.ActiveTool;
    public bool IsLineToolActive => _manual.ActiveTool == ManualDrawingKind.Line;
    public bool IsRectangleToolActive => _manual.ActiveTool == ManualDrawingKind.Rectangle;
    public bool IsRiskRewardToolActive => _manual.ActiveTool == ManualDrawingKind.RiskReward;
    public bool IsFibonacciToolActive => _manual.ActiveTool == ManualDrawingKind.Fibonacci;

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

    public void ToggleLineTool() => ToggleDrawingTool(ManualDrawingKind.Line);

    public void ToggleRectangleTool() => ToggleDrawingTool(ManualDrawingKind.Rectangle);

    public void ToggleRiskRewardTool() => ToggleDrawingTool(ManualDrawingKind.RiskReward);

    public void ToggleFibonacciTool() => ToggleDrawingTool(ManualDrawingKind.Fibonacci);

    /// <summary>
    /// Réglages de création du RR : instrument affiché (seul NQ est géré), largeur initiale
    /// de dix intervalles du timeframe affiché (aucune donnée future lue), quantité d'un contrat.
    /// </summary>
    private ManualCreationSettings BuildCreationSettings() => new(
        FuturesInstrument.Nq,
        checked((long)RiskRewardDefaults.WidthInCandles * GetActiveCandleDurationSeconds() *
                MarketData.Core.MarketDataFormat.NanosecondsPerSecond));

    /// <summary>
    /// Active l'outil, ou l'annule s'il est déjà actif. Activer un autre outil
    /// abandonne proprement le dessin de l'ancien (aperçu et accroche compris).
    /// </summary>
    internal void ToggleDrawingTool(ManualDrawingKind kind)
    {
        if (_manual.IsDrawing && _manual.ActiveTool == kind)
        {
            CancelManualInteraction();
            return;
        }
        IsRewindMode = false;
        _manualSnap = null;
        _manual.CreationSettings = BuildCreationSettings();
        _manual.ActivateTool(kind);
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
        if (_modifiers.IsControlDown && _manual.AcceptsSnap && !_manual.IsMoving && _windowLoaded > 0)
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
        if (_manual.IsDragging)
        {
            _manual.UpdateDrag(effective);
            // Une position corrigée par une contrainte financière n'est pas une accroche exacte.
            if (!_manual.LastDragExact) _manualSnap = null;
        }
        else if (_manual.State == ManualDrawingState.DrawingAwaitingSecondPoint || _manual.IsSinglePointTool)
            _manual.SetPreview(effective);
        InvalidateVisual();
    }

    private void OnManualChanged()
    {
        if (!_manual.IsDrawing) Cursor = null;
        InvalidateVisual();
        if (_manual.ActiveTool != _manualActiveTool)
        {
            _manualActiveTool = _manual.ActiveTool;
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
        ManualObject? created = _manual.CommitPoint(effective, CurrentDataTimestampNs());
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
        if (hit.Command == ManualObjectCommand.ToggleRatioLock && hit.Object is ManualRiskReward lockable)
        {
            // Le cadenas ne modifie que le verrouillage : ni sélection, ni déplacement, ni pan.
            _manual.ToggleRatioLock(lockable);
            e.Handled = true;
            return true;
        }
        if (hit.IsControlPoint && _manual.BeginDrag(hit.Object!, hit.ControlPoint))
        {
            _modifiers.SyncFromModifiers(e.KeyModifiers);
            _manualPointer = p;
            e.Pointer.Capture(this);
            Focus();
            RefreshManualPreview();
            e.Handled = true;
            return true;
        }
        if (hit.Object is not null)
        {
            // Sélection puis saisie de l'objet entier : un simple clic ne le déplace pas.
            _manual.Select(hit.Object);
            if (_manual.BeginMove(hit.Object, FreePointAt(p, plot)))
            {
                _modifiers.SyncFromModifiers(e.KeyModifiers);
                _manualPointer = p;
                e.Pointer.Capture(this);
            }
            Focus();
            e.Handled = true;
            return true;
        }
        if (_manual.Selected is not null) _manual.Select(null);
        return false;   // zone vide : le déplacement du graphique reste disponible
    }

    internal string? Test_HoverTooltip { get; private set; }

    /// <summary>
    /// Survol hors interaction : curseur main sur tout objet dessiné (verrouillé ou non, mêmes
    /// priorités de détection que le clic) et infobulle du cadenas du RR.
    /// </summary>
    private void UpdateManualHover(Point p, Rect plot)
    {
        string? tip = null;
        if (!_manual.IsInteracting)
        {
            ManualDrawingHit hit = plot.Contains(p)
                ? _manual.HitTest(p, pt => ManualToPixel(pt, plot))
                : ManualDrawingHit.None;
            Cursor = hit.Object is not null ? HoverCursor : null;
            if (hit is { Command: ManualObjectCommand.ToggleRatioLock, Object: ManualRiskReward rr })
                tip = RiskRewardFormatter.LockTooltip(rr.IsRiskRewardLocked);
        }
        if (tip == Test_HoverTooltip) return;
        Test_HoverTooltip = tip;
        ToolTip.SetTip(this, tip);
    }

    private bool TryHandleManualMove(PointerEventArgs e, Point p, Rect plot)
    {
        UpdateManualHover(p, plot);
        if (!_manual.AcceptsSnap) return false;
        _modifiers.SyncFromModifiers(e.KeyModifiers);
        _manualPointer = p;
        RefreshManualPreview();
        Cursor = _manual.IsDrawing && plot.Contains(p) ? DrawingCursor : _manual.IsDragging ? HoverCursor : null;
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
        if (_manual.IsSinglePointTool && _manual.State == ManualDrawingState.DrawingAwaitingFirstPoint)
            _manual.SetPreview(null);
        if (_manualSnap is not null) _manualSnap = null;
        if (!_manual.IsDragging) Cursor = null;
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
                if (hit.Object is not null)
                {
                    _manual.Select(hit.Object);
                    ShowManualObjectMenu(hit.Object);
                    e.Handled = true;
                    return;
                }
            }
        }
    }

    private void ShowManualObjectMenu(ManualObject obj)
    {
        ContextMenu menu = _manualMenuBuilder.Build(obj);
        Test_LastManualMenu = menu;
        menu.Open(this);
    }

    /// <summary>Point d'entrée unique de suppression (touche Suppr et menu).</summary>
    private bool DeleteSelectedManualObject(ManualObject? obj = null)
    {
        bool deleted = obj is null ? _manual.DeleteSelected() : _manual.Delete(obj);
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
    private void DrawManualDrawings(DrawingContext ctx, Rect plot)
    {
        _snapPlot = plot;
        _manualRenderer.Draw(
            ctx, _manual, _manualToPixel, _manualSnap,
            _modifiers.IsControlDown && _manual.AcceptsSnap,
            plot);
    }
}
