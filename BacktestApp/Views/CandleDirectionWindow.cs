using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MarketData.Core.PriceAction;
using System;

namespace BacktestApp.Views;

internal sealed class CandleDirectionWindow : Window
{
    private readonly ComboBox _direction;

    internal CandleDirectionWindow(CandlePreviewConfiguration candle)
    {
        ArgumentNullException.ThrowIfNull(candle);
        Title = $"Direction · {candle.ReferenceLabel}";
        Width = 360;
        Height = 210;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _direction = new ComboBox
        {
            Name = "CandleDirectionInput",
            ItemsSource = Enum.GetValues<CandleDirectionConstraint>(),
            SelectedItem = candle.Direction,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var cancel = new Button { Content = "Annuler" };
        cancel.Click += (_, _) => Close(null);
        var apply = new Button { Content = "Appliquer" };
        apply.Click += (_, _) => Close(SelectedDirection);

        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = candle.ReferenceLabel,
                    FontSize = 18,
                    FontWeight = FontWeight.SemiBold
                },
                new TextBlock { Text = "Restriction directionnelle" },
                _direction,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, apply }
                }
            }
        };
    }

    internal CandleDirectionConstraint SelectedDirection =>
        _direction.SelectedItem is CandleDirectionConstraint direction
            ? direction
            : CandleDirectionConstraint.Both;

    internal void Test_SetDirection(CandleDirectionConstraint direction) =>
        _direction.SelectedItem = direction;
}
