using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BacktestApp.Views;

internal sealed class PatternHistoryWindow : Window
{
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _filter = new()
    {
        ItemsSource = new[] { "Détections", "Toutes les bougies", "Faux", "Indisponibles", "Invalides" },
        SelectedIndex = 0, IsEnabled = false, MinWidth = 180
    };
    private readonly ListBox _rows = new();
    private readonly CancellationTokenSource _stop = new();

    internal PatternHistoryWindow(PatternDocument pattern, PriceActionCandle[] history)
    {
        Title = "Historique · " + (pattern.Name.Length == 0 ? "Pattern en cours" : pattern.Name);
        Width = 820;
        Height = 520;
        MinWidth = 420;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var header = new StackPanel
        {
            Spacing = 8, Margin = new Thickness(0, 0, 0, 12),
            Children =
            {
                new TextBlock
                {
                    Text = $"{history.Length} bougies clôturées chargées · {Date(history[0])} – {Date(history[^1])} UTC",
                    TextWrapping = TextWrapping.Wrap
                },
                _summary, _filter
            }
        };
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        Content = new DockPanel { Margin = new Thickness(16), Children = { header, _rows } };
        _summary.Text = "Analyse en cours… Fermez la fenêtre pour annuler.";
        Closed += (_, _) =>
        {
            _stop.Cancel();
            _stop.Dispose();
        };
        Opened += async (_, _) => await Scan(pattern, history);
    }

    private static string Date(PriceActionCandle candle) =>
        DateTimeOffset.FromUnixTimeMilliseconds(candle.TimestampNanoseconds / 1_000_000)
            .ToString("yyyy-MM-dd HH:mm:ss");

    private async Task Scan(PatternDocument pattern, PriceActionCandle[] history)
    {
        var token = _stop.Token;
        try
        {
            var results = await Task.Run(() => PatternPreviewEvaluator.EvaluateHistory(
                pattern.Sequence, pattern.Validate(), history, token), token);
            if (token.IsCancellationRequested) return;
            int matches = results.Count(r => r.Value == true);
            int misses = results.Count(r => r.Value == false);
            int missing = results.Count(r => r.Missing);
            int invalid = results.Length - matches - misses - missing;
            _summary.Text = $"Détections {matches}    Faux {misses}    Indisponibles {missing}    Invalides {invalid}";
            _filter.SelectedIndex = matches == 0 ? 1 : 0;
            void Refresh()
            {
                bool Include(PatternResult<bool> r) => _filter.SelectedIndex switch
                {
                    0 => r.Value == true,
                    2 => r.Value == false,
                    3 => r.Missing,
                    4 => r.Value == null && !r.Missing,
                    _ => true
                };
                _rows.ItemsSource = Enumerable.Range(0, history.Length).Reverse()
                    .Where(i => Include(results[i])).Select(i =>
                    {
                        var c = history[i];
                        return $"#{i + 1}   ·   {Date(c)} UTC   ·   {results[i].Label}\nO {c.Open}    H {c.High}    L {c.Low}    C {c.Close}";
                    }).ToArray();
            }
            _filter.SelectionChanged += (_, _) => Refresh();
            _filter.IsEnabled = true;
            Refresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (PatternLibraryWindow.IsDocumentError(e))
        {
            _summary.Text = $"Analyse impossible · {e.Message}";
        }
    }
}
