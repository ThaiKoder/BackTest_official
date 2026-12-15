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
    DrawingAwaitingFirstPoint,
    DrawingAwaitingSecondPoint,
    Dragging
}

internal readonly record struct ManualDrawingHit(ManualObject? Object, int ControlPoint)
{
    public static readonly ManualDrawingHit None = new(null, -1);
    public bool IsControlPoint => Object is not null && ControlPoint >= 0;
}

/// <summary>
/// Cycle de vie commun à tous les objets manuels : outil actif, création en
/// deux points, sélection unique, déplacement d'un point de contrôle,
/// modification du style, suppression et hit-testing. Ne connaît ni le rendu ni
/// les événements Avalonia ; les conversions de coordonnées lui sont fournies.
/// La géométrie propre à chaque type est portée par <see cref="ManualObject"/>.
/// </summary>
internal sealed class ManualDrawingController
{
    private readonly Dictionary<string, List<ManualObject>> _byContext = new(StringComparer.Ordinal);
    private List<ManualObject> _objects = new();
    private IManualDrag? _drag;

    public event Action? Changed;

    public string ContextKey { get; private set; } = string.Empty;
    public ManualDrawingState State { get; private set; } = ManualDrawingState.Idle;
    public ManualDrawingKind? ActiveTool { get; private set; }
    public ManualObject? Selected { get; private set; }
    public ChartPoint? PendingFirst { get; private set; }
    public ChartPoint? Preview { get; private set; }

    /// <summary>Objet en cours de création (hors collection) ; devient l'objet définitif au second point.</summary>
    public ManualObject? PreviewObject { get; private set; }

    public int DraggedControlPoint { get; private set; } = -1;

    public IReadOnlyList<ManualObject> Objects => _objects;

    public bool IsDrawing => State is ManualDrawingState.DrawingAwaitingFirstPoint
        or ManualDrawingState.DrawingAwaitingSecondPoint;
    public bool IsDragging => State == ManualDrawingState.Dragging;
    public bool IsInteracting => State != ManualDrawingState.Idle;

    /// <summary>Vrai si un point en cours de création/déplacement peut s'accrocher.</summary>
    public bool AcceptsSnap => IsDrawing || IsDragging;

    /// <summary>
    /// Change le contexte de données. Les états temporaires sont annulés ; les
    /// objets des autres contextes sont conservés mais ne sont plus exposés.
    /// </summary>
    public bool SetContext(string contextKey)
    {
        if (string.Equals(ContextKey, contextKey, StringComparison.Ordinal)) return false;
        CancelInteraction();
        Selected = null;
        if (!_byContext.TryGetValue(contextKey, out List<ManualObject>? objects))
        {
            objects = new List<ManualObject>();
            _byContext[contextKey] = objects;
        }
        _objects = objects;
        ContextKey = contextKey;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Active un outil ; tout dessin ou déplacement précédent est proprement abandonné.</summary>
    public bool ActivateTool(ManualDrawingKind kind)
    {
        if (IsDragging) CancelDrag();
        PendingFirst = null;
        Preview = null;
        PreviewObject = null;
        Selected = null;
        ActiveTool = kind;
        State = ManualDrawingState.DrawingAwaitingFirstPoint;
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
        PreviewObject = null;
        ActiveTool = null;
        State = ManualDrawingState.Idle;
        Changed?.Invoke();
        return true;
    }

    public void SetPreview(ChartPoint? point)
    {
        if (Preview == point) return;
        Preview = point;
        if (point is ChartPoint p && PendingFirst is ChartPoint first) PreviewObject?.Reshape(first, p);
        Changed?.Invoke();
    }

    /// <summary>
    /// Valide un point. Au premier point : mémorise. Au second : finalise l'objet,
    /// le sélectionne et quitte l'outil. Un second point qui donnerait une géométrie
    /// invalide pour ce type d'outil est ignoré.
    /// </summary>
    public ManualObject? CommitPoint(ChartPoint point, long dataTimestampNs)
    {
        switch (State)
        {
            case ManualDrawingState.DrawingAwaitingFirstPoint:
                PendingFirst = point;
                Preview = point;
                PreviewObject = ManualObjectFactory.Create(ActiveTool!.Value, ContextKey, point, point);
                State = ManualDrawingState.DrawingAwaitingSecondPoint;
                Changed?.Invoke();
                return null;
            case ManualDrawingState.DrawingAwaitingSecondPoint:
                if (PendingFirst is not ChartPoint first || PreviewObject is null ||
                    !ManualObjectFactory.AreValidPoints(ActiveTool!.Value, first, point))
                    return null;
                ManualObject created = PreviewObject;
                created.Reshape(first, point);
                created.CreatedAtDataTimestampNs = dataTimestampNs;
                _objects.Add(created);
                Selected = created;
                PendingFirst = null;
                Preview = null;
                PreviewObject = null;
                ActiveTool = null;
                State = ManualDrawingState.Idle;
                Changed?.Invoke();
                return created;
            default:
                return null;
        }
    }

    public void Select(ManualObject? obj)
    {
        if (ReferenceEquals(Selected, obj)) return;
        Selected = obj;
        Changed?.Invoke();
    }

    public bool BeginDrag(ManualObject obj, int controlPoint)
    {
        if (State != ManualDrawingState.Idle || controlPoint < 0 || controlPoint >= obj.ControlPointCount ||
            !_objects.Contains(obj))
            return false;
        Selected = obj;
        _drag = obj.BeginDrag(controlPoint);
        DraggedControlPoint = controlPoint;
        State = ManualDrawingState.Dragging;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Déplace uniquement le point saisi ; l'identité de l'objet est conservée.</summary>
    public bool UpdateDrag(ChartPoint point)
    {
        if (!IsDragging || _drag is null) return false;
        _drag.Move(point);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Valide le déplacement ; une géométrie dégénérée est refusée et l'origine restaurée.</summary>
    public bool EndDrag()
    {
        if (!IsDragging) return false;
        if (Selected is { IsGeometryValid: false }) _drag?.Cancel();
        ClearDrag();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Restaure la position d'origine (perte de capture, changement de contexte).</summary>
    public bool CancelDrag()
    {
        if (!IsDragging) return false;
        _drag?.Cancel();
        ClearDrag();
        Changed?.Invoke();
        return true;
    }

    private void ClearDrag()
    {
        _drag = null;
        DraggedControlPoint = -1;
        State = ManualDrawingState.Idle;
    }

    // Les trois modifications de style suivent le même chemin : l'objet doit appartenir
    // au contexte actif et posséder la capacité correspondante.
    public bool SetStroke(ManualObject obj, ManualStroke stroke) =>
        obj is IManualStroked s && Owns(obj) && s.Stroke != stroke && Apply(() => s.Stroke = stroke);

    public bool SetFill(ManualObject obj, ManualFill fill) =>
        obj is IManualFilled s && Owns(obj) && s.Fill != fill && Apply(() => s.Fill = fill);

    public bool SetText(ManualObject obj, ManualText text) =>
        obj is IManualLabeled s && Owns(obj) && s.Text != text && Apply(() => s.Text = text);

    private bool Owns(ManualObject obj) => _objects.Contains(obj);

    private bool Apply(Action change)
    {
        change();
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Mécanisme unique de suppression (touche Suppr et menu). Refuse tout
    /// objet qui n'est pas d'origine manuelle ou qui n'appartient pas au contexte actif.
    /// </summary>
    public bool Delete(ManualObject? obj)
    {
        if (obj is null || obj.Origin != ChartObjectOrigin.Manual) return false;
        if (IsInteracting) return false;
        if (!_objects.Remove(obj)) return false;
        if (ReferenceEquals(Selected, obj)) Selected = null;
        Changed?.Invoke();
        return true;
    }

    public bool DeleteSelected() => Delete(Selected);

    /// <summary>
    /// Priorité : points de contrôle de l'objet sélectionné, puis traits (du plus
    /// récent au plus ancien), puis surfaces intérieures. Une surface n'empêche
    /// donc jamais de toucher un trait qu'elle contient.
    /// </summary>
    public ManualDrawingHit HitTest(Point pixel, Func<ChartPoint, Point> toPixel)
    {
        if (Selected is { } selected)
        {
            double r = ChartInteractionMetrics.ControlPointHitRadiusPx;
            int best = -1;
            double bestDistance = r;
            for (int i = 0; i < selected.ControlPointCount; i++)
            {
                double d = Distance(pixel, toPixel(selected.ControlPoint(i)));
                if (d <= bestDistance)
                {
                    best = i;
                    bestDistance = d;
                }
            }
            if (best >= 0) return new ManualDrawingHit(selected, best);
        }

        ManualObject? interior = null;
        for (int i = _objects.Count - 1; i >= 0; i--)
        {
            ManualHitKind kind = _objects[i].HitTest(pixel, toPixel);
            if (kind == ManualHitKind.Stroke) return new ManualDrawingHit(_objects[i], -1);
            if (kind == ManualHitKind.Interior) interior ??= _objects[i];
        }
        return interior is null ? ManualDrawingHit.None : new ManualDrawingHit(interior, -1);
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
