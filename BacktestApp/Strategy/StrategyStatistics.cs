using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Strategy;

/// <summary>Validation funnel line of one step.</summary>
/// <param name="Reached">Attempts in which the step became active (every attempt for step 1).</param>
/// <param name="Validated">Attempts in which the step was validated.</param>
/// <param name="Invalidated">Attempts invalidated while this step was active (invalidation or broken persistence).</param>
/// <param name="Expired">Attempts whose delay ran out on this step.</param>
internal sealed record StrategyStepStatistics(Guid StepId, string Name, int Reached, int Validated, int Invalidated, int Expired)
{
    /// <summary>Validated / reached, as a percentage (null when the step was never reached).</summary>
    internal double? ValidationRate => Reached == 0 ? null : Validated * 100.0 / Reached;
}

/// <summary>Results of the closed positions (take profit or stop loss); ambiguous bars carry no PnL.</summary>
internal sealed record StrategyFinancialStatistics(
    int Trades, int Wins, int Losses, decimal GrossProfit, decimal GrossLoss, decimal Net, decimal MaxDrawdown,
    decimal? AverageRiskReward)
{
    internal double? WinRate => Trades == 0 ? null : Wins * 100.0 / Trades;
    internal decimal? ProfitFactor => GrossLoss == 0 ? null : GrossProfit / -GrossLoss;
    internal decimal? AverageWin => Wins == 0 ? null : GrossProfit / Wins;
    internal decimal? AverageLoss => Losses == 0 ? null : GrossLoss / Losses;
    internal decimal? Expectancy => Trades == 0 ? null : Net / Trades;
}

/// <summary>
/// Statistics of a run, computed from the attempts only (phase 13): counts of the four
/// main results, validation funnel per step, failure reasons and financial results.
/// </summary>
internal sealed record StrategyStatistics(
    int Attempts,
    int InProgress,
    int Invalid,
    int AllStepsValidated,
    int TakeProfit,
    int StopLoss,
    int Ambiguous,
    int Rejected,
    IReadOnlyList<StrategyStepStatistics> Steps,
    IReadOnlyList<(string Reason, int Count)> FailureReasons,
    StrategyFinancialStatistics Financial)
{
    internal static StrategyStatistics From(StrategyDocument strategy, IReadOnlyList<StrategyAttempt> attempts)
    {
        var steps = strategy.Steps;
        var funnel = steps.Select((step, index) => new StrategyStepStatistics(step.Id, step.Name,
            attempts.Count(a => a.Bindings.Length >= index),
            attempts.Count(a => a.Bindings.Length > index),
            attempts.Count(a => a.Outcome == StrategyAttemptOutcome.Invalidated && a.Bindings.Length == index),
            attempts.Count(a => a.Outcome == StrategyAttemptOutcome.Expired && a.Bindings.Length == index))).ToArray();
        var reasons = attempts.Where(a => a.IsInvalid || a.Outcome == StrategyAttemptOutcome.Rejected)
            .GroupBy(a => a.Reason ?? "Motif inconnu")
            .Select(g => (g.Key, g.Count())).OrderByDescending(r => r.Item2).ThenBy(r => r.Key, StringComparer.Ordinal).ToArray();

        var closed = attempts.Where(a => a.Position is { ProfitAndLoss: decimal } && a.Outcome is
                StrategyAttemptOutcome.TakeProfit or StrategyAttemptOutcome.StopLoss)
            .OrderBy(a => a.Position!.ExitedAtNanoseconds).ThenBy(a => a.Number).ToArray();
        decimal equity = 0, peak = 0, drawdown = 0, profit = 0, loss = 0;
        int wins = 0, losses = 0;
        foreach (var attempt in closed)
        {
            decimal pnl = attempt.Position!.ProfitAndLoss!.Value;
            if (pnl > 0) { wins++; profit += pnl; }
            else { losses++; loss += pnl; }
            equity += pnl;
            peak = Math.Max(peak, equity);
            drawdown = Math.Max(drawdown, peak - equity);
        }
        var ratios = closed.Select(a => a.Position!.RiskReward).OfType<decimal>().ToArray();
        var financial = new StrategyFinancialStatistics(closed.Length, wins, losses, profit, loss, profit + loss, drawdown,
            ratios.Length == 0 ? null : ratios.Average());

        int Count(StrategyAttemptOutcome outcome) => attempts.Count(a => a.Outcome == outcome);
        return new(attempts.Count, Count(StrategyAttemptOutcome.Active) , attempts.Count(a => a.IsInvalid),
            attempts.Count(a => a.AllStepsValidated(steps.Length)), Count(StrategyAttemptOutcome.TakeProfit),
            Count(StrategyAttemptOutcome.StopLoss), Count(StrategyAttemptOutcome.Ambiguous), Count(StrategyAttemptOutcome.Rejected),
            funnel, reasons, financial);
    }
}
