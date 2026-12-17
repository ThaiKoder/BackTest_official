using BacktestApp.Controls;
using BacktestApp.Strategy;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace BacktestApp.Views;

// Fast automatic backtest (phase 15): the same runner as the visual backtest, fed in one
// go on a worker thread, with no chart refresh between bars.
internal sealed partial class StrategyBuilderView
{
    private StrategyRunner? _fastRunner;
    private Task? _fastRun;

    /// <summary>Closed bars of the whole loaded contract file under the Replay cursor; null when no chart is open.</summary>
    internal Func<StrategyReplayInput?>? FastSource { get; set; }

    /// <summary>Runner whose markers the chart draws: the visual run, else the last fast backtest of this strategy.</summary>
    internal StrategyRunner? DisplayedRunner => Session?.Runner ?? _fastRunner;

    internal bool IsFastRunning => _fastRun is { IsCompleted: false };

    /// <summary>Runs the current strategy over every closed bar of the source; completes once results are saved.</summary>
    internal Task RunFast()
    {
        if (_current == null || Session != null || IsFastRunning || Busy()) return Task.CompletedTask;
        if (FastSource?.Invoke() is not { } input || input.Closed.Count == 0)
        {
            SetStatus("Ouvrez un graphique pour lancer le backtest rapide.");
            return Task.CompletedTask;
        }
        StrategyRunner runner;
        try
        {
            runner = new StrategyRunner(_current, _patterns, _presets, FuturesInstrument.Nq, input.BarDurationNanoseconds,
                input.ChartTimeframeSeconds) { EvaluateFromNanoseconds = input.Closed[0].TimestampNanoseconds };
        }
        catch (InvalidOperationException error)
        {
            SetStatus(error.Message);
            return Task.CompletedTask;
        }
        _fastRunner = null;
        SetStatus($"Backtest rapide de « {_current.Name} » sur {input.Closed.Count} bougie(s)…");
        RefreshRun();
        SessionChanged?.Invoke();
        var bars = input.Closed;
        _fastRun = Complete(Task.Run(() => StrategyFastBacktest.Run(runner, bars)));
        return _fastRun;
    }

    private async Task Complete(Task<StrategyFastBacktestResult> work)
    {
        StrategyFastBacktestResult result;
        try { result = await work; }
        catch (Exception error)
        {
            SetStatus($"Backtest rapide interrompu : {error.Message}");
            RefreshRun();
            return;
        }
        SaveResults(result.Runner, "Backtest rapide terminé en " +
            result.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
        if (_current?.Id == result.Runner.Strategy.Id) _fastRunner = result.Runner;
        RefreshRun();
        if (_step == null) ShowFlow();
        ShowJournal(true); // The results just recorded.
        SessionChanged?.Invoke();
    }

    private string FastSummary() => IsFastRunning ? "Backtest rapide en cours…"
        : _fastRunner is { } runner
            ? $"Dernier backtest rapide : {runner.BarCount} bougie(s) · {runner.Attempts.Count} tentative(s) · " +
              $"{runner.Attempts.Count(a => a.Outcome == StrategyAttemptOutcome.TakeProfit)} TP · " +
              $"{runner.Attempts.Count(a => a.Outcome == StrategyAttemptOutcome.StopLoss)} SL"
            : "Exécute la stratégie sur toutes les bougies clôturées du contrat chargé, jusqu'au curseur du Replay, sans rendu entre les bougies.";
}
