using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Strategy;
using BacktestApp.Timeframes;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>Journal of the attempts, statistics, funnel, display filters and navigation to the chart (phase 13).</summary>
internal sealed partial class StrategyBuilderView
{
    private const int JournalLimit = 500;

    private static readonly (StrategyMarkerFilter Filter, string Label)[] Filters =
    [
        (StrategyMarkerFilter.InProgress, "En cours"), (StrategyMarkerFilter.Invalid, "Invalides"),
        (StrategyMarkerFilter.Completed, "Toutes étapes validées"), (StrategyMarkerFilter.TakeProfit, "TP"),
        (StrategyMarkerFilter.StopLoss, "SL"), (StrategyMarkerFilter.Other, "Ambiguës / refusées")
    ];

    // Saved results of the current strategy (last stopped run), with why they may be outdated.
    private StrategyRunResult? _result;
    private StackPanel? _journal;

    /// <summary>Asks the host to centre the chart on an instant; returns false when it is not loaded.</summary>
    internal Func<long, bool>? NavigateToTime { get; set; }

    /// <summary>Attempts shown in the journal: the running ones, else the last results of this strategy.</summary>
    internal (StrategyDocument Strategy, IReadOnlyList<StrategyAttempt> Attempts)? Results =>
        Session is { } session ? (session.Runner.Strategy, session.Runner.Attempts)
        : _result is { } saved && _current is { } current && saved.StrategyId == current.Id
            ? (current, saved.Attempts) : null;

    internal StrategyRunResult? SavedResult => _result;

    private void LoadResults()
    {
        _result = null;
        _fastRunner = null;
        if (_current == null) return;
        try { _result = _results.Load(_current.Id); }
        catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error))
        {
            SetStatus($"Résultats illisibles : {error.Message}");
        }
    }

    private void SaveResults(StrategyRunner runner, string done = "Exécution arrêtée")
    {
        var result = StrategyRunResult.From(runner, _patternVersions, runner.BarDurationNanoseconds, DateTimeOffset.UtcNow);
        try
        {
            _results.Save(result);
            SetStatus($"{done} : {result.Attempts.Length} tentative(s) enregistrée(s).");
        }
        catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error))
        {
            SetStatus($"{done}, résultats non enregistrés : {error.Message}");
        }
        if (_current?.Id == result.StrategyId) _result = result;
    }

    internal static string FormatInstant(long nanoseconds)
    {
        var (local, _) = StrategyTime.ToLocal(nanoseconds, StrategyTime.NewYork);
        return $"{StrategyTime.FormatUtc(nanoseconds)} ({local.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} {StrategyTime.NewYork})";
    }

    internal static string OutcomeLabel(StrategyAttemptOutcome outcome) => outcome switch
    {
        StrategyAttemptOutcome.Active => "en cours",
        StrategyAttemptOutcome.Invalidated => "invalide",
        StrategyAttemptOutcome.Expired => "expirée",
        StrategyAttemptOutcome.Completed => "toutes étapes validées",
        StrategyAttemptOutcome.TakeProfit => "TP atteint",
        StrategyAttemptOutcome.StopLoss => "SL atteint",
        StrategyAttemptOutcome.Ambiguous => "SL et TP dans la même bougie",
        _ => "position refusée"
    };

    private static string Money(decimal value) => value.ToString("+#,##0.00;-#,##0.00;0.00", CultureInfo.InvariantCulture) + " $";

    internal void SetMarkerFilter(StrategyMarkerFilter filter)
    {
        MarkerFilter = filter;
        // Display settings are saved with the strategy, without marking it modified.
        if (_current != null && _current.Markers != filter)
        {
            bool saved = !_dirty && _saved.Any(s => s.Id == _current.Id);
            _current = _current with { Markers = filter };
            if (saved)
            {
                try { _store.Save(_current); _saved = _store.LoadAll(); }
                catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error)) { SetStatus(error.Message); }
            }
            else _dirty = _current != null;
        }
        RefreshJournal();
        SessionChanged?.Invoke();
    }

    private Control? JournalCard()
    {
        if (Results is not { } results) return null;
        _journal = new StackPanel { Spacing = 4 };
        FillJournal(results.Strategy, results.Attempts);
        return Card(_journal, "JournalCard");
    }

    private void RefreshJournal()
    {
        if (_journal == null || Results is not { } results) return;
        FillJournal(results.Strategy, results.Attempts);
    }

    private void FillJournal(StrategyDocument strategy, IReadOnlyList<StrategyAttempt> attempts)
    {
        var panel = _journal!;
        panel.Children.Clear();
        panel.Children.Add(new TextBlock { Text = "Journal et statistiques", FontWeight = FontWeight.SemiBold });
        if (Session == null && _result is { } saved)
        {
            panel.Children.Add(Muted($"Résultats enregistrés le {saved.RunAtUtc:yyyy-MM-dd HH:mm} UTC · {saved.Bars} bougie(s)" +
                (saved.FirstBarNanoseconds is long first && saved.LastBarNanoseconds is long last
                    ? $" du {StrategyTime.FormatUtc(first)} au {StrategyTime.FormatUtc(last)}" : "") +
                (saved.BarDurationNanoseconds % 1_000_000_000L == 0 && saved.BarDurationNanoseconds > 0
                    ? $" · base {TimeframeCatalog.Label((int)(saved.BarDurationNanoseconds / 1_000_000_000L))}" : "") +
                (saved.ChartTimeframeSeconds is int chart ? $" · graphique {TimeframeCatalog.Label(chart)}" : "") +
                (saved.StepTimeframes is { Length: > 0 } frames
                    ? " · étapes " + string.Join(" → ", frames.Select(TimeframeCatalog.Label)) : "")));
            if (_current != null && saved.Staleness(_current, _patternVersions) is string stale) panel.Children.Add(Problem(stale));
        }
        var stats = StrategyStatistics.From(strategy, attempts);
        panel.Children.Add(new TextBlock
        {
            Name = "StatisticsSummary", TextWrapping = TextWrapping.Wrap,
            Text = $"{stats.Attempts} tentative(s) · {stats.Invalid} invalide(s) · {stats.AllStepsValidated} toutes étapes validées · " +
                $"{stats.TakeProfit} TP · {stats.StopLoss} SL · {stats.Ambiguous} ambiguë(s) · {stats.Rejected} refusée(s) · {stats.InProgress} en cours"
        });
        panel.Children.Add(Muted("Entonnoir de validation"));
        for (int i = 0; i < stats.Steps.Count; i++)
        {
            var step = stats.Steps[i];
            string rate = step.ValidationRate is double r ? $"{r:0.#} %" : "—";
            panel.Children.Add(new TextBlock
            {
                FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Text = $"Étape {i + 1} — {step.Name} : validée {step.Validated}/{step.Reached} ({rate}) · invalidée {step.Invalidated} · expirée {step.Expired}"
            });
        }
        var money = stats.Financial;
        if (money.Trades > 0)
            panel.Children.Add(new TextBlock
            {
                Name = "FinancialSummary", FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Text = $"Positions clôturées : {money.Trades} · gain {money.WinRate:0.#} % · net {Money(money.Net)} · " +
                    $"profit factor {(money.ProfitFactor is decimal pf ? pf.ToString("0.00", CultureInfo.InvariantCulture) : "—")} · " +
                    $"espérance {(money.Expectancy is decimal e ? Money(e) : "—")} · drawdown max {Money(-money.MaxDrawdown)} · " +
                    $"RR moyen {(money.AverageRiskReward is decimal rr ? rr.ToString("0.00", CultureInfo.InvariantCulture) : "—")}"
            });
        foreach (var (reason, count) in stats.FailureReasons.Take(5))
            panel.Children.Add(Muted($"Motif d'échec ×{count} : {reason}"));

        var filters = new WrapPanel();
        foreach (var (filter, label) in Filters)
        {
            var box = new CheckBox { Content = label, IsChecked = (MarkerFilter & filter) != 0, Margin = new Thickness(0, 0, 8, 0) };
            box.Click += (_, _) => SetMarkerFilter(box.IsChecked == true ? MarkerFilter | filter : MarkerFilter & ~filter);
            filters.Children.Add(box);
        }
        panel.Children.Add(filters);

        var shown = attempts.Where(a => (StrategyChartLayer.Category(a) & MarkerFilter) != 0)
            .OrderByDescending(a => a.Number).Take(JournalLimit).ToArray();
        var list = new ListBox
        {
            Name = "AttemptList", MaxHeight = 220,
            ItemsSource = shown.Select(a => new AttemptEntry(a, strategy.Steps.Length)).ToArray()
        };
        var details = new StackPanel { Spacing = 2 };
        list.SelectionChanged += (_, _) =>
        {
            details.Children.Clear();
            if (list.SelectedItem is not AttemptEntry entry) return;
            HighlightedAttempt = entry.Attempt.Number;
            SessionChanged?.Invoke();
            ShowAttempt(details, strategy, entry.Attempt);
        };
        if (shown.Length < attempts.Count)
            panel.Children.Add(Muted($"{shown.Length} tentative(s) affichée(s) sur {attempts.Count} (filtres, {JournalLimit} au plus)."));
        panel.Children.Add(list);
        panel.Children.Add(details);
    }

    private sealed record AttemptEntry(StrategyAttempt Attempt, int Steps)
    {
        public override string ToString() =>
            $"#{Attempt.Number} · {FormatInstant(Attempt.StartedAtNanoseconds)} · {OutcomeLabel(Attempt.Outcome)} · " +
            $"{Attempt.Bindings.Length}/{Steps} étape(s)" +
            (Attempt.Position?.ProfitAndLoss is decimal pnl ? $" · {Money(pnl)}" : "") +
            (Attempt.Reason is { } reason && Attempt.Outcome != StrategyAttemptOutcome.TakeProfit &&
             Attempt.Outcome != StrategyAttemptOutcome.StopLoss ? $" · {reason}" : "");
    }

    private void ShowAttempt(StackPanel details, StrategyDocument strategy, StrategyAttempt attempt)
    {
        string StepName(Guid? id) => id is Guid step && strategy.Steps.FirstOrDefault(s => s.Id == step) is { } found
            ? found.Name : "";
        foreach (var transition in attempt.Transitions)
            details.Children.Add(new TextBlock
            {
                FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Text = $"{FormatInstant(transition.TimeNanoseconds)} · {transition.Kind} · {StepName(transition.StepId)} · {transition.Detail}"
            });
        if (attempt.Position is { } position)
            details.Children.Add(Muted($"Position : entrée {position.EntryPrice?.ToString(CultureInfo.InvariantCulture) ?? "—"} · " +
                $"SL {position.StopLoss.ToString(CultureInfo.InvariantCulture)} · TP {position.TakeProfit?.ToString(CultureInfo.InvariantCulture) ?? "—"} · " +
                $"sortie {position.ExitPrice?.ToString(CultureInfo.InvariantCulture) ?? "—"} · RR {position.RiskReward?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"}"));
        details.Children.Add(ButtonFor("Voir sur le graphique", () =>
        {
            bool shown = NavigateToTime?.Invoke(attempt.StartedAtNanoseconds) == true;
            SetStatus(shown ? $"Tentative {attempt.Number} centrée sur le graphique."
                : "Aucune bougie à cet instant sur le graphique (autre contrat, autre jeu de données ou après le curseur Replay).");
        }, "ShowAttemptOnChartButton"));
    }
}
