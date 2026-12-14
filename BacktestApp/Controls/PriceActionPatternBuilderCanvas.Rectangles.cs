using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;

namespace BacktestApp.Controls;

internal sealed partial class PriceActionPatternBuilderCanvas
{
    private ImmutableArray<PatternRectangle> _rectangles = [];
    private Canvas? _rectangleLayer;
    private bool _loadingRectangle;
    private int _pickStep;
    private Guid _draftId;
    private RectanglePreviewAxis _previewAxis = RectanglePreviewAxis.Default;
    private const string DateFormat = "yyyy-MM-dd HH:mm";
    private int SelectedRectangle => RectangleList.SelectedIndex - 1;

    private void InitializeRectangles()
    {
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

    private void CloseRectangles_Click(object? sender, RoutedEventArgs e) => CloseRectangleEditor();

    private void CloseRectangleEditor()
    {
        _pickStep = 0;
        RectanglePanel.IsVisible = false;
        DrawRectangles();
    }

    private void UpdateRectanglePreview()
    {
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

    private void RefreshRectangles(int selected = -1)
    {
        RectanglesButton.Content = $"Rectangles ({_rectangles.Length})";
        if (!RectanglePanel.IsVisible)
        {
            DrawRectangles();
            return;
        }
        _loadingRectangle = true;
        RectangleList.ItemsSource = Enumerable.Range(1, _rectangles.Length)
            .Select(i => $"Rectangle {i}").Prepend("+ Nouveau rectangle").ToArray();
        RectangleList.SelectedIndex = selected + 1;
        TopCandle.ItemsSource = BottomCandle.ItemsSource =
            Sequence.Candles.Reverse().Select(c => c.ReferenceLabel).ToArray();
        LoadRectangle();
    }

    private void LoadRectangle()
    {
        _loadingRectangle = true;
        _pickStep = 0;
        var item = SelectedRectangle >= 0 ? _rectangles[SelectedRectangle] : null;
        _draftId = item?.Id ?? Guid.NewGuid();
        AnchorMode.SelectedIndex = (int)(item?.Anchors ?? RectangleAnchors.Left);
        AxisOrigin.Text = _previewAxis.Origin.ToString(DateFormat, CultureInfo.InvariantCulture);
        AxisStep.Text = _previewAxis.MinutesPerBar.ToString(CultureInfo.InvariantCulture);
        SetPosition(LeftUnit, LeftBar, item?.LeftTime, item?.Left ?? 0);
        SetPosition(RightUnit, RightBar, item?.RightTime, item?.Right);
        TopCandle.SelectedIndex = item == null ? 0 : Sequence.Candles.Single(c => c.Id == item.Top.CandleId).BarsAgo;
        BottomCandle.SelectedIndex = item == null ? 0 : Sequence.Candles.Single(c => c.Id == item.Bottom.CandleId).BarsAgo;
        TopField.SelectedItem = item?.Top.Characteristic ?? CandleCharacteristic.High;
        BottomField.SelectedItem = item?.Bottom.Characteristic ?? CandleCharacteristic.Low;
        ApplyRectangle.Content = item == null ? "Ajouter" : "Appliquer";
        RemoveRectangle.IsEnabled = item != null;
        _loadingRectangle = false;
        DrawRectangles();
    }

    private void PickAnchors_Click(object? sender, RoutedEventArgs e)
    {
        _pickStep = _pickStep == 0 ? 1 : 0;
        DrawRectangles();
    }

    private bool PickRectangleAnchor(CandleZoneSelection point)
    {
        if (_pickStep == 0) return false;
        _loadingRectangle = true;
        bool first = _pickStep == 1;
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

    private PatternRectangle Draft()
    {
        var left = Position(LeftUnit, LeftBar);
        var right = Position(RightUnit, RightBar);
        RectangleLevel Level(ComboBox candle, ComboBox field)
        {
            if (candle.SelectedIndex < 0 || field.SelectedItem is not CandleCharacteristic characteristic)
                throw new InvalidDataException("Sélectionnez les deux niveaux.");
            return new(Sequence.Candles[^(candle.SelectedIndex + 1)].Id, characteristic);
        }
        return new(_draftId, (RectangleAnchors)AnchorMode.SelectedIndex, left.Bars, right.Bars,
            Level(TopCandle, TopField), Level(BottomCandle, BottomField))
            { LeftTime = left.Time, RightTime = right.Time };
    }

    private void DrawRectangles()
    {
        if (_loadingRectangle) return;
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
        int invalid = 0;
        foreach (var item in _rectangles)
        {
            if (RectanglePanel.IsVisible && item.Id == _draftId) continue;
            try { DrawRectangle(item, false, axis); }
            catch (InvalidDataException) { invalid++; }
        }
        ToolTip.SetTip(RectanglesButton, invalid > 0 ? $"{invalid} rectangle(s) sans géométrie valide" : null);
        if (!RectanglePanel.IsVisible) return;
        ApplyRectangle.IsEnabled = false;
        PickAnchors.Content = _pickStep == 0 ? "Choisir les deux points" : "Arrêter la sélection";
        if (_pickStep != 0)
        {
            RectangleHint.Text = _pickStep == 1 ? "Cliquez sur le premier point." : "Cliquez sur le second point.";
            return;
        }
        try
        {
            var draft = Draft();
            ValidateAxisChange(axis, draft.Id);
            DrawRectangle(draft, true, axis);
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
                try { other.PreviewBounds(axis); }
                catch (InvalidDataException)
                {
                    throw new InvalidDataException("Cet axe rend les dates d’un autre rectangle incohérentes.");
                }
            }
    }

    private void DrawRectangle(PatternRectangle item, bool selected, RectanglePreviewAxis axis)
    {
        var levels = item.Resolve(Sequence);
        var bounds = item.PreviewBounds(axis);
        var origin = new Vector(Canvas.GetLeft(CurrentCandle), Canvas.GetTop(CurrentCandle));
        var a = CurrentCandle.ProjectLevel(bounds.Left, levels.Top) + origin;
        var d = CurrentCandle.ProjectLevel(bounds.Right, levels.Bottom) + origin;
        if (selected)
            RectangleHint.Text = a.X < 0 || d.X > PatternCanvas.Width
                ? "Hors cadre en partie ou en totalité. Ajustez l’axe simulé."
                : item.LeftTime == null && item.RightTime == null
                    ? $"Largeur de {(long)item.Right - item.Left} bougie(s)"
                    : $"N simulée le {axis.Origin:yyyy-MM-dd HH:mm} UTC · pas de {axis.MinutesPerBar} min";
        if (d.X < 0 || a.X > PatternCanvas.Width) return;
        // Keep distant UTC endpoints outside the clip without arranging enormous shapes.
        double startX = Math.Max(-4, a.X);
        double endX = Math.Min(PatternCanvas.Width + 4, d.X);
        var border = selected ? Brushes.Gold : Brushes.DeepSkyBlue;
        var shape = new Rectangle
        {
            Width = endX - startX, Height = d.Y - a.Y,
            Stroke = border, StrokeThickness = 1.5,
            Fill = new SolidColorBrush(selected ? Color.FromArgb(38, 255, 215, 0) : Color.FromArgb(36, 0, 191, 255))
        };
        Canvas.SetLeft(shape, startX);
        Canvas.SetTop(shape, a.Y);
        if (_rectangleLayer == null)
        {
            _rectangleLayer = new Canvas
            {
                Width = PatternCanvas.Width, Height = PatternCanvas.Height,
                IsHitTestVisible = false, ClipToBounds = true
            };
            PatternCanvas.Children.Insert(0, _rectangleLayer);
        }
        _rectangleLayer.Children.Add(shape);
        if (!selected) return;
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
            if (point.X < 0 || point.X > PatternCanvas.Width) continue;
            var handle = new Ellipse { Width = 8, Height = 8, Fill = border };
            Canvas.SetLeft(handle, point.X - 4);
            Canvas.SetTop(handle, point.Y - 4);
            _rectangleLayer.Children.Add(handle);
        }
    }

    private void ApplyRectangle_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var draft = Draft();
            draft.Resolve(Sequence);
            var axis = DraftAxis();
            ValidateAxisChange(axis, draft.Id);
            draft.PreviewBounds(axis);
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
        var before = CapturePattern();
        _rectangles = _rectangles.RemoveAt(SelectedRectangle);
        RecordChange(before);
        RefreshRectangles();
    }
}
