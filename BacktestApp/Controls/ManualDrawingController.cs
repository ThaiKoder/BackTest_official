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

internal readonly record struct ManualDrawingHit(
    ManualObject? Object,
    int ControlPoint,
    ManualObjectCommand Command = ManualObjectCommand.None)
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

    /// <summary>Réglages d'instrument et de largeur fournis par le graphique pour créer un RR.</summary>
    public ManualCreationSettings? CreationSettings { get; set; }

    /// <summary>Raison du refus de création du dernier outil (ex. tick size invalide) ; nulle sinon.</summary>
    public string? CreationRefusal { get; private set; }

    /// <summary>Faux si la dernière position de glissement a dû être corrigée par une contrainte métier.</summary>
    public bool LastDragExact { get; private set; } = true;

    /// <summary>Outil actif ne nécessitant qu'un clic (aperçu complet dès l'activation).</summary>
    public bool IsSinglePointTool =>
        ActiveTool is ManualDrawingKind kind && ManualObjectFactory.PointsRequired(kind) == 1;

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
        CreationRefusal = ManualObjectFactory.PointsRequired(kind) == 1 ? SettingsRefusal(kind) : null;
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

    private string? SettingsRefusal(ManualDrawingKind kind) =>
        kind == ManualDrawingKind.RiskReward
            ? CreationSettings?.RiskRewardRefusal ?? (CreationSettings is null ? "RR: instrument unavailable" : null)
            : null;

    public void SetPreview(ChartPoint? point)
    {
        if (IsSinglePointTool && State == ManualDrawingState.DrawingAwaitingFirstPoint)
        {
            // Un seul point : l'aperçu est l'objet complet qui suit la souris (aucune instance permanente).
            Preview = point;
            if (point is ChartPoint hover)
            {
                PreviewObject ??= ManualObjectFactory.Create(ActiveTool!.Value, ContextKey, hover, hover, CreationSettings);
                PreviewObject?.Reshape(hover, hover);
            }
            else PreviewObject = null;
            Changed?.Invoke();
            return;
        }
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
            case ManualDrawingState.DrawingAwaitingFirstPoint when IsSinglePointTool:
            {
                ManualObject? single = PreviewObject ??
                    ManualObjectFactory.Create(ActiveTool!.Value, ContextKey, point, point, CreationSettings);
                if (single is null)
                {
                    CreationRefusal = SettingsRefusal(ActiveTool!.Value);
                    Changed?.Invoke();
                    return null;
                }
                single.Reshape(point, point);
                return Finish(single, dataTimestampNs);
            }
            case ManualDrawingState.DrawingAwaitingFirstPoint:
                PendingFirst = point;
                Preview = point;
                PreviewObject = ManualObjectFactory.Create(ActiveTool!.Value, ContextKey, point, point, CreationSettings);
                State = ManualDrawingState.DrawingAwaitingSecondPoint;
                Changed?.Invoke();
                return null;
            case ManualDrawingState.DrawingAwaitingSecondPoint:
                if (PendingFirst is not ChartPoint first || PreviewObject is null ||
                    !ManualObjectFactory.AreValidPoints(ActiveTool!.Value, first, point))
                    return null;
                ManualObject created = PreviewObject;
                created.Reshape(first, point);
                return Finish(created, dataTimestampNs);
            default:
                return null;
        }
    }

    /// <summary>Finalisation commune à tous les outils : ajout, sélection, sortie de l'outil.</summary>
    private ManualObject Finish(ManualObject created, long dataTimestampNs)
    {
        created.CreatedAtDataTimestampNs = dataTimestampNs;
        _objects.Add(created);
        Selected = created;
        PendingFirst = null;
        Preview = null;
        PreviewObject = null;
        ActiveTool = null;
        CreationRefusal = null;
        State = ManualDrawingState.Idle;
        Changed?.Invoke();
        return created;
    }

    public void Select(ManualObject? obj)
    {
        if (ReferenceEquals(Selected, obj)) return;
        Selected = obj;
        Changed?.Invoke();
    }

    /// <summary>Valeur de <see cref="DraggedControlPoint"/> pendant le déplacement d'un objet entier.</summary>
    public const int MoveHandle = -2;

    public bool IsMoving => IsDragging && DraggedControlPoint == MoveHandle;

    /// <summary>Saisit l'objet entier au point donné : tout objet manuel peut être déplacé.</summary>
    public bool BeginMove(ManualObject obj, ChartPoint grab)
    {
        if (State != ManualDrawingState.Idle || IsLocked(obj) || !_objects.Contains(obj)) return false;
        Selected = obj;
        _drag = obj.BeginMove(grab);
        DraggedControlPoint = MoveHandle;
        LastDragExact = true;
        State = ManualDrawingState.Dragging;
        Changed?.Invoke();
        return true;
    }

    public bool BeginDrag(ManualObject obj, int controlPoint)
    {
        if (State != ManualDrawingState.Idle || controlPoint < 0 || controlPoint >= obj.ControlPointCount ||
            IsLocked(obj) || !_objects.Contains(obj))
            return false;
        Selected = obj;
        _drag = obj.BeginDrag(controlPoint);
        DraggedControlPoint = controlPoint;
        LastDragExact = true;
        State = ManualDrawingState.Dragging;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Déplace uniquement le point saisi ; l'identité de l'objet est conservée.</summary>
    public bool UpdateDrag(ChartPoint point)
    {
        if (!IsDragging || _drag is null) return false;
        LastDragExact = _drag.Move(point);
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

    /// <summary>
    /// Modification métier ou graphique propre à un type (direction, quantité, styles
    /// du RR) : même contrôle de propriété et même notification que les styles communs.
    /// </summary>
    public bool Update<T>(T obj, Action<T> change) where T : ManualObject =>
        Owns(obj) && !IsInteracting && Apply(() => change(obj));

    /// <summary>Verrouille ou déverrouille le ratio d'un RR sans modifier ses niveaux.</summary>
    public bool ToggleRatioLock(ManualRiskReward rr) =>
        Update(rr, r => r.SetRatioLocked(!r.IsRiskRewardLocked));

    /// <summary>Verrouille ou déverrouille un objet verrouillable (aucun effet sur sa géométrie).</summary>
    public bool ToggleLock(ManualObject obj) =>
        obj is IManualLockable lockable && Owns(obj) && !IsInteracting && Apply(() => lockable.IsLocked = !lockable.IsLocked);

    private static bool IsLocked(ManualObject obj) => obj is IManualLockable { IsLocked: true };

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
        // Commandes intégrées (cadenas) : prioritaires lorsqu'elles sont directement ciblées.
        for (int i = _objects.Count - 1; i >= 0; i--)
        {
            ManualObjectCommand command = _objects[i].CommandAt(pixel, toPixel);
            if (command != ManualObjectCommand.None) return new ManualDrawingHit(_objects[i], -1, command);
        }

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
            int body = selected.BodyDragHandle(pixel, toPixel);
            if (body >= 0) return new ManualDrawingHit(selected, body);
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
