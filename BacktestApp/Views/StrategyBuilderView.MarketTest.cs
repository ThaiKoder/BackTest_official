using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using LucideAvalonia.Enum;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;

namespace BacktestApp.Views;

/// <summary>
/// « Tester sur le marché »: the pattern being built is evaluated on the closed bars of the main chart, which shows
/// where it is detected. A toggle of the toolbar opens a floating bar (current candle, outcomes with their counts,
/// previous / next); the result follows every change of the pattern, the Replay and the timeframe.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    private readonly ToggleButton _marketTool = new() { Name = "ScenarioMarketTestButton", Margin = new Thickness(3) };
    private readonly Border _marketBar = new() { Name = "MarketTestBar", IsVisible = false };
    private readonly TextBlock _marketCurrent = new() { Name = "MarketTestCurrent", VerticalAlignment = VerticalAlignment.Center };
    private readonly Decorator _marketOutcomes = new();
    private readonly TextBlock _marketRank = new() { Name = "MarketTestRank", VerticalAlignment = VerticalAlignment.Center };
    private Button _marketPrevious = null!, _marketNext = null!;
    private (string Pattern, int Count, long First, long Last)? _marketKey;
    private bool _marketAgain;

    /// <summary>Detections drawn on the main chart; null when the tool is off or nothing can be tested.</summary>
    internal PatternMarketTest? MarketTest { get; private set; }

    internal Border MarketTestBar => _marketBar;

    /// <summary>The scan in progress (completed when there is none).</summary>
    internal Task MarketScan { get; private set; } = Task.CompletedTask;

    private Control[] MarketTestInputs()
    {
        _marketTool.IsCheckedChanged += (_, _) => RefreshMarketTest();
        _marketPrevious = IconButton("Précédente", LucideIconNames.ChevronLeft, () => StepMarketTest(-1), "MarketTestPreviousButton");
        _marketNext = IconButton("Suivante", LucideIconNames.ChevronRight, () => StepMarketTest(1), "MarketTestNextButton");
        return [_marketCurrent, _marketOutcomes, _marketPrevious, _marketRank, _marketNext];
    }

    /// <summary>Tests the pattern again when it, or the bars of the main chart, changed. Called after each of them.</summary>
    internal void RefreshMarketTest()
    {
        if (_marketTool.IsChecked != true)
        {
            _marketBar.IsVisible = false;
            ShowMarketTest(null);
            return;
        }
        _marketBar.IsVisible = true;
        if (MarketChart?.Invoke() is not { } chart) { Explain("Aucun graphique principal ouvert."); return; }
        if (PatternTarget() is not { PatternId: Guid id } target || !Resolved.TryGetValue(id, out var pattern))
        {
            Explain("Sélectionnez des bougies ou une étape à pattern.");
            return;
        }
        if (CandleTimingRules.External(pattern.Sequence).FirstOrDefault() is { } external)
        {
            Explain($"{external.ReferenceLabel} dépend d'une bougie d'un autre objet : testez la stratégie entière.");
            return;
        }
        try
        {
            var (current, result) = chart.EvaluateDisplayedPattern(pattern.Sequence, pattern.Validate());
            _marketCurrent.Text = current == null ? "Bougie actuelle : indisponible" : PatternMarketTest.OutcomeOf(result) switch
            {
                PatternMarketOutcome.Detected => "Bougie actuelle : ✓ détecté",
                PatternMarketOutcome.NotDetected => "Bougie actuelle : ✗ non détecté",
                PatternMarketOutcome.Missing => "Bougie actuelle : historique insuffisant",
                _ => "Bougie actuelle : calcul impossible"
            };
            ToolTip.SetTip(_marketCurrent, current is not { } n ? result.Label
                : $"« {target.Name} » sur N {DateTimeOffset.FromUnixTimeMilliseconds(n.TimestampNanoseconds / 1_000_000):yyyy-MM-dd HH:mm:ss} UTC" +
                  $"{(n.IsClosed ? "" : " (bougie en formation)")}\nO {n.Open}   H {n.High}   L {n.Low}   C {n.Close}" +
                  (result.Error == null ? "" : $"\n{result.Error}"));
            if (!MarketScan.IsCompleted) { _marketAgain = true; return; }    // Scanned again with the latest state.
            var bars = chart.CaptureClosedHistory();
            if (bars.Length == 0) { Explain("Aucune bougie clôturée sur le graphique principal."); return; }
            var key = (pattern.ToJson(), bars.Length, bars[0].TimestampNanoseconds, bars[^1].TimestampNanoseconds);
            if (key == _marketKey && MarketTest != null) return;
            bool samePattern = key.Item1 == _marketKey?.Pattern;
            _marketKey = key;
            MarketScan = ScanMarket(pattern, bars, chart.ActiveCandleDurationNanoseconds, samePattern);
        }
        catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error)) { Explain(error.Message); }

        void Explain(string message)
        {
            _marketCurrent.Text = message;
            ToolTip.SetTip(_marketCurrent, null);
            ShowMarketTest(null);
        }
    }

    private async Task ScanMarket(PatternDocument pattern, PriceActionCandle[] bars, long duration, bool samePattern)
    {
        _marketAgain = false;
        try
        {
            var placements = new Dictionary<int, IReadOnlyList<int>>();
            var outcomes = await Task.Run(() => PatternPreviewEvaluator.EvaluateHistory(pattern.Sequence, pattern.Validate(), bars,
                    default, duration, placements)
                .Select(PatternMarketTest.OutcomeOf).ToImmutableArray());
            if (_marketTool.IsChecked == true && _marketKey != null)
            {
                var test = new PatternMarketTest([.. bars], outcomes, pattern.Sequence.PreviousCandleCount,
                    MarketTest?.Shown ?? PatternMarketOutcome.Detected) { Placements = placements };
                // The bar in focus is kept while the Replay advances, never across two versions of the pattern.
                if (samePattern && MarketTest is { Focus: int focus } previous)
                {
                    int same = Array.FindIndex(bars, b => b.TimestampNanoseconds == previous.Bars[focus].TimestampNanoseconds);
                    if (same >= 0 && outcomes[same] == test.Shown) test = test with { Focus = same };
                }
                ShowMarketTest(test);
            }
        }
        catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error) || error is ArgumentException)
        {
            _marketCurrent.Text = $"Test impossible : {error.Message}";
            ShowMarketTest(null);
        }
        if (_marketAgain)
            Avalonia.Threading.Dispatcher.UIThread.Post(RefreshMarketTest);
    }

    private void ShowMarketTest(PatternMarketTest? test)
    {
        bool changed = test != MarketTest;
        MarketTest = test;
        if (test == null) _marketKey = null;
        _marketOutcomes.IsVisible = _marketPrevious.IsVisible = _marketRank.IsVisible = _marketNext.IsVisible = test != null;
        if (test != null)
        {
            // Outcomes that never happen are not offered, except the two everybody looks for.
            var options = new[]
            {
                (PatternMarketOutcome.Detected, "Détectés"), (PatternMarketOutcome.NotDetected, "Non détectés"),
                (PatternMarketOutcome.Missing, "Indisponibles"), (PatternMarketOutcome.Invalid, "Invalides")
            }.Select(o => (o.Item1, Label: o.Item2, Count: test.Count(o.Item1)))
                .Where(o => o.Count > 0 || o.Item1 is PatternMarketOutcome.Detected or PatternMarketOutcome.NotDetected || o.Item1 == test.Shown)
                .Select(o => (o.Item1, $"{o.Label} {o.Count}")).ToArray();
            _marketOutcomes.Child = Segments("MarketTestOutcomes", options, test.Shown, outcome =>
            {
                if (MarketTest is { } shown) ShowMarketTest(shown with { Shown = outcome, Focus = null });
            });
            int count = test.Count(test.Shown);
            _marketRank.Text = $"{(test.Focus == null ? "–" : test.FocusRank)} / {count}";
            _marketPrevious.IsEnabled = _marketNext.IsEnabled = count > 0;
        }
        if (changed) SessionChanged?.Invoke();
    }

    /// <summary>Frames the previous or next bar of the shown outcome on the main chart and centres it there.</summary>
    internal void StepMarketTest(int direction)
    {
        if (MarketTest is not { } test) return;
        test = test.Step(direction);
        ShowMarketTest(test);
        if (test.Focus is int focus && MarketChart?.Invoke()?.CenterOnTimestamp(test.Bars[focus].TimestampNanoseconds) != true)
            SetScenarioStatus("Cette bougie n'est plus affichable sur le graphique principal.");
    }
}
