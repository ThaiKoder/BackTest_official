using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Timeframes;
using BacktestApp.Windowing;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// What the settings window shows for one indicator instance. Optional sections are
/// shown only when the indicator supports them (a rectangle pattern has a display
/// limit, a standard indicator does not); a future indicator adds its own capability
/// flags here instead of a new window.
/// </summary>
internal sealed record IndicatorSettingsRequest(
    string Name,
    IndicatorSettings Current,
    int ChartTimeframeSeconds,
    int? BaseIntervalSeconds,
    bool HasVisibility,
    bool HasOccurrenceLimit,
    string? FixedTimeframeReason = null);

/// <summary>
/// Common settings window of the indicators of the chart, opened from the active
/// indicator list (right click → Paramètres). It edits a copy: nothing is recomputed
/// while choices change; <c>Appliquer</c> validates and returns the settings,
/// <c>Annuler</c> keeps the previous configuration entirely.
/// </summary>
internal sealed partial class IndicatorSettingsWindow : PopupWindow<IndicatorSettings?>
{
    private sealed record Option(int? Seconds, string Label, TimeframeAvailability Availability);

    private readonly IndicatorSettingsRequest _request;
    private readonly ComboBox _timeframe;
    private readonly TextBlock _effective = new() { Name = "EffectiveTimeframeText", Classes = { "popup-hint" } };
    private readonly CheckBox _visible = new() { Name = "IndicatorVisibleInput", Content = "Afficher sur le graphique" };
    private readonly ComboBox _limitMode = new()
    {
        Name = "OccurrenceLimitModeInput", ItemsSource = new[] { "Illimité", "Limité" }, MinWidth = 110
    };
    private readonly NumericUpDown _limit = new()
    {
        Name = "OccurrenceLimitInput", Minimum = 1, Increment = 1, FormatString = "0", Width = 120
    };
    private readonly TextBlock _error = new() { Name = "IndicatorSettingsError", Classes = { "popup-error" }, TextWrapping = TextWrapping.Wrap };
    private readonly List<Option> _options;

    internal IndicatorSettingsWindow(IndicatorSettingsRequest request)
    {
        _request = request;
        Title = $"Paramètres — {request.Name}";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;

        string chart = TimeframeCatalog.Label(request.ChartTimeframeSeconds);
        _options = [new(null, $"Graphique actuel ({chart})", TimeframeAvailability.Available),
            .. TimeframeCatalog.Choices(request.BaseIntervalSeconds).Select(c => new Option(c.Seconds, c.Label, c.Availability))];
        // A saved timeframe absent from the standard list is shown as it is, never replaced.
        if (request.Current.TimeframeSeconds is int saved && _options.All(o => o.Seconds != saved))
            _options.Add(new(saved, TimeframeCatalog.Label(saved), TimeframeCatalog.Availability(saved, request.BaseIntervalSeconds)));
        _timeframe = new ComboBox
        {
            Name = "IndicatorTimeframeInput",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = _options.Select(Item).ToArray(),
            SelectedIndex = Math.Max(0, _options.FindIndex(o => o.Seconds == request.Current.TimeframeSeconds))
        };
        AutomationProperties.SetName(_timeframe, "Timeframe de l'indicateur");
        _timeframe.SelectionChanged += (_, _) => RefreshEffective();
        if (request.FixedTimeframeReason != null) _timeframe.IsEnabled = false;

        var content = new StackPanel { Margin = new Thickness(18), Spacing = 10 };
        content.Children.Add(new TextBlock { Text = "Timeframe de calcul", FontWeight = FontWeight.SemiBold });
        content.Children.Add(_timeframe);
        content.Children.Add(_effective);
        if (request.FixedTimeframeReason is string reason)
            content.Children.Add(new TextBlock { Text = reason, Classes = { "popup-hint" }, TextWrapping = TextWrapping.Wrap });
        if (request.HasOccurrenceLimit)
        {
            _limitMode.SelectedIndex = request.Current.MaxOccurrences == null ? 0 : 1;
            _limit.Value = request.Current.MaxOccurrences ?? 3;
            _limit.IsVisible = request.Current.MaxOccurrences != null;
            _limitMode.SelectionChanged += (_, _) => _limit.IsVisible = _limitMode.SelectedIndex == 1;
            content.Children.Add(new TextBlock { Text = "Occurrences affichées", FontWeight = FontWeight.SemiBold });
            content.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _limitMode, _limit } });
            content.Children.Add(new TextBlock
            {
                Text = "Limite d'affichage uniquement : les détections et les stratégies ne sont jamais limitées.",
                Classes = { "popup-hint" }, TextWrapping = TextWrapping.Wrap
            });
        }
        if (request.HasVisibility)
        {
            _visible.IsChecked = request.Current.Visible;
            content.Children.Add(_visible);
        }
        if (request.Current.Footprint is { } options)
            content.Children.Add(FootprintEditor(options));
        content.Children.Add(_error);
        var cancel = new Button { Name = "CancelIndicatorSettingsButton", Content = "Annuler" };
        cancel.Click += (_, _) => Close();
        var apply = new Button { Name = "ApplyIndicatorSettingsButton", Content = "Appliquer" };
        apply.Click += (_, _) => Apply();
        content.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Children = { cancel, apply }
        });
        Content = content;
        RefreshEffective();
    }

    private static ComboBoxItem Item(Option option)
    {
        var item = new ComboBoxItem
        {
            Content = option.Availability.IsAvailable ? option.Label : $"{option.Label} — indisponible",
            IsEnabled = option.Availability.IsAvailable
        };
        if (option.Availability.Reason is string reason) ToolTip.SetTip(item, reason);
        return item;
    }

    private Option Selected => _options[Math.Max(0, _timeframe.SelectedIndex)];

    private void RefreshEffective()
    {
        var option = Selected;
        string chart = TimeframeCatalog.Label(_request.ChartTimeframeSeconds);
        _effective.Text = option.Seconds is int seconds
            ? $"Calcul en {TimeframeCatalog.Label(seconds)}, indépendant du graphique."
              + (option.Availability.IsAvailable ? "" : $" Indisponible : {option.Availability.Reason}")
            : $"Suit le graphique : calcul actuellement en {chart}, recalculé à chaque changement de timeframe.";
    }

    internal void Test_SelectTimeframe(int? seconds) => _timeframe.SelectedIndex = _options.FindIndex(o => o.Seconds == seconds);
    internal void Test_SetLimit(int? maximum)
    {
        _limitMode.SelectedIndex = maximum == null ? 0 : 1;
        if (maximum is int value) _limit.Value = value;
    }
    internal void Test_SetVisible(bool visible) => _visible.IsChecked = visible;
    internal IReadOnlyList<(string Label, bool Enabled)> Test_Options =>
        _options.Select(o => (o.Label, o.Availability.IsAvailable)).ToArray();
    internal string Test_Effective => _effective.Text ?? "";
    internal string Test_Error => _error.Text ?? "";
    internal IndicatorSettings? Test_CreateResult() => CreateResult();
    internal void Test_Apply() => Apply();

    private void Apply()
    {
        if (CreateResult() is { } result) CloseWith(result);
    }

    private IndicatorSettings? CreateResult()
    {
        var option = Selected;
        if (!option.Availability.IsAvailable)
        {
            _error.Text = $"{option.Label} indisponible : {option.Availability.Reason}";
            return null;
        }
        int? maximum = _request.Current.MaxOccurrences;
        if (_request.HasOccurrenceLimit)
        {
            if (_limitMode.SelectedIndex == 1)
            {
                decimal value = _limit.Value ?? 0;
                if (value < 1 || decimal.Truncate(value) != value || value > int.MaxValue)
                {
                    _error.Text = "Saisissez un nombre entier d'occurrences supérieur ou égal à 1.";
                    return null;
                }
                maximum = decimal.ToInt32(value);
            }
            else maximum = null;
        }
        _error.Text = "";
        return new IndicatorSettings(_request.HasVisibility ? _visible.IsChecked == true : _request.Current.Visible,
            maximum, option.Seconds, _footprint);
    }
}
