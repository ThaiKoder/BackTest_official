using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace BacktestApp.Views;

internal sealed class PreviousCandleCountWindow : Window
{
    private readonly NumericUpDown _count;
    private readonly TextBlock _error;

    internal PreviousCandleCountWindow(int currentCount)
    {
        Title = "Nombre de bougies précédentes";
        Width = 390;
        Height = 220;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _count = new NumericUpDown
        {
            Name = "PreviousCandleCountInput",
            Minimum = 0,
            Maximum = int.MaxValue,
            Increment = 1,
            FormatString = "0",
            Value = currentCount,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _error = new TextBlock
        {
            Foreground = Brushes.IndianRed,
            TextWrapping = TextWrapping.Wrap
        };

        var cancel = new Button { Content = "Annuler" };
        cancel.Click += (_, _) => Close(null);
        var apply = new Button { Content = "Appliquer" };
        apply.Click += (_, _) => Apply();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, apply }
        };
        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = "Bougies historiques à afficher avant N",
                    FontWeight = FontWeight.SemiBold
                },
                _count,
                new TextBlock
                {
                    Text = "X = 0 conserve uniquement la bougie courante N.",
                    Foreground = Brushes.Gray,
                    TextWrapping = TextWrapping.Wrap
                },
                _error,
                buttons
            }
        };
    }

    internal void Test_SetValue(decimal value) => _count.Value = value;

    internal int? Test_CreateResult() => CreateResult();

    private void Apply()
    {
        int? result = CreateResult();
        if (result is int count)
        {
            Close(count);
        }
    }

    private int? CreateResult()
    {
        decimal value = _count.Value ?? -1;
        if (value < 0 || decimal.Truncate(value) != value || value > int.MaxValue)
        {
            _error.Text = "Saisissez un entier positif ou nul.";
            return null;
        }

        _error.Text = string.Empty;
        return decimal.ToInt32(value);
    }
}
