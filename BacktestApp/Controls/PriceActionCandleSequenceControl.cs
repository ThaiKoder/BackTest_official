using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Controls;

internal sealed class PriceActionCandleSequenceControl : Control
{
    internal const double CandleSpacing = 58;
    internal const double BodyWidth = 24;
    internal const double HitRadius = 8;
    private const double PlotTop = 26;
    internal const double PlotHeight = 116;
    private const double AnnotationMargin = 6;
    private const string PresetId = "source.candle.sequence";

    private readonly List<CandleGeometry> _geometries = [];
    private readonly MenuItem _previousCandleCountMenuItem;
    private readonly MenuItem _settingsMenuItem;
    private HitTarget? _hovered;
    private Guid? _contextCandleId;
    private CandleSequencePreview _sequence = CandleSequencePreview.Create();
    private bool _isPreviousCandleCountMenuEnabled;
    private bool _isSettingsMenuEnabled = true;

    internal bool IsInteractionEnabled { get; set; } = true;
    internal bool IsPreviousCandleCountMenuEnabled
    {
        get => _isPreviousCandleCountMenuEnabled;
        set
        {
            _isPreviousCandleCountMenuEnabled = value;
            UpdateContextMenuItems();
        }
    }
    internal bool IsSettingsMenuEnabled
    {
        get => _isSettingsMenuEnabled;
        set
        {
            _isSettingsMenuEnabled = value;
            UpdateContextMenuItems();
        }
    }

    internal event EventHandler<CandleZoneSelection>? ZoneClicked;
    internal event EventHandler? PreviousCandleCountRequested;
    internal event EventHandler<Guid>? SettingsRequested;

    internal CandleSequencePreview Sequence
    {
        get => _sequence;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!value.IsValid)
            {
                throw new ArgumentException("The candle sequence is invalid.", nameof(value));
            }
            _sequence = value;
            Width = Math.Max(220, 32 + value.Candles.Count * CandleSpacing);
            _hovered = null;
            _contextCandleId = null;
            Cursor = new Cursor(StandardCursorType.Arrow);
            RebuildGeometry();
            Height = 178;
            InvalidateVisual();
        }
    }

    internal IReadOnlyList<CandlePreviewGeometrySnapshot> Test_Geometries =>
        _geometries.Select(item => new CandlePreviewGeometrySnapshot(
            item.Candle.Id,
            item.Candle.BarsAgo,
            item.CenterX,
            item.HighY,
            item.LowY,
            item.BodyTopY,
            item.BodyBottomY)).ToArray();
    internal CandleInteractionZone? Test_HoveredZone => _hovered?.Zone;
    internal IReadOnlyList<(Guid CandleId, string Label, bool IsAbove)> Test_Annotations =>
        _geometries
            .Where(item => item.Candle.IsExplicitlyModified)
            .Select(item => (
                item.Candle.Id,
                item.Candle.ReferenceLabel,
                item.Candle.Direction == CandleDirectionConstraint.Bearish))
            .ToArray();

    internal void Test_RebuildGeometry() => RebuildGeometry();

    internal CandleZoneSelection? Test_Hit(double x, double y) =>
        FindTarget(new Point(x, y)) is { } hit ? CreateSelection(hit) : null;
    internal static Color Test_Color(CandleDirectionConstraint direction) => ColorFor(direction);

    public PriceActionCandleSequenceControl()
    {
        ClipToBounds = false;
        Cursor = new Cursor(StandardCursorType.Arrow);
        _previousCandleCountMenuItem = new MenuItem
        {
            Header = "Nombre de bougies précédentes…"
        };
        _previousCandleCountMenuItem.Click += (_, _) =>
            PreviousCandleCountRequested?.Invoke(this, EventArgs.Empty);
        _settingsMenuItem = new MenuItem { Header = "Paramètres" };
        _settingsMenuItem.Click += (_, _) =>
        {
            if (_contextCandleId is Guid id)
            {
                ContextMenu?.Close();
                SettingsRequested?.Invoke(this, id);
            }
        };
        // OnPointerPressed opens the menu only for a hit candle.
        ContextRequested += (_, e) =>
        {
            if (IsPreviousCandleCountMenuEnabled)
            {
                e.Handled = true;
            }
        };
        ContextMenu = new ContextMenu();
        UpdateContextMenuItems();
        Sequence = _sequence;
    }

    internal void AddConditionMenu(Action<Guid> create)
    {
        MenuItem Command(string label)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) =>
            {
                if (_contextCandleId is Guid id)
                {
                    ContextMenu?.Close();
                    create(id);
                }
            };
            return item;
        }
        ContextMenu!.ItemsSource = ContextMenu.Items.OfType<MenuItem>()
            .Append(Command("Ajouter une comparaison…"))
            .Append(Command("Ajouter un filtre…")).ToArray();
    }

    private void UpdateContextMenuItems()
    {
        if (ContextMenu is null ||
            _previousCandleCountMenuItem is null ||
            _settingsMenuItem is null)
        {
            return;
        }

        ContextMenu.ItemsSource = new[]
            {
                _previousCandleCountMenuItem,
                _settingsMenuItem
            }
            .Where(item => item == _previousCandleCountMenuItem
                ? IsPreviousCandleCountMenuEnabled
                : IsSettingsMenuEnabled)
            .ToArray();
    }

    internal Point ProjectLevel(double offsetFromN, decimal price)
    {
        var scale = CandlePreviewPriceScale.FromCandles(_sequence.Candles);
        return new Point(_geometries[^1].CenterX + offsetFromN * CandleSpacing,
            scale.PriceToY(price, PlotTop, PlotHeight));
    }

    private bool _showAnchors;
    private CandleZoneSelection? _anchor;

    internal void ShowAnchorTargets(bool visible, CandleZoneSelection? anchor)
    {
        if (_showAnchors == visible && _anchor == anchor) return;
        _showAnchors = visible;
        _anchor = anchor;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        // Include the tolerance around the thin wicks in Avalonia's hit test.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        foreach (CandleGeometry geometry in _geometries)
        {
            DrawCandle(context, geometry);
        }
    }

    private void RebuildGeometry()
    {
        _geometries.Clear();
        CandlePreviewPriceScale scale = CandlePreviewPriceScale.FromCandles(_sequence.Candles);
        for (int index = 0; index < _sequence.Candles.Count; index++)
        {
            CandlePreviewConfiguration candle = _sequence.Candles[index];
            double x = 28 + index * CandleSpacing;
            double highY = scale.PriceToY(candle.High, PlotTop, PlotHeight);
            double lowY = scale.PriceToY(candle.Low, PlotTop, PlotHeight);
            double openY = scale.PriceToY(candle.Open, PlotTop, PlotHeight);
            double closeY = scale.PriceToY(candle.Close, PlotTop, PlotHeight);
            double topY = Math.Min(openY, closeY);
            double bottomY = Math.Max(openY, closeY);
            var geometry = new CandleGeometry(
                candle, x, highY, lowY, topY, bottomY,
                new Rect(x - BodyWidth / 2, topY, BodyWidth, bottomY - topY));
            _geometries.Add(geometry);
        }
    }

    private void DrawCandle(DrawingContext context, CandleGeometry geometry)
    {
        Color color = ColorFor(geometry.Candle.Direction);
        var brush = new SolidColorBrush(ChartPalette.WithAlpha(100, color));
        var normalPen = new Pen(new SolidColorBrush(color), 1.5);
        context.DrawLine(normalPen,
            new Point(geometry.CenterX, geometry.HighY),
            new Point(geometry.CenterX, geometry.LowY));
        if (geometry.Body.Height == 0)
        {
            context.DrawLine(normalPen, geometry.Body.TopLeft, geometry.Body.TopRight);
        }
        else
        {
            context.DrawRectangle(brush, normalPen, geometry.Body);
        }

        if (_showAnchors)
        {
            void Target(CandleInteractionZone zone, double y)
            {
                bool selected = _anchor?.CandleId == geometry.Candle.Id &&
                    _anchor.EquivalentCandidates.Contains(geometry.Candle.Resolve(zone));
                bool hot = _hovered?.Geometry == geometry && _hovered.Zone == zone;
                double radius = selected ? 5 : hot ? 4 : 3;
                context.DrawEllipse(selected ? Brushes.Gold : hot ? Brushes.White : Brushes.MidnightBlue,
                    new Pen(selected ? Brushes.MidnightBlue : Brushes.Gold, 1.5),
                    new Point(geometry.CenterX, y), radius, radius);
            }
            Target(CandleInteractionZone.High, geometry.HighY);
            Target(CandleInteractionZone.Low, geometry.LowY);
            Target(CandleInteractionZone.BodyTop, geometry.BodyTopY);
            Target(CandleInteractionZone.BodyBottom, geometry.BodyBottomY);
        }
        else if (_hovered is { } hovered && hovered.Geometry.Candle.Id == geometry.Candle.Id)
        {
            if (hovered.Zone is CandleInteractionZone.High or CandleInteractionZone.Low)
            {
                double y = hovered.Zone == CandleInteractionZone.High
                    ? geometry.HighY
                    : geometry.LowY;
                context.DrawEllipse(
                    new SolidColorBrush(ChartPalette.Background),
                    new Pen(new SolidColorBrush(color), 2),
                    new Point(geometry.CenterX, y),
                    4,
                    4);
            }
            else
            {
                double y = hovered.Zone == CandleInteractionZone.BodyTop
                    ? geometry.BodyTopY
                    : geometry.BodyBottomY;
                context.DrawLine(
                    new Pen(new SolidColorBrush(color), 3),
                    new Point(geometry.Body.Left, y),
                    new Point(geometry.Body.Right, y));
            }
        }

        if (geometry.Candle.IsExplicitlyModified)
        {
            var text = new FormattedText(
                geometry.Candle.ReferenceLabel,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Inter"),
                10,
                new SolidColorBrush(ChartPalette.Text));
            double y = geometry.Candle.Direction == CandleDirectionConstraint.Bearish
                ? geometry.HighY - AnnotationMargin - text.Height
                : geometry.LowY + AnnotationMargin;
            context.DrawText(text, new Point(geometry.CenterX - text.Width / 2, y));
        }
    }

    private static Color ColorFor(CandleDirectionConstraint direction) => direction switch
    {
        CandleDirectionConstraint.Bullish => ChartPalette.Positive,
        CandleDirectionConstraint.Bearish => ChartPalette.Negative,
        _ => ChartPalette.Accent
    };

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!IsInteractionEnabled)
        {
            return;
        }
        HitTarget? next = FindTarget(e.GetPosition(this));
        if (next?.Zone != _hovered?.Zone ||
            next?.Geometry.Candle.Id != _hovered?.Geometry.Candle.Id)
        {
            _hovered = next;
            Cursor = new Cursor(next is null ? StandardCursorType.Arrow : StandardCursorType.Hand);
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hovered is not null)
        {
            _hovered = null;
            Cursor = new Cursor(StandardCursorType.Arrow);
            InvalidateVisual();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsInteractionEnabled)
        {
            return;
        }
        PointerPoint point = e.GetCurrentPoint(this);
        HitTarget? target = FindTarget(point.Position);
        if (point.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            CandleGeometry? candle = target?.Geometry ?? FindCandle(point.Position);
            _contextCandleId = candle?.Candle.Id;
            if (_contextCandleId is not null)
            {
                _previousCandleCountMenuItem.IsVisible =
                    IsPreviousCandleCountMenuEnabled && candle?.Candle.BarsAgo == 0;
                _settingsMenuItem.IsVisible = IsSettingsMenuEnabled;
                if (_previousCandleCountMenuItem.IsVisible ||
                    _settingsMenuItem.IsVisible)
                {
                    ContextMenu?.Open(this);
                    e.Handled = true;
                }
            }
            return;
        }
        if (point.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed && target is not null)
        {
            ZoneClicked?.Invoke(this, CreateSelection(target));
            e.Handled = true;
        }
    }

    private HitTarget? FindTarget(Point point)
    {
        var candidates = new List<HitTarget>();
        foreach (CandleGeometry geometry in _geometries)
        {
            AddPointCandidate(candidates, geometry, CandleInteractionZone.High,
                point, geometry.CenterX, geometry.HighY);
            AddPointCandidate(candidates, geometry, CandleInteractionZone.Low,
                point, geometry.CenterX, geometry.LowY);
            AddEdgeCandidate(candidates, geometry, CandleInteractionZone.BodyTop,
                point, geometry.BodyTopY);
            AddEdgeCandidate(candidates, geometry, CandleInteractionZone.BodyBottom,
                point, geometry.BodyBottomY);
        }
        return candidates
            .OrderBy(candidate => candidate.Distance)
            .ThenBy(candidate => candidate.Zone)
            .FirstOrDefault();
    }

    private CandleGeometry? FindCandle(Point point) => _geometries
        .Where(geometry =>
            point.X >= geometry.Body.Left - HitRadius &&
            point.X <= geometry.Body.Right + HitRadius &&
            point.Y >= geometry.HighY - HitRadius &&
            point.Y <= geometry.LowY + HitRadius)
        .OrderBy(geometry => Math.Abs(point.X - geometry.CenterX))
        .FirstOrDefault();

    private static void AddPointCandidate(
        ICollection<HitTarget> candidates,
        CandleGeometry geometry,
        CandleInteractionZone zone,
        Point point,
        double x,
        double y)
    {
        double distance = Math.Sqrt(Math.Pow(point.X - x, 2) + Math.Pow(point.Y - y, 2));
        if (distance <= HitRadius)
        {
            candidates.Add(new HitTarget(geometry, zone, distance));
        }
    }

    private static void AddEdgeCandidate(
        ICollection<HitTarget> candidates,
        CandleGeometry geometry,
        CandleInteractionZone zone,
        Point point,
        double y)
    {
        if (point.X >= geometry.Body.Left - 2 && point.X <= geometry.Body.Right + 2)
        {
            double distance = Math.Abs(point.Y - y);
            if (distance <= HitRadius)
            {
                candidates.Add(new HitTarget(geometry, zone, distance));
            }
        }
    }

    private CandleZoneSelection CreateSelection(HitTarget target)
    {
        CandleCharacteristic characteristic = target.Geometry.Candle.Resolve(target.Zone);
        IReadOnlyList<CandleCharacteristic> equivalent = EquivalentTargets(target)
            .Select(candidate => candidate.Geometry.Candle.Resolve(candidate.Zone))
            .Distinct()
            .ToArray();
        string reference = target.Geometry.Candle.ReferenceLabel;
        return new CandleZoneSelection(
            PresetId,
            target.Geometry.Candle.Id,
            target.Geometry.Candle.BarsAgo,
            reference,
            target.Zone,
            characteristic,
            target.Geometry.Candle.Value(characteristic),
            $"{characteristic}({reference})",
            equivalent);
    }

    private IEnumerable<HitTarget> EquivalentTargets(HitTarget target)
    {
        Point anchor = target.Zone switch
        {
            CandleInteractionZone.High => new Point(target.Geometry.CenterX, target.Geometry.HighY),
            CandleInteractionZone.Low => new Point(target.Geometry.CenterX, target.Geometry.LowY),
            CandleInteractionZone.BodyTop => new Point(target.Geometry.CenterX, target.Geometry.BodyTopY),
            _ => new Point(target.Geometry.CenterX, target.Geometry.BodyBottomY)
        };
        return Enum.GetValues<CandleInteractionZone>()
            .Select(zone => new HitTarget(target.Geometry, zone, DistanceToZone(target.Geometry, zone, anchor)))
            .Where(candidate => candidate.Distance < 0.01);
    }

    private static double DistanceToZone(
        CandleGeometry geometry,
        CandleInteractionZone zone,
        Point point) => zone switch
    {
        CandleInteractionZone.High => Math.Sqrt(
            Math.Pow(point.X - geometry.CenterX, 2) + Math.Pow(point.Y - geometry.HighY, 2)),
        CandleInteractionZone.Low => Math.Sqrt(
            Math.Pow(point.X - geometry.CenterX, 2) + Math.Pow(point.Y - geometry.LowY, 2)),
        CandleInteractionZone.BodyTop => Math.Abs(point.Y - geometry.BodyTopY),
        _ => Math.Abs(point.Y - geometry.BodyBottomY)
    };

    private sealed record CandleGeometry(
        CandlePreviewConfiguration Candle,
        double CenterX,
        double HighY,
        double LowY,
        double BodyTopY,
        double BodyBottomY,
        Rect Body);

    private sealed record HitTarget(
        CandleGeometry Geometry,
        CandleInteractionZone Zone,
        double Distance);
}

internal sealed record CandlePreviewGeometrySnapshot(
    Guid CandleId,
    int BarsAgo,
    double CenterX,
    double HighY,
    double LowY,
    double BodyTopY,
    double BodyBottomY);
