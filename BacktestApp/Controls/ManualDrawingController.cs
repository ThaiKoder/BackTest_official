using Avalonia;
using Avalonia.Input;
using System;
using System.Collections.Generic;

namespace BacktestApp.Controls;

/// <summary>
/// Distances d'interaction en pixels indépendants de la densité, distinctes par
/// fonction. Partagées par tous les outils de dessin manuels.
/// </summary>
internal static class ChartInteractionMetrics
{
    /// <summary>Tolérance de sélection d'un objet (distance au segment affiché).</summary>
    public const double ObjectHitTolerancePx = 6;

    /// <summary>Rayon de saisie d'un point de contrôle.</summary>
    public const double ControlPointHitRadiusPx = 9;

    /// <summary>Rayon visuel d'un point de contrôle.</summary>
    public const double ControlPointDrawRadiusPx = 5;

    /// <summary>Distance d'accroche magnétique aux caractéristiques des bougies (CTRL).</summary>
    public const double SnapDistancePx = 14;
}

/// <summary>
/// Suit l'état des touches CTRL gauche/droite. Les événements clavier
/// alimentent l'état, mais chaque événement souris le recale sur les
/// modificateurs réels, et toute perte de focus le réinitialise.
/// </summary>
internal sealed class ChartModifierTracker
{
    private bool _left;
    private bool _right;

    public bool IsControlDown => _left || _right;

    /// <summary>Retourne vrai si l'état effectif de CTRL a changé.</summary>
    public bool OnKeyDown(Key key, KeyModifiers modifiers)
    {
        bool before = IsControlDown;
        if (key == Key.LeftCtrl) _left = true;
        else if (key == Key.RightCtrl) _right = true;
        else SyncFromModifiers(modifiers);
        return before != IsControlDown;
    }

    public bool OnKeyUp(Key key, KeyModifiers modifiers)
    {
        bool before = IsControlDown;
        if (key == Key.LeftCtrl) _left = false;
        else if (key == Key.RightCtrl) _right = false;
        else SyncFromModifiers(modifiers);
        // Les modificateurs d'un KeyUp CTRL peuvent encore contenir CTRL
        // lorsque l'autre touche est maintenue : on ne les relit pas ici.
        return before != IsControlDown;
    }

    /// <summary>Recale sur l'état réel fourni par un événement souris.</summary>
    public bool SyncFromModifiers(KeyModifiers modifiers)
    {
        bool before = IsControlDown;
        if (!modifiers.HasFlag(KeyModifiers.Control))
        {
            _left = false;
            _right = false;
        }
        else if (!_left && !_right)
        {
            _left = true;
        }
        return before != IsControlDown;
    }

    public bool Reset()
    {
        bool before = IsControlDown;
        _left = false;
        _right = false;
        return before;
    }
}

internal enum ManualDrawingState
{
    Idle,
    DrawingLineAwaitingFirstPoint,
    DrawingLineAwaitingSecondPoint,
    DraggingFirstPoint,
    DraggingSecondPoint
}

internal readonly record struct ManualDrawingHit(ManualLine? Line, int ControlPoint)
{
    public static readonly ManualDrawingHit None = new(null, -1);
    public bool IsControlPoint => Line is not null && ControlPoint >= 0;
}

/// <summary>
/// Cycle de vie des objets manuels : outil actif, création en deux points,
/// sélection, déplacement des extrémités, suppression et hit-testing. Ne
/// connaît ni le rendu ni les événements Avalonia ; les conversions de
/// coordonnées lui sont fournies. Conçu pour accueillir d'autres outils
/// (Rectangle, RR) sans dupliquer ces mécanismes.
/// </summary>
internal sealed class ManualDrawingController
{
    private readonly Dictionary<string, List<ManualLine>> _byContext = new(StringComparer.Ordinal);
    private List<ManualLine> _lines = new();
    private ChartPoint _dragOrigin;

    public event Action? Changed;

    public string ContextKey { get; private set; } = string.Empty;
    public ManualDrawingState State { get; private set; } = ManualDrawingState.Idle;
    public ManualLine? Selected { get; private set; }
    public ChartPoint? PendingFirst { get; private set; }
    public ChartPoint? Preview { get; private set; }

    public IReadOnlyList<ManualLine> Lines => _lines;

    public bool IsDrawing => State is ManualDrawingState.DrawingLineAwaitingFirstPoint
        or ManualDrawingState.DrawingLineAwaitingSecondPoint;
    public bool IsDragging => State is ManualDrawingState.DraggingFirstPoint
        or ManualDrawingState.DraggingSecondPoint;
    public bool IsInteracting => State != ManualDrawingState.Idle;

    /// <summary>Vrai si un point en cours de création/déplacement peut s'accrocher.</summary>
    public bool AcceptsSnap => IsDrawing || IsDragging;

    public int DraggedEndpoint => State switch
    {
        ManualDrawingState.DraggingFirstPoint => 0,
        ManualDrawingState.DraggingSecondPoint => 1,
        _ => -1
    };

    /// <summary>
    /// Change le contexte de données. Les états temporaires sont annulés ; les
    /// objets des autres contextes sont conservés mais ne sont plus exposés.
    /// </summary>
    public bool SetContext(string contextKey)
    {
        if (string.Equals(ContextKey, contextKey, StringComparison.Ordinal)) return false;
        CancelInteraction();
        Selected = null;
        if (!_byContext.TryGetValue(contextKey, out List<ManualLine>? lines))
        {
            lines = new List<ManualLine>();
            _byContext[contextKey] = lines;
        }
        _lines = lines;
        ContextKey = contextKey;
        Changed?.Invoke();
        return true;
    }

    public bool ActivateLineTool()
    {
        if (IsDragging) CancelDrag();
        PendingFirst = null;
        Preview = null;
        Selected = null;
        State = ManualDrawingState.DrawingLineAwaitingFirstPoint;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Annule le dessin ou le déplacement en cours (aucun objet existant supprimé).</summary>
    public bool CancelInteraction()
    {
        if (State == ManualDrawingState.Idle) return false;
        if (IsDragging) CancelDrag();
        PendingFirst = null;
        Preview = null;
        State = ManualDrawingState.Idle;
        Changed?.Invoke();
        return true;
    }

    public void SetPreview(ChartPoint? point)
    {
        if (Preview == point) return;
        Preview = point;
        Changed?.Invoke();
    }

    /// <summary>
    /// Valide un point. Au premier point : mémorise. Au second : crée la ligne,
    /// la sélectionne et quitte l'outil. Un second point identique au premier est ignoré.
    /// </summary>
    public ManualLine? CommitPoint(ChartPoint point, long dataTimestampNs)
    {
        switch (State)
        {
            case ManualDrawingState.DrawingLineAwaitingFirstPoint:
                PendingFirst = point;
                Preview = point;
                State = ManualDrawingState.DrawingLineAwaitingSecondPoint;
                Changed?.Invoke();
                return null;
            case ManualDrawingState.DrawingLineAwaitingSecondPoint:
                if (PendingFirst is not ChartPoint first || first == point) return null;
                var line = new ManualLine(
                    Guid.NewGuid(), ContextKey, first, point,
                    dataTimestampNs, ManualLineAppearance.Default);
                _lines.Add(line);
                Selected = line;
                PendingFirst = null;
                Preview = null;
                State = ManualDrawingState.Idle;
                Changed?.Invoke();
                return line;
            default:
                return null;
        }
    }

    public void Select(ManualLine? line)
    {
        if (ReferenceEquals(Selected, line)) return;
        Selected = line;
        Changed?.Invoke();
    }

    public bool BeginDrag(ManualLine line, int endpoint)
    {
        if (State != ManualDrawingState.Idle || endpoint is < 0 or > 1 || !_lines.Contains(line))
            return false;
        Selected = line;
        _dragOrigin = endpoint == 0 ? line.First : line.Second;
        State = endpoint == 0
            ? ManualDrawingState.DraggingFirstPoint
            : ManualDrawingState.DraggingSecondPoint;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Déplace uniquement l'extrémité saisie ; l'identité de la ligne est conservée.</summary>
    public bool UpdateDrag(ChartPoint point)
    {
        if (!IsDragging || Selected is null) return false;
        if (State == ManualDrawingState.DraggingFirstPoint)
        {
            if (Selected.First == point) return false;
            Selected.First = point;
        }
        else
        {
            if (Selected.Second == point) return false;
            Selected.Second = point;
        }
        Changed?.Invoke();
        return true;
    }

    public bool EndDrag()
    {
        if (!IsDragging) return false;
        State = ManualDrawingState.Idle;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Restaure la position d'origine (perte de capture, changement de contexte).</summary>
    public bool CancelDrag()
    {
        if (!IsDragging || Selected is null) return false;
        if (State == ManualDrawingState.DraggingFirstPoint) Selected.First = _dragOrigin;
        else Selected.Second = _dragOrigin;
        State = ManualDrawingState.Idle;
        Changed?.Invoke();
        return true;
    }

    public bool SetAppearance(ManualLine line, ManualLineAppearance appearance)
    {
        if (!_lines.Contains(line) || line.Appearance == appearance) return false;
        line.Appearance = appearance;
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Mécanisme unique de suppression (touche Suppr et menu). Refuse tout
    /// objet qui n'est pas d'origine manuelle ou qui n'appartient pas au contexte actif.
    /// </summary>
    public bool Delete(ManualLine? line)
    {
        if (line is null || line.Origin != ChartObjectOrigin.Manual) return false;
        if (IsInteracting) return false;
        if (!_lines.Remove(line)) return false;
        if (ReferenceEquals(Selected, line)) Selected = null;
        Changed?.Invoke();
        return true;
    }

    public bool DeleteSelected() => Delete(Selected);

    /// <summary>
    /// Priorité : points de contrôle de l'objet sélectionné, puis lignes de la
    /// plus récente (au-dessus) à la plus ancienne.
    /// </summary>
    public ManualDrawingHit HitTest(Point pixel, Func<ChartPoint, Point> toPixel)
    {
        if (Selected is { } selected)
        {
            double r = ChartInteractionMetrics.ControlPointHitRadiusPx;
            Point a = toPixel(selected.First);
            Point b = toPixel(selected.Second);
            double da = Distance(pixel, a);
            double db = Distance(pixel, b);
            if (da <= r || db <= r)
                return new ManualDrawingHit(selected, da <= db ? 0 : 1);
        }

        for (int i = _lines.Count - 1; i >= 0; i--)
        {
            ManualLine line = _lines[i];
            double tolerance = Math.Max(
                ChartInteractionMetrics.ObjectHitTolerancePx,
                line.Appearance.Thickness / 2 + 3);
            double d = DistanceToSegment(pixel, toPixel(line.First), toPixel(line.Second));
            if (d <= tolerance) return new ManualDrawingHit(line, -1);
        }
        return ManualDrawingHit.None;
    }

    internal static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    internal static double DistanceToSegment(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        if (len2 <= 1e-12) return Distance(p, a);
        double t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        return Distance(p, new Point(a.X + t * dx, a.Y + t * dy));
    }
}
