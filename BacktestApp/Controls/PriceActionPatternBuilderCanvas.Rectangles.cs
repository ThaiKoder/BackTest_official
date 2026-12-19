using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;

namespace BacktestApp.Controls;

internal sealed partial class PriceActionPatternBuilderCanvas
{
    private ImmutableArray<PatternRectangle> _rectangles = [];
    private Canvas? _rectangleLayer;
    private readonly Dictionary<Guid, (PatternRectangle Key, RectanglePreviewAxis Axis, RectangleGeometry Geometry)> _geometry = new();
    private bool _loadingRectangle;
    private int _pickStep;
    private Guid _draftId;
    private RectanglePreviewAxis _previewAxis = RectanglePreviewAxis.Default;
    private const string DateFormat = "yyyy-MM-dd HH:mm";
    private const int NewDrawingChoices = 2;
    private int SelectedRectangle => RectangleList.SelectedIndex - NewDrawingChoices;
    private Button? _singlePoint;
    private CandleZoneSelection? _pendingAnchor;
    private CandleZoneSelection? _firstAnchor;
    private RectangleAnchors? _chartAnchors;

    // The Strategy Builder hosts this same form on its own chart. Only the drawing and
    // its time axis may change, never the hosting pattern's candles or camera.
    private Func<PatternRectangle?, RectanglePreviewAxis, string?>? _applyDrawing;
    private Action<PatternRectangle?, RectangleGeometry?>? _previewDrawing;
    private Action? _closeDrawing;
    internal Guid DraftDrawingId => _draftId;
    internal bool IsLineDraft => _options.IsLine;

    internal void HostDrawingEditor(PatternDocument pattern, CandleSequencePreview sequence, PatternDrawingKind kind, Guid? selected,
        Action<PatternRectangle?, RectangleGeometry?> preview, Func<PatternRectangle?, RectanglePreviewAxis, string?> apply,
        Action close)
    {
        _presets = pattern.Validate();
        _configured = pattern.Sequence;
        CurrentCandle.Sequence = sequence;
        _previewAxis = pattern.PreviewAxis;
        _rectangles = pattern.Rectangles;
        _applyDrawing = apply;
        _previewDrawing = preview;
        _closeDrawing = close;
        // Keep the original name scope and popup owner, but only display the shared form.
        ((Grid)RectanglePanel.Parent!).Children.Remove(RectanglePanel);
        Content = RectanglePanel;
        MarketRectanglesButton.IsVisible = false;
        RectanglePanel.IsVisible = true;
        // The host selects the drawing on its chart and creates one with its tools: no list here, and
        // appearance, extensions and invalidations are edited in « Paramètres » only.
        RectangleList.IsVisible = false;
        ((Panel)DrawingSettings.Parent!).Children.Remove(DrawingSettings);
        RefreshRectangles(Array.FindIndex(_rectangles.ToArray(), r => r.Id == selected && r.Options.Kind == kind), kind);
    }

    internal void EndDrawingEditor()
    {
        _previewDrawing = null;
        _applyDrawing = null;
        _closeDrawing = null;
        _settings?.Close();
        _rectangleEditors.CloseAll();
        RectanglePanel.IsVisible = false;
    }

    internal void PickDrawingPoint(CandleZoneSelection point, bool dragEnd)
    {
        // A drag supplies B only when the first point actually started a two-point operation.
        if (dragEnd && _pickStep != 2) return;
        if (_pickStep == 0 && (!_options.IsLine || _options.Top == null))
        {
            _singlePoint = null;
            if (_options.IsLine && (Sequence.PreviousCandleCount == 0 || _options.Width != WidthMode.Bounds))
            {
                // Keep the configured span. A single candle has no second timestamp to pick.
                _singlePoint = PickLinePrice;
            }
            _pickStep = 1;
        }
        PickRectangleAnchor(point);
    }

    private void InitializeRectangles()
    {
        InitializeOptions();
        PatternScroll.SizeChanged += (_, _) => { if (_rectangleLayer != null) DrawRectangles(); };
        LeftUnit.ItemsSource = RightUnit.ItemsSource =
            new[] { "Bougies depuis N", "Minutes depuis N", "Date UTC" };
        LeftUnit.SelectionChanged += (_, _) => ChangeUnit(LeftUnit, LeftBar);
        RightUnit.SelectionChanged += (_, _) => ChangeUnit(RightUnit, RightBar);
        AxisOrigin.TextChanged += (_, _) => DrawRectangles();
        AxisStep.TextChanged += (_, _) => DrawRectangles();
        AnchorMode.ItemsSource = new[] { "Gauche · A puis C", "Droite · B puis D",
            "Haut · A puis B", "Bas · C puis D", "Diagonale · A puis D", "Diagonale · B puis C" };
        TopField.ItemsSource = BottomField.ItemsSource = Enum.GetValues<CandleCharacteristic>();
        RectangleList.SelectionChanged += (_, _) =>
        {
            if (!_loadingRectangle) LoadRectangle();
        };
        AnchorMode.SelectionChanged += (_, _) =>
        {
            _pickStep = 0;
            if (!_loadingRectangle && SelectedRectangle < 0 && LeftUnit.SelectedIndex == 0 && RightUnit.SelectedIndex == 0 &&
                (RectangleAnchors)AnchorMode.SelectedIndex == RectangleAnchors.Right &&
                LeftBar.Text == "0" && string.IsNullOrEmpty(RightBar.Text))
            {
                LeftBar.Text = "";
                RightBar.Text = "0";
            }
            DrawRectangles();
        };
        foreach (var box in new[] { TopField, BottomField, TopCandle, BottomCandle })
            box.SelectionChanged += (_, _) => DrawRectangles();
        LeftBar.TextChanged += (_, _) => DrawRectangles();
        RightBar.TextChanged += (_, _) => DrawRectangles();
    }

    private void Rectangles_Click(object? sender, RoutedEventArgs e)
    {
        if (RectanglePanel.IsVisible) CloseRectangleEditor();
        else
        {
            RectanglePanel.IsVisible = true;
            RefreshRectangles();
        }
    }

    private void MarketRectangles_Click(object? sender, RoutedEventArgs e)
    {
        if (MarketChart?.Invoke() is not { } chart)
        {
            MarketStatus.Text = "Aucun graphique principal disponible.";
            return;
        }
        var menu = new ContextMenu();
        var apply = new MenuItem { Header = "Afficher / actualiser la version enregistrée" };
        try
        {
            var saved = PatternStorage.LoadIndicator(_configured.Id);
            apply.Header = $"Afficher / actualiser « {saved.Name} » (enregistré)";
        }
        catch (Exception ex) when (Views.PatternLibraryWindow.IsDocumentError(ex))
        {
            apply.IsEnabled = false;
            apply.Header = ex.Message;
        }
        apply.Click += (_, _) =>
        {
            try
            {
                var runtime = chart.PatternIndicators?.Add(_configured.Id) ??
                    chart.ApplyRectangles(PatternStorage.LoadIndicator(_configured.Id));
                int count = runtime.Layers.Values.Sum(layer => layer.Items.Count(i => !i.State.Deleted));
                MarketStatus.Text = $"{runtime.Name} · {count} dessin(s) · {chart.RectangleSession!.Count} clôtures" +
                    (runtime.Metrics.Error is { } error ? $" · {error}" : "");
                ToolTip.SetTip(MarketStatus, MarketStatus.Text);
            }
            catch (Exception ex) when (Views.PatternLibraryWindow.IsDocumentError(ex))
            {
                MarketStatus.Text = ex.Message;
            }
        };
        menu.Items.Add(apply);
        if (chart.RectangleSession is { } session)
            foreach (var (id, runtime) in session.Patterns)
            {
                var remove = new MenuItem { Header = $"Retirer · {runtime.Name} · {id.ToString("N")[..6]}" };
                ToolTip.SetTip(remove, runtime.Metrics.Error ?? $"{runtime.Metrics.Detections} évaluations depuis l’activation");
                remove.Click += (_, _) =>
                {
                    if (chart.PatternIndicators is { } indicators) indicators.Remove(id);
                    else chart.RemoveRectangles(id);
                    MarketStatus.Text = $"Retiré · {runtime.Name}";
                    ToolTip.SetTip(MarketStatus, null);
                };
                menu.Items.Add(remove);
            }
        MarketRectanglesButton.ContextMenu = menu;
        menu.Open(MarketRectanglesButton);
    }

    private void CloseRectangles_Click(object? sender, RoutedEventArgs e)
    {
        if (_closeDrawing != null) _closeDrawing();
        else CloseRectangleEditor();
    }

    private void CloseRectangleEditor()
    {
        _rectangleEditors.CloseAll();
        if (!_rectangles.Any(r => r.Id == _draftId)) _geometry.Remove(_draftId);
        _pickStep = 0;
        RectanglePanel.IsVisible = false;
        DrawRectangles();
    }

    private void UpdateRectanglePreview()
    {
        _pendingAnchor = null;
        _pickStep = 0;
        _geometry.Clear();
        if (!RectanglePanel.IsVisible)
        {
            RefreshRectangles();
            return;
        }
        int top = TopCandle.SelectedIndex, bottom = BottomCandle.SelectedIndex;
        _loadingRectangle = true;
        TopCandle.ItemsSource = BottomCandle.ItemsSource =
            Sequence.Candles.Reverse().Select(c => c.ReferenceLabel).ToArray();
        TopCandle.SelectedIndex = top;
        BottomCandle.SelectedIndex = bottom;
        _loadingRectangle = false;
        DrawRectangles();
    }

    private void RefreshRectangles(int selected = -1, PatternDrawingKind kind = PatternDrawingKind.Rectangle)
    {
        RectanglesButton.Content = $"Rectangles et lignes ({_rectangles.Length})";
        if (!RectanglePanel.IsVisible)
        {
            DrawRectangles();
            return;
        }
        _loadingRectangle = true;
        RectangleList.ItemsSource = _rectangles.Select((r, i) =>
            r.Options.IsLine ? $"Ligne horizontale {i + 1}" : $"Rectangle {i + 1}")
            .Prepend("+ Nouvelle ligne horizontale").Prepend("+ Nouveau rectangle").ToArray();
        RectangleList.SelectedIndex = selected >= 0 ? selected + NewDrawingChoices :
            kind == PatternDrawingKind.HorizontalLine ? 1 : 0;
        TopCandle.ItemsSource = BottomCandle.ItemsSource =
            Sequence.Candles.Reverse().Select(c => c.ReferenceLabel).ToArray();
        LoadRectangle();
    }

    private void LoadRectangle()
    {
        _pendingAnchor = null;
        _loadingRectangle = true;
        if (!_rectangles.Any(r => r.Id == _draftId)) _geometry.Remove(_draftId);
        _pickStep = 0;
        var item = SelectedRectangle >= 0 ? _rectangles[SelectedRectangle] : null;
        _chartAnchors = item?.Anchors;
        _draftId = item?.Id ?? Guid.NewGuid();
        var options = item?.Options ?? (RectangleList.SelectedIndex == 1
            ? new RectangleOptions { Kind = PatternDrawingKind.HorizontalLine, Style = new(ShowFill: false) }
            : new RectangleOptions());
        AnchorMode.SelectedIndex = (int)(options.IsLine ? RectangleAnchors.Top : item?.Anchors ?? RectangleAnchors.Left);
        AxisOrigin.Text = _previewAxis.Origin.ToString(DateFormat, CultureInfo.InvariantCulture);
        AxisStep.Text = _previewAxis.MinutesPerBar.ToString(CultureInfo.InvariantCulture);
        SetPosition(LeftUnit, LeftBar, item?.LeftTime, item?.Left ?? 0);
        SetPosition(RightUnit, RightBar, item?.RightTime, item?.Right);
        LoadOptions(options);
        TopCandle.SelectedIndex = Sequence.Candles.FirstOrDefault(c => c.Id == item?.Top?.CandleId)?.BarsAgo ?? 0;
        BottomCandle.SelectedIndex = Sequence.Candles.FirstOrDefault(c => c.Id == item?.Bottom?.CandleId)?.BarsAgo ?? 0;
        TopField.SelectedItem = item?.Top.Characteristic ?? CandleCharacteristic.High;
        BottomField.SelectedItem = item?.Bottom.Characteristic ?? CandleCharacteristic.Low;
        if (_applyDrawing != null && item == null)
        {
            SetPosition(LeftUnit, LeftBar, null, -Sequence.PreviousCandleCount);
            SetPosition(RightUnit, RightBar, null, Sequence.PreviousCandleCount == 0 ? 1 : 0);
            TopCandle.SelectedIndex = Sequence.PreviousCandleCount;
        }
        ApplyRectangle.Content = item == null ? "Ajouter" : "Appliquer";
        RemoveRectangle.IsEnabled = item != null;
        if (_applyDrawing != null)
            RectangleTitle.Text = options.IsLine
                ? item == null ? "Nouvelle ligne horizontale" : $"Ligne horizontale {SelectedRectangle + 1}"
                : item == null ? "Nouveau rectangle" : $"Rectangle {SelectedRectangle + 1}";
        _loadingRectangle = false;
        DrawRectangles();
    }

    private void PickAnchors_Click(object? sender, RoutedEventArgs e)
    {
        _singlePoint = null;
        _pickStep = _pickStep == 0 ? 1 : 0;
        DrawRectangles();
    }

    private void PickLinePoint_Click(object? sender, RoutedEventArgs e)
    {
        _pickStep = _pickStep != 0 && _singlePoint == sender ? 0 : 1;
        _singlePoint = sender as Button;
        DrawRectangles();
    }

    private void AnchorChoice_Click(object? sender, RoutedEventArgs e)
    {
        if (_pendingAnchor is not { } point || AnchorField.SelectedItem is not CandleCharacteristic field) return;
        _pendingAnchor = null;
        _loadingRectangle = true;
        SetLineAnchor(point.BarsAgo, field, sender == AnchorPrice ? null : sender == AnchorA, true);
        _loadingRectangle = false;
        DrawRectangles();
    }

    private void SetLineAnchor(int barsAgo, CandleCharacteristic field, bool? left, bool setPrice)
    {
        if (left is bool useLeft)
            SetPosition(useLeft ? LeftUnit : RightUnit, useLeft ? LeftBar : RightBar, null, -barsAgo);
        if (!setPrice) return;
        _options = _options with { Top = null };
        TopCandle.SelectedIndex = barsAgo;
        TopField.SelectedItem = field;
        GeometryControls();
    }

    private bool PickRectangleAnchor(CandleZoneSelection point)
    {
        if (_pickStep == 0)
        {
            if (!RectanglePanel.IsVisible || !_options.IsLine) return false;
            _pendingAnchor = point;
            AnchorReference.Text = point.CandleReference;
            AnchorField.ItemsSource = point.EquivalentCandidates;
            AnchorField.SelectedItem = point.SelectedCharacteristic;
            DrawRectangles();
            return true;
        }
        _loadingRectangle = true;
        bool first = _pickStep == 1;
        if (first) _firstAnchor = point;
        if (_options.IsLine)
        {
            bool priceOnly = _singlePoint == PickLinePrice;
            bool left = _singlePoint == null ? first : _singlePoint == PickLineLeft;
            SetLineAnchor(point.BarsAgo, point.SelectedCharacteristic, priceOnly ? null : left,
                priceOnly || (_singlePoint == null && first));
            _pickStep = _singlePoint == null && first ? 2 : 0;
            _loadingRectangle = false;
            DrawRectangles();
            return true;
        }
        if (_applyDrawing != null)
        {
            if (!first && _firstAnchor is { } start)
            {
                if (start.BarsAgo == point.BarsAgo && start.PreviewValue == point.PreviewValue)
                {
                    _loadingRectangle = false;
                    RectangleHint.Text = "Choisissez un autre niveau ou une autre bougie pour le second point.";
                    return true;
                }
                SetChartAnchors(start, point);
            }
            _pickStep = first ? 2 : 0;
            _loadingRectangle = false;
            DrawRectangles();
            return true;
        }
        var mode = (RectangleAnchors)AnchorMode.SelectedIndex;
        bool fromRight = mode is RectangleAnchors.Right or RectangleAnchors.TopRightBottomLeft;
        bool vertical = mode is RectangleAnchors.Left or RectangleAnchors.Right;
        bool horizontal = mode is RectangleAnchors.Top or RectangleAnchors.Bottom;
        if (first || !vertical)
        {
            bool left = first != fromRight;
            SetPosition(left ? LeftUnit : RightUnit, left ? LeftBar : RightBar, null, -point.BarsAgo);
        }
        if (first || !horizontal)
        {
            bool top = first && mode != RectangleAnchors.Bottom;
            (top ? TopCandle : BottomCandle).SelectedIndex = point.BarsAgo;
            (top ? TopField : BottomField).SelectedItem = point.SelectedCharacteristic;
        }
        _pickStep = first ? 2 : 0;
        _loadingRectangle = false;
        DrawRectangles();
        return true;
    }

    private void ChangeUnit(ComboBox unit, TextBox input)
    {
        input.Watermark = unit.SelectedIndex == 2 ? "AAAA-MM-JJ HH:mm" : "Décalage signé depuis N";
        if (_loadingRectangle) return;
        input.Text = "";
        DrawRectangles();
    }

    private static void SetPosition(ComboBox unit, TextBox input, RectangleTime? time, int? bars)
    {
        unit.SelectedIndex = time == null ? 0 : time.AbsoluteUtc.HasValue ? 2 : 1;
        input.Text = time?.AbsoluteUtc?.ToString(DateFormat, CultureInfo.InvariantCulture) ??
            time?.MinutesFromN?.ToString() ?? bars?.ToString() ?? "";
    }

    private static DateTimeOffset ParseUtc(string? text)
    {
        if (!DateTimeOffset.TryParseExact(text?.Trim(), DateFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
            throw new InvalidDataException("Date UTC attendue au format AAAA-MM-JJ HH:mm.");
        return date;
    }

    private RectanglePreviewAxis DraftAxis()
    {
        if (!int.TryParse(AxisStep.Text, out int step) || step <= 0)
            throw new InvalidDataException("Le pas simulé doit être un nombre entier positif de minutes.");
        return new(ParseUtc(AxisOrigin.Text), step);
    }

    private static (int Bars, RectangleTime? Time) Position(ComboBox unit, TextBox input)
    {
        if (unit.SelectedIndex == 2) return (0, new(ParseUtc(input.Text), null));
        if (!int.TryParse(input.Text, out int value))
            throw new InvalidDataException("Indiquez un décalage entier pour chaque borne relative.");
        return unit.SelectedIndex == 1 ? (0, new(null, value)) : (value, null);
    }

    private void SetChartAnchors(CandleZoneSelection a, CandleZoneSelection b)
    {
        var (left, right) = a.BarsAgo >= b.BarsAgo ? (a, b) : (b, a);
        var (top, bottom) = a.PreviewValue >= b.PreviewValue ? (a, b) : (b, a);
        int x1 = -left.BarsAgo, x2 = -right.BarsAgo;
        if (x1 == x2)
        {
            // Extend one bar into the sequence when the newest candle is picked.
            bool fromRight = x2 == 0 && Sequence.PreviousCandleCount > 0;
            _chartAnchors = fromRight ? RectangleAnchors.Right : RectangleAnchors.Left;
            if (fromRight) x1--;
            else x2++;
        }
        else if (a.PreviewValue == b.PreviewValue)
        {
            bool upper = a.SelectedZone is CandleInteractionZone.High or CandleInteractionZone.BodyTop;
            _chartAnchors = upper ? RectangleAnchors.Top : RectangleAnchors.Bottom;
            // Both picks define one edge. Use the first candle's opposite extreme for depth.
            top = bottom = a;
        }
        else
            _chartAnchors = top == left ? RectangleAnchors.TopLeftBottomRight : RectangleAnchors.TopRightBottomLeft;

        SetPosition(LeftUnit, LeftBar, null, x1);
        SetPosition(RightUnit, RightBar, null, x2);
        TopCandle.SelectedIndex = top.BarsAgo;
        BottomCandle.SelectedIndex = bottom.BarsAgo;
        TopField.SelectedItem = _chartAnchors == RectangleAnchors.Bottom ? CandleCharacteristic.High : top.SelectedCharacteristic;
        BottomField.SelectedItem = _chartAnchors == RectangleAnchors.Top ? CandleCharacteristic.Low : bottom.SelectedCharacteristic;
    }

    private PatternRectangle Draft()
    {
        var anchors = _applyDrawing != null && !_options.IsLine
            ? _chartAnchors ?? throw new InvalidDataException("Choisissez deux points sur le graphique.")
            : (RectangleAnchors)AnchorMode.SelectedIndex;
        var left = _options.UsesLeft ? Position(LeftUnit, LeftBar) : default;
        var right = _options.UsesRight ? Position(RightUnit, RightBar) : default;
        var options = _options with
        {
            Span = WidthValue.IsVisible ? Integer(WidthValue.Text ?? "") : 0,
            Distance = HeightValue.IsVisible ? Amount(HeightValue.Text ?? "") : 0
        };
        RectangleLevel Level(ComboBox candle, ComboBox field)
        {
            if (candle.SelectedIndex < 0 || field.SelectedItem is not CandleCharacteristic characteristic)
                throw new InvalidDataException("Sélectionnez les deux niveaux.");
            return new(Sequence.Candles[^(candle.SelectedIndex + 1)].Id, characteristic);
        }
        return new(_draftId, anchors, left.Bars, right.Bars,
            TopLevelFields.IsVisible ? Level(TopCandle, TopField) : new(Guid.Empty, CandleCharacteristic.High),
            BottomLevelFields.IsVisible ? Level(BottomCandle, BottomField) : new(Guid.Empty, CandleCharacteristic.Low))
            { LeftTime = left.Time, RightTime = right.Time, Options = options };
    }

    private void DrawRectangles()
    {
        if (_loadingRectangle) return;
        _previewDrawing?.Invoke(null, null);
        if (_pickStep != 2) _firstAnchor = null;
        if (_pickStep != 0 || !RectanglePanel.IsVisible) _pendingAnchor = null;
        AnchorChoice.IsVisible = _pendingAnchor != null;
        AnchorA.IsVisible = _options.UsesLeft;
        AnchorB.IsVisible = _options.UsesRight;
        CurrentCandle.ShowAnchorTargets(RectanglePanel.IsVisible && (_options.IsLine || _pickStep != 0),
            _pendingAnchor ?? _firstAnchor);
        _rectangleLayer?.Children.Clear();
        if (_rectangles.IsEmpty && !RectanglePanel.IsVisible && _rectangleLayer != null)
        {
            PatternCanvas.Children.Remove(_rectangleLayer);
            _rectangleLayer = null;
        }
        var axis = _previewAxis;
        if (RectanglePanel.IsVisible)
        {
            ApplyRectangle.IsEnabled = false;
            try { axis = DraftAxis(); }
            catch (InvalidDataException ex) { RectangleHint.Text = ex.Message; return; }
        }
        if (_previewDrawing == null)
        {
            int invalid = 0;
            foreach (var item in _rectangles)
            {
                if (RectanglePanel.IsVisible && item.Id == _draftId) continue;
                try { DrawRectangle(item, false, axis); }
                catch (InvalidDataException) { invalid++; }
            }
            ToolTip.SetTip(RectanglesButton, invalid > 0 ? $"{invalid} dessin(s) sans géométrie valide" : null);
        }
        if (!RectanglePanel.IsVisible) return;
        ApplyRectangle.IsEnabled = false;
        PickAnchors.Content = _pickStep == 0 ? "Choisir les deux points" : "Arrêter la sélection";
        if (_pickStep != 0)
        {
            RectangleHint.Text = _pickStep == 1 ? "Cliquez sur le premier point." : "Cliquez sur le second point.";
            if (_applyDrawing != null && !_options.IsLine && _firstAnchor != null)
                RectangleHint.Text = $"Premier point · {_firstAnchor.MarketReference}. Choisissez le second point.";
            if (_options.IsLine)
                RectangleHint.Text = _singlePoint != null ? $"Cliquez sur une bougie pour « {_singlePoint.Content} »." :
                    _pickStep == 1 ? "A · Choisissez la gauche et le prix." :
                    $"A · {_firstAnchor?.MarketReference} — Choisissez B à droite.";
            return;
        }
        try
        {
            var draft = Draft();
            ValidateAxisChange(axis, draft.Id);
            if (_previewDrawing == null) DrawRectangle(draft, true, axis);
            else
            {
                _previewDrawing(draft, GeometryFor(draft, axis));
                RectangleHint.Text = "Aperçu sur le graphique · appliquez pour conserver le dessin.";
            }
            ApplyRectangle.IsEnabled = true;
        }
        catch (InvalidDataException ex) { RectangleHint.Text = ex.Message; }
    }

    private void ValidateAxisChange(RectanglePreviewAxis axis, Guid draft)
    {
        if (axis == _previewAxis) return;
        foreach (var other in _rectangles)
            if (other.Id != draft)
            {
                try
                {
                    var (left, right) = other.Horizontal(axis);
                    other.ExtendedHorizontal(axis, left, right);
                }
                catch (InvalidDataException)
                {
                    throw new InvalidDataException("Cet axe rend les dates d’un autre rectangle incohérentes.");
                }
            }
    }

    private RectangleGeometry GeometryFor(PatternRectangle item, RectanglePreviewAxis axis)
    {
        item.Options.Style.Validate();
        var key = item with { Options = item.Options with { Style = new() } };
        if (_geometry.TryGetValue(item.Id, out var saved) && saved.Key == key && saved.Axis == axis)
            return saved.Geometry;
        var geometry = RectangleGeometry.Preview(item, axis, Sequence, _presets);
        _geometry[item.Id] = (key, axis, geometry);
        return geometry;
    }

    private void DrawRectangle(PatternRectangle item, bool selected, RectanglePreviewAxis axis)
    {
        var geometry = GeometryFor(item, axis);
        var bounds = geometry.Effective;
        var origin = new Vector(Canvas.GetLeft(CurrentCandle), Canvas.GetTop(CurrentCandle));
        var style = item.Options.Style;
        double margin = (double)style.Thickness + 2;
        double width = Math.Max(PatternCanvas.Width, PatternScroll.Viewport.Width) / Math.Min(1, _zoom);
        double height = Math.Max(PatternCanvas.Height, PatternScroll.Viewport.Height) / Math.Min(1, _zoom);
        Point Project(double? x, decimal? y, bool first)
        {
            var finite = CurrentCandle.ProjectLevel(x ?? 0, y ?? 0) + origin;
            return new(x.HasValue ? finite.X : first ? -margin : width + margin,
                y.HasValue ? finite.Y : first ? -margin : height + margin);
        }
        var a = Project(bounds.Left, bounds.Top, true);
        var d = Project(bounds.Right, bounds.Bottom, false);
        if (selected)
            RectangleHint.Text = bounds.Left.HasValue && a.X < 0 || bounds.Right.HasValue && d.X > width ||
                bounds.Top.HasValue && a.Y < 0 || bounds.Bottom.HasValue && d.Y > height
                ? "Dessin en partie ou en totalité hors cadre."
                : $"Aperçu · {axis.Origin:yyyy-MM-dd HH:mm} UTC · {axis.MinutesPerBar} min · tick {RectangleGeometry.Tick}";
        if (d.X < 0 || a.X > width || d.Y < 0 || a.Y > height) return;
        // The extra stroke width is clipped, so open sides have no artificial border.
        double startX = Math.Max(-margin, a.X);
        double endX = Math.Min(width + margin, d.X);
        double startY = Math.Max(-margin, a.Y);
        double endY = Math.Min(height + margin, d.Y);
        double thickness = (double)style.Thickness;
        Shape shape = item.Options.IsLine
            ? new Line
            {
                StartPoint = new Point(0, thickness / 2),
                EndPoint = new Point(endX - startX, thickness / 2),
                Height = thickness
            }
            : new Rectangle
            {
                Height = endY - startY,
                Fill = style.ShowFill ? new SolidColorBrush(Color.Parse(style.Fill), style.FillOpacity / 100d) : null
            };
        shape.Width = endX - startX;
        shape.Stroke = style.ShowBorder ? new SolidColorBrush(Color.Parse(style.Border), style.BorderOpacity / 100d) : null;
        shape.StrokeThickness = thickness;
        shape.StrokeDashArray = style.Stroke switch
        {
            StrokePattern.Dashed => new Avalonia.Collections.AvaloniaList<double> { 5, 3 },
            StrokePattern.Dotted => new Avalonia.Collections.AvaloniaList<double> { 1, 2 },
            _ => null
        };
        Canvas.SetLeft(shape, startX);
        Canvas.SetTop(shape, item.Options.IsLine ? startY - thickness / 2 : startY);
        if (_rectangleLayer == null)
        {
            _rectangleLayer = new Canvas
            {
                Width = PatternCanvas.Width, Height = PatternCanvas.Height,
                IsHitTestVisible = false, ClipToBounds = true
            };
            PatternCanvas.Children.Insert(0, _rectangleLayer);
        }
        _rectangleLayer.Width = width;
        _rectangleLayer.Height = height;
        _rectangleLayer.Children.Add(shape);
        if (!selected) return;
        a = Project(geometry.Initial.Left, geometry.Initial.Top, true);
        d = Project(geometry.Initial.Right, geometry.Initial.Bottom, false);
        var b = new Point(d.X, a.Y);
        var c = new Point(a.X, d.Y);
        var (start, end) = item.Anchors switch
        {
            RectangleAnchors.Left => (a, c),
            RectangleAnchors.Right => (b, d),
            RectangleAnchors.Top => (a, b),
            RectangleAnchors.Bottom => (c, d),
            RectangleAnchors.TopLeftBottomRight => (a, d),
            _ => (b, c)
        };
        foreach (var point in new[] { start, end })
        {
            if (point.X < 0 || point.X > width || point.Y < 0 || point.Y > height) continue;
            var handle = new Ellipse { Width = 8, Height = 8, Fill = Brushes.Gold };
            Canvas.SetLeft(handle, point.X - 4);
            Canvas.SetTop(handle, point.Y - 4);
            _rectangleLayer.Children.Add(handle);
        }
    }

    internal void ApplyDraft() => ApplyRectangle_Click(null, new());

    private void ApplyRectangle_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var draft = Draft();
            var axis = DraftAxis();
            ValidateAxisChange(axis, draft.Id);
            GeometryFor(draft, axis);
            if (_applyDrawing != null)
            {
                if (_applyDrawing(draft, axis) is string error) RectangleHint.Text = error;
                return;
            }
            var before = CapturePattern();
            _previewAxis = axis;
            _rectangles = SelectedRectangle < 0 ? _rectangles.Add(draft) : _rectangles.SetItem(SelectedRectangle, draft);
            RecordChange(before);
            RefreshRectangles(_rectangles.IndexOf(draft));
        }
        catch (InvalidDataException ex) { RectangleHint.Text = ex.Message; }
    }

    private void RemoveRectangle_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedRectangle < 0) return;
        if (_applyDrawing != null)
        {
            if (_applyDrawing(null, _previewAxis) is string error) RectangleHint.Text = error;
            return;
        }
        var before = CapturePattern();
        _rectangles = _rectangles.RemoveAt(SelectedRectangle);
        RecordChange(before);
        RefreshRectangles();
    }
}
