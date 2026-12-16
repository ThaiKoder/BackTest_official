using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>
/// Illustrative candles N - X … N used to build expressions with the mouse. A click on a candle selects
/// it; a click on a characteristic (point of a level, measure beside the candle) inserts its reference.
/// Characteristics come from the expression catalogue: OHLC prices and every preset of the library that
/// reads a single level or a single distance of one candle. No market data is shown.
/// </summary>
internal sealed class PatternExpressionChart : Control
{
    private const double TopMargin = 30;
    private const double LabelHeight = 24;
    private const double SideMargin = 10;
    private const double MinimumSpacing = 34;
    private const double LevelHitRadius = 9;
    private const double MeasureHitWidth = 5;

    private readonly List<Target> _targets = [];
    private PatternPresetLibrary _library;
    private PatternIllustrationBuilder _builder;
    private CandleSequencePreview _candles;
    private int _previous = CandleSequencePreview.DefaultPreviousCandleCount;
    private bool _anchorAtN = true;
    private Target? _hovered;
    private int? _hoveredBar;

    /// <summary>
    /// A selectable characteristic; several names share it when their geometry is identical. Names are
    /// written as in an expression (prices as is, presets quoted when needed).
    /// </summary>
    internal sealed record Target(int BarsAgo, PatternAnnotation Annotation, IReadOnlyList<string> Names, int Column);

    internal PatternExpressionChart(PatternPresetLibrary library)
    {
        _library = library;
        _builder = new PatternIllustrationBuilder(library);
        _candles = PatternIllustrationBuilder.Candles(_previous);
        ClipToBounds = true;
        MinHeight = 190;
        Rebuild();
    }

    /// <summary>Raised with the reference text to insert, such as <c>N-1.Low</c>.</summary>
    internal event Action<string>? ReferencePicked;

    internal event Action? SelectionChanged;

    internal int? SelectedBar { get; private set; }

    internal int PreviousCandles
    {
        get => _previous;
        set
        {
            value = Math.Max(0, value);
            if (value == _previous) return;
            _previous = value;
            if (SelectedBar > value) SelectBar(null);
            Rebuild();
        }
    }

    /// <summary>References are anchored at N (default) or at the input candle E of the preset.</summary>
    internal bool AnchorAtN
    {
        get => _anchorAtN;
        set
        {
            _anchorAtN = value;
            InvalidateVisual();
        }
    }

    internal IReadOnlyList<Target> Targets => _targets;

    internal string Label(int barsAgo) => (_anchorAtN ? "N" : "E") + (barsAgo == 0 ? "" : $"-{barsAgo}");

    internal string Reference(int barsAgo, string name) => PatternExpressionSyntax.Reference(_anchorAtN, barsAgo, name);

    /// <summary>Shows at least N - <paramref name="barsAgo"/>, for instance when an expression reads it.</summary>
    internal void EnsureVisible(int barsAgo)
    {
        if (barsAgo > _previous) PreviousCandles = barsAgo;
    }

    internal void Refresh(PatternPresetLibrary library)
    {
        _library = library;
        Rebuild();
    }

    internal void SelectBar(int? barsAgo)
    {
        if (SelectedBar == barsAgo) return;
        SelectedBar = barsAgo;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <summary>Inserts the reference of <paramref name="name"/> on a candle and selects that candle.</summary>
    internal void Pick(int barsAgo, string name)
    {
        SelectBar(barsAgo);
        ReferencePicked?.Invoke(Reference(barsAgo, name));
    }

    private void Rebuild()
    {
        _builder = new PatternIllustrationBuilder(_library);
        _candles = PatternIllustrationBuilder.Candles(_previous);
        _targets.Clear();
        var catalogue = PatternExpressionSyntax.PriceKinds.Select(k => (Name: k.ToString(), Term: new PatternTerm(k)))
            .Concat(_library.Items.Select(p => (Name: PatternExpressionSyntax.Token(PatternTermKind.Preset, p.Name),
                Term: new PatternTerm(PatternTermKind.Preset, Reference: p.Id))))
            .ToArray();
        for (int bar = 0; bar <= _previous; bar++)
        {
            var merged = new List<(PatternAnnotation Annotation, List<string> Names)>();
            foreach (var (name, term) in catalogue)
            {
                if (_builder.Characteristic(term, bar) is not { } annotation) continue;
                var same = merged.FindIndex(m => m.Annotation.SameGeometry(annotation));
                if (same >= 0) merged[same].Names.Add(name);
                else merged.Add((annotation with { Label = name }, [name]));
            }
            var columns = PatternAnnotationRenderer.Columns(merged.Select(m => m.Annotation));
            _targets.AddRange(merged.Select(m => new Target(bar, m.Annotation, m.Names, columns.GetValueOrDefault(m.Annotation))));
        }
        _hovered = null;
        _hoveredBar = null;
        MinWidth = SideMargin * 2 + (_previous + 1) * MinimumSpacing;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private PatternChartLayout Layout()
    {
        var plot = new Rect(SideMargin, TopMargin, Math.Max(1, Bounds.Width - SideMargin * 2),
            Math.Max(1, Bounds.Height - TopMargin - LabelHeight));
        return PatternChartLayout.For(plot, _candles.Candles, _targets.Select(t => t.Annotation), PatternAnnotationStyle.Chart);
    }

    /// <summary>Point to click to reach a target, in control coordinates.</summary>
    internal Point TargetPoint(Target target)
    {
        var layout = Layout();
        return target.Annotation.Kind == PatternAnnotationKind.Level
            ? new Point(layout.X(target.BarsAgo), layout.Y(target.Annotation.Price))
            : new Point(layout.MeasureX(target.BarsAgo, target.Column),
                (layout.Y(target.Annotation.Top) + layout.Y(target.Annotation.Bottom)) / 2);
    }

    /// <summary>Point inside a candle slot that is not a characteristic, used to select it.</summary>
    internal Point CandlePoint(int barsAgo)
    {
        var layout = Layout();
        return new Point(layout.X(barsAgo), layout.Plot.Bottom + LabelHeight / 2);
    }

    private (Target? Target, int? Bar) Find(Point point)
    {
        var layout = Layout();
        Target? best = null;
        double distance = double.MaxValue;
        foreach (var target in _targets)
        {
            double d;
            if (target.Annotation.Kind == PatternAnnotationKind.Level)
            {
                var center = new Point(layout.X(target.BarsAgo), layout.Y(target.Annotation.Price));
                d = Math.Sqrt(Math.Pow(point.X - center.X, 2) + Math.Pow(point.Y - center.Y, 2));
                if (d > LevelHitRadius) continue;
            }
            else
            {
                double x = layout.MeasureX(target.BarsAgo, target.Column);
                double top = layout.Y(target.Annotation.Top), bottom = layout.Y(target.Annotation.Bottom);
                if (point.Y < top - 3 || point.Y > bottom + 3) continue;
                d = Math.Abs(point.X - x);
                if (d > MeasureHitWidth) continue;
                d += 0.5; // Points win over a measure end that touches them.
            }
            if (d < distance)
            {
                distance = d;
                best = target;
            }
        }
        if (best != null) return (best, best.BarsAgo);
        for (int bar = 0; bar <= _previous; bar++)
        {
            var slot = layout.Slot(bar);
            if (point.X >= slot.Left && point.X < slot.Right && point.Y >= layout.Plot.Top - TopMargin / 2 &&
                point.Y <= layout.Plot.Bottom + LabelHeight)
                return (null, bar);
        }
        return (null, null);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var layout = Layout();
        var accent = ChartPalette.Accent;

        if (SelectedBar is int selected)
        {
            var slot = layout.Slot(selected);
            var tint = new Rect(slot.X + 1, layout.Plot.Top - 8, slot.Width - 2, layout.Plot.Height + 8 + LabelHeight);
            context.DrawRectangle(new SolidColorBrush(accent, 0.14), new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent), 1.5),
                tint, 6, 6);
        }

        foreach (var candle in _candles.Candles) PatternAnnotationRenderer.DrawCandle(context, layout, candle);

        foreach (var bar in new[] { _hoveredBar, SelectedBar }.OfType<int>().Distinct())
        {
            // Discreet handles show where the characteristics of the active candle can be clicked.
            foreach (var target in _targets.Where(t => t.BarsAgo == bar && t != _hovered))
            {
                if (target.Annotation.Kind == PatternAnnotationKind.Level)
                {
                    PatternAnnotationRenderer.DrawPoint(context, layout,
                        new Point(layout.X(bar), layout.Y(target.Annotation.Price)), false, 0.75);
                }
                else
                {
                    double x = layout.MeasureX(bar, target.Column);
                    var pen = new Pen(new SolidColorBrush(ChartPalette.AnnotationAccent, 0.45), 1.2);
                    double top = layout.Y(target.Annotation.Top), bottom = layout.Y(target.Annotation.Bottom);
                    context.DrawLine(pen, new Point(x, top + 1), new Point(x, bottom - 1));
                    context.DrawLine(pen, new Point(x - 2.5, top), new Point(x + 2.5, top));
                    context.DrawLine(pen, new Point(x - 2.5, bottom), new Point(x + 2.5, bottom));
                }
            }
        }

        if (_hovered is { } hovered)
        {
            var candle = _candles.Candles.First(c => c.BarsAgo == hovered.BarsAgo);
            PatternAnnotationRenderer.Draw(context, layout, hovered.Annotation, candle, hovered.Column);
            string text = string.Join("  ·  ", hovered.Names.Select(n => Reference(hovered.BarsAgo, n)));
            var anchor = TargetPoint(hovered);
            PatternAnnotationRenderer.DrawLabel(context, layout, text,
                new Point(Math.Max(layout.Plot.Left, anchor.X - 12), Math.Max(TopMargin - 4, anchor.Y - 8)), 1, above: true);
        }

        for (int bar = 0; bar <= _previous; bar++)
        {
            bool active = bar == SelectedBar;
            var text = PatternAnnotationRenderer.Text(Label(bar), 11,
                active ? ChartPalette.AnnotationAccent : bar == _hoveredBar ? ChartPalette.OnAccent : ChartPalette.Text);
            context.DrawText(text, new Point(layout.X(bar) - text.Width / 2, layout.Plot.Bottom + 6));
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var (target, bar) = Find(e.GetPosition(this));
        if (target == _hovered && bar == _hoveredBar) return;
        _hovered = target;
        _hoveredBar = bar;
        Cursor = new Cursor(target != null || bar != null ? StandardCursorType.Hand : StandardCursorType.Arrow);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hovered = null;
        _hoveredBar = null;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
        var (target, bar) = Find(e.GetPosition(this));
        e.Handled = bar != null;
        if (target is null)
        {
            if (bar is int candle) SelectBar(SelectedBar == candle ? null : candle);
            return;
        }
        if (target.Names.Count == 1)
        {
            Pick(target.BarsAgo, target.Names[0]);
            return;
        }
        // Open and Close share a body edge with BodyHigh or BodyLow: let the user choose.
        SelectBar(target.BarsAgo);
        var menu = new ContextMenu
        {
            ItemsSource = target.Names.Select(name =>
            {
                var item = new MenuItem { Header = Reference(target.BarsAgo, name) };
                item.Click += (_, _) => Pick(target.BarsAgo, name);
                return item;
            }).ToArray()
        };
        ContextMenu = menu;
        menu.Open(this);
    }
}
