using Avalonia.Controls;
using Avalonia.Layout;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// A candle another one may be placed relatively to. <paramref name="Position"/> is set when the order of the candles in
/// their sequence imposes it.
/// </summary>
internal sealed record CandleTimingChoice(Guid CandleId, string Label, CandleTimingPosition? Position = null)
{
    public override string ToString() => Label;

    /// <summary>Candles of its own sequence that can be the reference of <paramref name="candle"/>.</summary>
    internal static IEnumerable<CandleTimingChoice> InSequence(CandlePreviewConfiguration candle, CandleSequencePreview sequence,
        Func<Guid, CandlePreviewConfiguration?> find) =>
        sequence.Candles.Where(c => IsPossible(candle, c.Id, find))
            .Select(c => new CandleTimingChoice(c.Id, c.ReferenceLabel,
                c.BarsAgo > candle.BarsAgo ? CandleTimingPosition.After : CandleTimingPosition.Before));

    /// <summary>Whether <paramref name="reference"/> is another candle that does not already depend on this one.</summary>
    internal static bool IsPossible(CandlePreviewConfiguration candle, Guid reference, Func<Guid, CandlePreviewConfiguration?> find)
    {
        if (reference == candle.Id) return false;
        var linked = candle with
        {
            Timing = new(CandleTimingMode.Time, StrategyTime.NewYork, TimeOnly.MinValue, Relation: new(reference, CandleTimingPosition.After))
        };
        return !CandleTimingRules.IsCircular(candle.Id, id => id == candle.Id ? linked : find(id));
    }
}

/// <summary>
/// Temporal constraint of a candle: none, a time, a date or both. Only the inputs of the chosen mode are shown; a time may
/// be searched before or after a reference candle, kept by identifier.
/// </summary>
internal sealed class CandleTimingEditor : StackPanel
{
    private static readonly string[] Modes = ["Aucune contrainte", "Heure uniquement", "Date uniquement", "Date et heure"];

    private readonly ComboBox _mode = new() { Name = "TimingModeInput", ItemsSource = Modes, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _time = new() { Name = "TimingTimeInput", Watermark = "HH:mm" };
    private readonly CalendarDatePicker _date = new()
    {
        Name = "TimingDateInput", SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd/MM/yyyy",
        Watermark = "jj/mm/aaaa", HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly ComboBox _zone = new()
    {
        Name = "TimingZoneInput", ItemsSource = StrategyTime.SupportedZones, HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly CheckBox _relative = new() { Name = "TimingRelativeInput", Content = "Par rapport à une autre bougie" };
    private readonly ComboBox _position = new()
    {
        Name = "TimingPositionInput", ItemsSource = new[] { "Avant", "Après" }, SelectedIndex = 1, HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly ComboBox _reference = new()
    {
        Name = "TimingReferenceInput", PlaceholderText = "Choisir la bougie", HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly Button _pick = new() { Name = "TimingPickButton", Content = "Choisir sur le graphique" };
    private readonly Control _timeRow, _dateRow, _zoneRow, _positionRow, _referenceRow;
    private readonly CandleTimingChoice[] _choices;
    private readonly Action? _pickReference;
    private readonly Guid? _unknown;

    /// <param name="references">Candles that can be the reference of a relative time.</param>
    /// <param name="zone">Zone proposed while the candle has no constraint.</param>
    /// <param name="pickReference">Lets the user click the reference on the chart; null where there is none.</param>
    internal CandleTimingEditor(CandleTiming? initial, IEnumerable<CandleTimingChoice> references, string zone, Action? pickReference)
    {
        Spacing = 8;
        _choices = references.ToArray();
        _pickReference = pickReference;
        _mode.SelectedIndex = initial == null ? 0 : 1 + (int)initial.Mode;
        _time.Text = initial?.Time?.ToString(initial.Time.Value.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture);
        _date.SelectedDate = initial?.Date?.ToDateTime(TimeOnly.MinValue);
        _zone.SelectedItem = initial?.Zone ?? zone;
        ToolTip.SetTip(_zone, "Le graphique principal affiche l'heure UTC.");
        _reference.ItemsSource = _choices;
        if (initial?.Relation is { } relation)
        {
            _relative.IsChecked = true;
            _position.SelectedIndex = (int)relation.Position;
            _reference.SelectedItem = _choices.FirstOrDefault(c => c.CandleId == relation.CandleId);
            // A reference that can no longer be offered is kept as it is until another one is chosen.
            if (_reference.SelectedItem == null)
            {
                _unknown = relation.CandleId;
                _reference.PlaceholderText = "⚠ Référence introuvable";
            }
        }
        _pick.Click += (_, _) => _pickReference?.Invoke();
        Children.Add(Row("Temps", _mode));
        Children.Add(_timeRow = Row("Heure", _time));
        Children.Add(_dateRow = Row("Date", _date));
        Children.Add(_zoneRow = Row("Fuseau", _zone));
        Children.Add(_relative);
        Children.Add(_positionRow = Row("Position", _position));
        Children.Add(_referenceRow = Row("Référence", _reference));
        Children.Add(_pick);
        _mode.SelectionChanged += (_, _) => Refresh();
        _relative.IsCheckedChanged += (_, _) => Refresh();
        _reference.SelectionChanged += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Chooses the reference clicked on the chart; false when it cannot be one.</summary>
    internal bool SelectReference(Guid candleId)
    {
        if (_choices.FirstOrDefault(c => c.CandleId == candleId) is not { } choice) return false;
        _reference.SelectedItem = choice;
        return true;
    }

    /// <summary>The constraint entered (null: none), or what is missing.</summary>
    internal (CandleTiming? Timing, string? Problem) Read()
    {
        if (_mode.SelectedIndex <= 0) return (null, null);
        var mode = (CandleTimingMode)(_mode.SelectedIndex - 1);
        TimeOnly? time = null;
        if (mode != CandleTimingMode.Date)
        {
            if (!TimeOnly.TryParseExact(_time.Text?.Trim(), ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed)) return (null, "Indiquez une heure au format HH:mm.");
            time = parsed;
        }
        DateOnly? date = mode != CandleTimingMode.Time && _date.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;
        CandleTimingRelation? relation = null;
        if (mode == CandleTimingMode.Time && _relative.IsChecked == true)
        {
            if (((_reference.SelectedItem as CandleTimingChoice)?.CandleId ?? _unknown) is not Guid id)
                return (null, "Choisissez la bougie de référence.");
            relation = new(id, (CandleTimingPosition)Math.Max(0, _position.SelectedIndex));
        }
        var timing = new CandleTiming(mode, _zone.SelectedItem as string ?? "", time, date, relation);
        return (timing, CandleTimingRules.Problem(timing));
    }

    private void Refresh()
    {
        int mode = _mode.SelectedIndex;
        _timeRow.IsVisible = mode is 1 or 3;
        _dateRow.IsVisible = mode is 2 or 3;
        _zoneRow.IsVisible = mode > 0;
        _relative.IsVisible = mode == 1 && (_choices.Length > 0 || _unknown != null);
        bool relative = _relative.IsVisible && _relative.IsChecked == true;
        _positionRow.IsVisible = _referenceRow.IsVisible = relative;
        _pick.IsVisible = relative && _pickReference != null;
        // Within a sequence, the order of the candles already says which one comes first.
        var imposed = (_reference.SelectedItem as CandleTimingChoice)?.Position;
        _position.IsEnabled = imposed == null;
        if (imposed is { } position) _position.SelectedIndex = (int)position;
    }

    private static Grid Row(string label, Control editor)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("100,*") };
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }
}
