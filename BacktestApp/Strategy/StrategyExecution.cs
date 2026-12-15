using BacktestApp.Controls;
using MarketData.Core;
using MarketData.Core.PriceAction;
using System;
using System.Linq;

namespace BacktestApp.Strategy;

internal enum StrategyPositionStatus
{
    /// <summary>Market order waiting for the open of the next bar.</summary>
    Planned,
    /// <summary>Limit order waiting for its price.</summary>
    PendingLimit,
    Open,
    Closed,
    Rejected,
    /// <summary>The limit order expired without being filled.</summary>
    NotFilled
}

/// <summary>
/// Position of an attempt (one at most: duplicates are impossible by construction).
/// Prices are on the tick grid. <see cref="ReferencePrice"/> is the price when the
/// limit order was placed, which decides whether it waits above or below.
/// <see cref="PlacedAtBar"/> indexes the base series; <see cref="ExpiryFromBar"/> is the
/// bar of the position plan's timeframe (the last step's) from which a limit expiry counts.
/// </summary>
internal sealed record StrategyPosition(
    StrategyDirection Direction,
    StrategyEntryKind Entry,
    int Quantity,
    decimal StopLoss,
    decimal? TakeProfit,
    decimal? LimitPrice,
    decimal? ReferencePrice,
    int PlacedAtBar,
    long PlacedAtNanoseconds,
    StrategyPositionStatus Status,
    decimal? EntryPrice = null,
    long? FilledAtNanoseconds = null,
    decimal? ExitPrice = null,
    long? ExitedAtNanoseconds = null,
    SimulatedOrderOutcome? Outcome = null,
    decimal? ProfitAndLoss = null,
    int ExpiryFromBar = 0)
{
    internal SimulatedOrderSide Side => Direction == StrategyDirection.Long ? SimulatedOrderSide.Buy : SimulatedOrderSide.Sell;

    /// <summary>Reward / risk measured from the actual (or planned limit) entry.</summary>
    internal decimal? RiskReward => (EntryPrice ?? LimitPrice) is decimal entry && TakeProfit is decimal target &&
        Math.Abs(entry - StopLoss) is var risk and > 0 ? Math.Abs(target - entry) / risk : null;
}

/// <summary>
/// Builds and executes the position of a fully validated attempt (phases 10 and 11)
/// with the existing trading engine: a <see cref="SimulatedOrderOverlay"/> receives
/// the order and its stop loss and take profit axes and evaluates each bar with its
/// own rules (limit trigger, stop loss and take profit hits, both in the same bar =
/// invalid). PnL uses <see cref="FuturesInstrument.CalculatePnl"/>. The overlay is
/// rebuilt from the immutable position at each bar so that the Replay step back
/// restores any earlier state exactly.
/// No look-ahead: an order decided at an instant acts from the next bar.
/// </summary>
internal static class StrategyExecution
{
    private static long Fixed(decimal price) => checked((long)decimal.Round(price * MarketDataFormat.FixedPointScale));
    private static decimal Price(long value) => value / (decimal)MarketDataFormat.FixedPointScale;
    private static decimal Tick(FuturesInstrument instrument, decimal price) => Price(instrument.Quantize(Fixed(price)));

    /// <summary>
    /// Computes the prices at the last validation, in the context of the last step's
    /// timeframe, and places the order, or rejects it. <paramref name="reference"/> is the
    /// latest base price; <paramref name="expiryFrom"/> the plan timeframe's current bar.
    /// </summary>
    internal static StrategyRunnerState Prepare(StrategyRunnerState state, StrategyAttempt attempt, StrategyPositionPlan plan,
        StrategyMarketContext context, int bar, decimal reference, int expiryFrom)
    {
        long now = context.CurrentTimeNanoseconds;
        var evaluator = new StrategyExpressionEvaluator(context);
        decimal? Read(StrategyTerm? term, string label, out string? problem)
        {
            problem = null;
            if (term == null) return null;
            var result = evaluator.Evaluate(term);
            if (result.Value is { Kind: StrategyValueKind.Number } value) return Tick(context.Instrument, value.Number);
            problem = $"{label} indisponible : {result.Error ?? "valeur absente"}.";
            return null;
        }
        var stop = Read(plan.StopLoss, "Stop loss", out var problem);
        var target = problem == null ? Read(plan.TakeProfit, "Take profit", out problem) : null;
        var limit = problem == null ? Read(plan.EntryPrice, "Prix limite", out problem) : null;
        if (problem != null) return Reject(state, attempt, now, bar, problem);

        var position = new StrategyPosition(plan.Direction, plan.Entry, plan.Quantity, stop!.Value, target, limit,
            plan.Entry == StrategyEntryKind.Limit ? reference : null, bar, now,
            plan.Entry == StrategyEntryKind.Limit ? StrategyPositionStatus.PendingLimit : StrategyPositionStatus.Planned,
            ExpiryFromBar: expiryFrom);
        if (plan.Entry == StrategyEntryKind.Limit)
        {
            if (limit == reference)
                return Reject(state, attempt, now, bar, "Prix limite égal au prix courant : utilisez un ordre au marché.");
            position = WithTarget(position, plan, limit!.Value);
            if (Check(position, plan, limit.Value) is string refused) return Reject(state, attempt, now, bar, refused);
        }
        attempt = attempt.With(new(now, bar, StrategyTransitionKind.EntryPlaced, null, plan.Entry == StrategyEntryKind.Limit
            ? $"{plan.Direction} limite {limit} · SL {position.StopLoss} · TP {position.TakeProfit}"
            : $"{plan.Direction} au marché à la prochaine ouverture · SL {position.StopLoss}" +
              (position.TakeProfit is decimal tp ? $" · TP {tp}" : $" · TP à {plan.RiskReward} R")))
            with { Position = position };
        return state with { Current = attempt };
    }

    private static StrategyPosition WithTarget(StrategyPosition position, StrategyPositionPlan plan, decimal entry) =>
        position.TakeProfit != null || plan.RiskReward is not decimal rr ? position : position with
        {
            TakeProfit = entry + (position.Direction == StrategyDirection.Long ? 1 : -1) * rr * Math.Abs(entry - position.StopLoss)
        };

    /// <summary>Parameter validation against the entry price (direction, distances, RR).</summary>
    private static string? Check(StrategyPosition position, StrategyPositionPlan plan, decimal entry)
    {
        bool isLong = position.Direction == StrategyDirection.Long;
        if (isLong ? position.StopLoss >= entry : position.StopLoss <= entry)
            return $"Stop loss {position.StopLoss} du mauvais côté de l'entrée {entry}.";
        if (position.TakeProfit is not decimal target) return "Take profit absent.";
        if (isLong ? target <= entry : target >= entry) return $"Take profit {target} du mauvais côté de l'entrée {entry}.";
        if (plan.MinimumRiskReward is decimal minimum && Math.Abs(target - entry) / Math.Abs(entry - position.StopLoss) < minimum)
            return $"RR inférieur au minimum {minimum}.";
        return null;
    }

    /// <summary>
    /// Fills, follows and closes the position on the base bar <paramref name="bar"/>, after
    /// its opening instant. <paramref name="planBar"/> is the bar of the plan's timeframe
    /// that contains this opening, against which a limit expiry is measured.
    /// </summary>
    internal static StrategyRunnerState Process(StrategyRunnerState state, PriceActionCandle bar, int index,
        StrategyPositionPlan plan, FuturesInstrument instrument, long barDuration, int planBar)
    {
        if (state.Current is not { Position: { } position } attempt || position.PlacedAtBar >= index) return state;
        long open = bar.TimestampNanoseconds, close = checked(open + barDuration - 1);
        var overlay = new SimulatedOrderOverlay();
        SimulatedOrder order;
        switch (position.Status)
        {
            case StrategyPositionStatus.Planned:
            {
                decimal entry = Tick(instrument, bar.Open);
                position = WithTarget(position with { EntryPrice = entry }, plan, entry);
                if (position.TakeProfit is decimal t) position = position with { TakeProfit = Tick(instrument, t) };
                if (Check(position, plan, entry) is string refused) return Reject(state, attempt, open, index, refused);
                position = position with { Status = StrategyPositionStatus.Open, FilledAtNanoseconds = open };
                attempt = attempt.With(new(open, index, StrategyTransitionKind.EntryFilled, null, $"Entrée au marché {entry}"));
                order = overlay.AddMarket(position.Side, Fixed(entry), position.Quantity);
                break;
            }
            case StrategyPositionStatus.PendingLimit:
                if (plan.LimitExpiryBars is int expiry && planBar - position.ExpiryFromBar > expiry)
                    return Finish(state, attempt, position with { Status = StrategyPositionStatus.NotFilled }, open, index,
                        StrategyAttemptOutcome.Rejected, StrategyTransitionKind.Rejected, $"Ordre limite non exécuté après {expiry} bougie(s).");
                if (!overlay.TryAddLimit(position.Side, Fixed(position.LimitPrice!.Value), Fixed(position.ReferencePrice!.Value),
                        out var pending, position.Quantity))
                    return Reject(state, attempt, open, index, "Ordre limite refusé par le moteur de trading.");
                order = pending!;
                break;
            case StrategyPositionStatus.Open:
                order = overlay.AddMarket(position.Side, Fixed(position.EntryPrice!.Value), position.Quantity);
                break;
            default:
                return state;
        }
        if (!overlay.SetAxisPrice(order.Id, SimulatedOrderAxisKind.StopLoss, Fixed(position.StopLoss)) ||
            !overlay.SetAxisPrice(order.Id, SimulatedOrderAxisKind.TakeProfit, Fixed(position.TakeProfit!.Value)))
            return Reject(state, attempt, open, index, "Stop loss ou take profit refusé par le moteur de trading.");

        overlay.EvaluateOrders(Fixed(bar.Open), Fixed(bar.High), Fixed(bar.Low), Fixed(bar.Close));
        if (position.Status == StrategyPositionStatus.PendingLimit &&
            (overlay.Orders.Any(o => o.Id == order.Id && o.Status == SimulatedOrderStatus.Active) || overlay.History.Count != 0))
        {
            position = position with
            {
                Status = StrategyPositionStatus.Open, EntryPrice = position.LimitPrice, FilledAtNanoseconds = open
            };
            attempt = attempt.With(new(open, index, StrategyTransitionKind.EntryFilled, null, $"Entrée limite {position.LimitPrice} dans la bougie"));
        }
        if (overlay.History.FirstOrDefault(h => h.OrderId == order.Id) is { } done)
        {
            decimal exit = Price(done.ExitPriceFixed);
            var outcome = done.Outcome switch
            {
                SimulatedOrderOutcome.TakeProfit => StrategyAttemptOutcome.TakeProfit,
                SimulatedOrderOutcome.StopLoss => StrategyAttemptOutcome.StopLoss,
                _ => StrategyAttemptOutcome.Ambiguous
            };
            decimal? pnl = outcome == StrategyAttemptOutcome.Ambiguous || instrument.TickValue == null ? null
                : instrument.CalculatePnl(done.Side, done.EntryPriceFixed, done.ExitPriceFixed, position.Quantity);
            position = position with
            {
                Status = StrategyPositionStatus.Closed, ExitPrice = exit, ExitedAtNanoseconds = close,
                Outcome = done.Outcome, ProfitAndLoss = pnl
            };
            string detail = outcome switch
            {
                StrategyAttemptOutcome.TakeProfit => $"Take profit {exit}",
                StrategyAttemptOutcome.StopLoss => $"Stop loss {exit}",
                _ => "Stop loss et take profit dans la même bougie : résultat indéterminé."
            };
            return Finish(state, attempt, position, close, index, outcome, StrategyTransitionKind.Exited, detail);
        }
        return state with { Current = attempt with { Position = position } };
    }

    private static StrategyRunnerState Reject(StrategyRunnerState state, StrategyAttempt attempt, long now, int bar, string reason) =>
        Finish(state, attempt, attempt.Position is { } p ? p with { Status = StrategyPositionStatus.Rejected } : null, now, bar,
            StrategyAttemptOutcome.Rejected, StrategyTransitionKind.Rejected, reason);

    private static StrategyRunnerState Finish(StrategyRunnerState state, StrategyAttempt attempt, StrategyPosition? position,
        long now, int bar, StrategyAttemptOutcome outcome, StrategyTransitionKind kind, string reason) =>
        StrategyRunner.Finish(state, attempt.With(new(now, bar, kind, null, reason)) with
        {
            Position = position, Outcome = outcome, Reason = reason, EndedAtNanoseconds = now
        });
}
