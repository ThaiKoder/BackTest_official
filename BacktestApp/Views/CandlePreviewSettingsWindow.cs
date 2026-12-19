using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using BacktestApp.Controls;
using BacktestApp.Windowing;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;

namespace BacktestApp.Views;

/// <summary>
/// Settings of a candle: its prices, its direction where the caller has no other way to set it, its temporal constraint
/// where the caller offers one (<see cref="CandleTimingEditor"/>). What is not shown keeps its original value.
/// </summary>
internal sealed class CandlePreviewSettingsWindow : PopupWindow<CandlePreviewConfiguration>
{
    internal WrapPanel ConditionActions { get; } = new();

    /// <summary>Null when the caller gives no references: the constraint of the candle is then kept as it is.</summary>
    internal CandleTimingEditor? Timing { get; }

    private readonly CandlePreviewConfiguration _original;
    private readonly ComboBox _direction;
    private readonly NumericUpDown _open;
    private readonly NumericUpDown _high;
    private readonly NumericUpDown _low;
    private readonly NumericUpDown _close;
    private readonly TextBlock _error;

    internal CandlePreviewSettingsWindow(CandlePreviewConfiguration candle, IEnumerable<CandleTimingChoice>? references = null,
        bool showDirection = true, Action<CandlePreviewSettingsWindow>? pickReference = null, string zone = CandleTimingRules.ChartZone)
    {
        ArgumentNullException.ThrowIfNull(candle);
        _original = candle;
        Title = $"Paramètres · {candle.ReferenceLabel}";
        Width = 360;
        Height = (references == null ? 540 : 640) + TitleBarHeight;
        CanResize = false;

        _direction = new ComboBox
        {
            ItemsSource = Enum.GetValues<CandleDirectionConstraint>(),
            SelectedItem = candle.Direction,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _open = Number(candle.Open);
        _high = Number(candle.High);
        _low = Number(candle.Low);
        _close = Number(candle.Close);
        if (references != null) Timing = new CandleTimingEditor(candle.Timing, references, zone, pickReference == null ? null : () => pickReference(this));
        _error = new TextBlock { Classes = { "popup-error" } };
        var fields = new StackPanel { Spacing = 8, Margin = new Thickness(18) };
        fields.Children.Add(new TextBlock
        {
            Text = candle.ReferenceLabel,
            FontSize = 18,
            FontWeight = Avalonia.Media.FontWeight.SemiBold
        });
        if (showDirection) fields.Children.Add(Field("Direction", _direction));
        fields.Children.Add(Field("Open", _open));
        fields.Children.Add(Field("High", _high));
        fields.Children.Add(Field("Low", _low));
        fields.Children.Add(Field("Close", _close));
        if (Timing != null) fields.Children.Add(Timing);
        fields.Children.Add(_error);
        fields.Children.Add(ConditionActions);
        fields.Children.Add(new TextBlock
        {
            Text = "Les prix servent à la prévisualisation. " + (showDirection ? "La direction ajuste automatiquement Open et Close."
                : "La direction se règle en cliquant la bougie sur le graphique."),
            Classes = { "popup-hint" }
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        var cancel = new Button { Content = "Annuler" };
        cancel.Click += (_, _) => Close();
        var apply = new Button { Content = "Appliquer" };
        apply.Click += (_, _) => Apply();
        buttons.Children.Add(cancel);
        buttons.Children.Add(apply);
        fields.Children.Add(buttons);
        Content = new ScrollViewer
        {
            Content = fields,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
    }

    internal CandlePreviewConfiguration? Test_CreateResult() => CreateResult();
    internal void Test_SetValues(
        CandleDirectionConstraint direction,
        decimal open,
        decimal high,
        decimal low,
        decimal close)
    {
        _direction.SelectedItem = direction;
        _open.Value = open;
        _high.Value = high;
        _low.Value = low;
        _close.Value = close;
    }

    private void Apply()
    {
        CandlePreviewConfiguration? result = CreateResult();
        if (result is not null)
        {
            CloseWith(result);
        }
    }

    internal CandlePreviewConfiguration? CreateResult()
    {
        if (_open.Value is not decimal open || _high.Value is not decimal high ||
            _low.Value is not decimal low || _close.Value is not decimal close ||
            _direction.SelectedItem is not CandleDirectionConstraint direction)
        {
            _error.Text = "Sélectionnez une direction et renseignez les quatre prix.";
            return null;
        }
        var (timing, problem) = Timing?.Read() ?? (_original.Timing, null);
        if (problem != null)
        {
            _error.Text = problem;
            return null;
        }
        var result = _original with
        {
            Timing = timing,
            Open = open,
            High = high,
            Low = low,
            Close = close,
            Direction = direction,
            IsOhlcExplicitlyModified =
                open != _original.Open || high != _original.High ||
                low != _original.Low || close != _original.Close ||
                _original.IsOhlcExplicitlyModified
        };
        if (!result.IsValid)
        {
            _error.Text = "OHLC invalides : High doit couvrir Open/Close et Low doit être inférieur.";
            return null;
        }
        _error.Text = string.Empty;
        return result;
    }

    private static NumericUpDown Number(decimal value) => new()
    {
        Value = value,
        Minimum = -1_000_000_000m,
        Maximum = 1_000_000_000m,
        Increment = 1m,
        FormatString = "0.####"
    };

    private static Control Field(string label, Control editor)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("100,*") };
        grid.Children.Add(new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        return grid;
    }
}
