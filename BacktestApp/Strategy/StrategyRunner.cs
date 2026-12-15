using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Strategy;

/// <summary>Final or current classification of an attempt.</summary>
internal enum StrategyAttemptOutcome
{
    /// <summary>Steps are still being validated, or the position is not resolved yet.</summary>
    Active,
    /// <summary>An invalidation condition (or a persistent condition) became true after step 1.</summary>
    Invalidated,
    /// <summary>The waiting delay of a step ran out.</summary>
    Expired,
    /// <summary>Every step was validated (no position configured, or the position is still open at the end of data).</summary>
    Completed,
    /// <summary>Every step was validated and the position reached its take profit.</summary>
    TakeProfit,
    /// <summary>Every step was validated and the position reached its stop loss.</summary>
    StopLoss,
    /// <summary>Stop loss and take profit inside the same bar: order unknown without intrabar data.</summary>
    Ambiguous,
    /// <summary>Every step was validated but the position parameters were refused.</summary>
    Rejected
}

internal enum StrategyTransitionKind
{
    Started, Activated, Validated, Invalidated, Expired, PersistenceBroken, Completed, Issue,
    EntryPlaced, EntryFilled, Exited, Rejected
}

/// <summary>One dated event of an attempt's history.</summary>
internal sealed record StrategyTransition(long TimeNanoseconds, int Bar, StrategyTransitionKind Kind, Guid? StepId, string Detail);

/// <summary>
/// One attempt: it starts when step 1 is validated and keeps its references
/// (validated steps with their retained occurrences), its full history and its
/// classification. Finished attempts are never erased by a reset.
/// </summary>
internal sealed record StrategyAttempt(
    int Number,
    long StartedAtNanoseconds,
    int StartedAtBar,
    ImmutableArray<StrategyStepBinding> Bindings,
    ImmutableArray<StrategyTransition> Transitions,
    StrategyAttemptOutcome Outcome = StrategyAttemptOutcome.Active,
    Guid? EndStepId = null,
    string? Reason = null,
    long? EndedAtNanoseconds = null,
    StrategyPosition? Position = null)
{
    internal bool IsInvalid => Outcome is StrategyAttemptOutcome.Invalidated or StrategyAttemptOutcome.Expired;

    internal bool AllStepsValidated(int stepCount) => Bindings.Length == stepCount;

    internal StrategyAttempt With(StrategyTransition transition) => this with { Transitions = Transitions.Add(transition) };
}

/// <summary>Everything the runner needs to continue after a given bar; kept per bar for the Replay step back.</summary>
internal sealed record StrategyRunnerState(
    ImmutableList<StrategyAttempt> Finished,
    StrategyAttempt? Current,
    long ActivatedAtNanoseconds,
    int ActivatedAtClosedCount,
    bool FirstStepArmed,
    ImmutableDictionary<Guid, bool> Previous,
    int NextNumber)
{
    internal static readonly StrategyRunnerState Initial =
        new([], null, 0, 0, true, ImmutableDictionary<Guid, bool>.Empty, 1);
}

/// <summary>
/// Sequential engine of a strategy (phases 8 and 9). Closed bars are appended in
/// order; each bar gives two simulated instants, its opening (only its open
/// exists) and its close. A step is evaluated only at the instants of its mode.
/// Rules:
/// <list type="bullet">
/// <item>step 1 starts an attempt; before that the strategy waits and nothing is recorded;</item>
/// <item>a step becomes active only once the previous one is validated; several steps
/// may validate at the same instant (cascade), events included, but never from an
/// event that happened before their activation;</item>
/// <item>a validated step stays acquired unless it is persistent: a persistent step
/// whose validation becomes false before the end of the steps invalidates the attempt;</item>
/// <item>order at each instant for the active step: delay, then invalidation and
/// validation, the conflict being settled by the step's policy (invalidation by default);</item>
/// <item>an unavailable value or an evaluation error is never an invalidation: the step
/// keeps waiting and errors are recorded;</item>
/// <item>after an attempt ends the strategy waits again; a state step 1 must become
/// false before it can start a new attempt, and a pattern occurrence is used once.</item>
/// </list>
/// Only one attempt is active at a time (V1).
/// </summary>
internal sealed class StrategyRunner
{
    private readonly StrategyDocument _strategy;
    private readonly ImmutableArray<StrategyStep> _steps;
    private readonly StrategyPatternFeed _feed;
    private readonly StrategyMarketContext _context;
    private readonly StrategyEventLedger _ledger = new();
    private readonly List<StrategyRunnerState> _states = [StrategyRunnerState.Initial];

    internal StrategyRunner(StrategyDocument strategy, IReadOnlyDictionary<Guid, PatternDocument> patterns,
        PatternPresetLibrary presets, FuturesInstrument instrument, long barDurationNanoseconds)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        var problems = strategy.Diagnose(patterns, presets);
        if (problems.Count != 0)
            throw new InvalidOperationException("Stratégie non exécutable : " + string.Join(" ", problems.Select(p => p.Message)));
        _strategy = strategy;
        _steps = strategy.Steps;
        _feed = new StrategyPatternFeed(strategy.PatternIds().Select(id => patterns[id]), barDurationNanoseconds);
        _context = new StrategyMarketContext(presets, instrument, barDurationNanoseconds) { Occurrences = _feed };
    }

    /// <summary>
    /// First simulated instant at which steps are evaluated. Earlier bars only warm up
    /// the history (N − x, pattern detections) and never create attempts.
    /// </summary>
    internal long EvaluateFromNanoseconds { get; init; } = long.MinValue;

    internal StrategyDocument Strategy => _strategy;
    internal long BarDurationNanoseconds => _context.BarDurationNanoseconds;
    internal int BarCount => _feed.Bars.Count;
    internal IReadOnlyList<PriceActionCandle> Bars => _feed.Bars;
    internal StrategyRunnerState State => _states[^1];

    /// <summary>Finished attempts followed by the current one, if any.</summary>
    internal IReadOnlyList<StrategyAttempt> Attempts =>
        State.Current is { } current ? [.. State.Finished, current] : State.Finished;

    /// <summary>Index of the step the current attempt waits for (0 when waiting for step 1).</summary>
    internal int ActiveStepIndex => State.Current?.Bindings.Length ?? 0;

    internal IReadOnlyList<StrategyOccurrence> OccurrencesOf(Guid patternId) => _feed.OccurrencesOf(patternId);

    /// <summary>Processes the next closed bar: its opening, then its close.</summary>
    internal void Append(PriceActionCandle bar)
    {
        var bars = _feed.Bars;
        int closed = bars.Count;
        var state = State;
        _context.MoveToBarOpen(bar.TimestampNanoseconds, bar.Open, closed, i => bars[closed - 1 - i]);
        state = Instant(state, true, [], closed);
        if (_strategy.Position is { } plan && bar.TimestampNanoseconds >= EvaluateFromNanoseconds)
            state = StrategyExecution.Process(state, bar, closed, plan, _context.Instrument, _context.BarDurationNanoseconds);

        var detected = _feed.Append(bar);
        _context.MoveTo(_context.CloseTimeOf(bar), closed + 1, i => bars[closed - i]);
        state = Instant(state, false, detected, closed);
        _states.Add(state);
    }

    /// <summary>
    /// Step back of the Replay: keeps exactly the state reached after <paramref name="barCount"/>
    /// bars. Later validations, attempts and positions are removed; nothing is recomputed.
    /// </summary>
    internal void Rewind(int barCount)
    {
        if (barCount < 0 || barCount > BarCount) throw new ArgumentOutOfRangeException(nameof(barCount));
        if (barCount == BarCount) return;
        long through = barCount == 0 ? long.MinValue : _context.CloseTimeOf(_feed.Bars[barCount - 1]);
        _states.RemoveRange(barCount + 1, _states.Count - barCount - 1);
        _feed.Rewind(barCount);
        _ledger.Rewind(through);
    }

    /// <summary>Attempts with the current one closed as it stands at the end of the data.</summary>
    internal IReadOnlyList<StrategyAttempt> Close()
    {
        if (State.Current is not { } current) return State.Finished;
        var outcome = current.AllStepsValidated(_steps.Length) ? StrategyAttemptOutcome.Completed : StrategyAttemptOutcome.Active;
        return [.. State.Finished, current with { Outcome = outcome }];
    }

    // ───────────── one simulated instant ─────────────

    private sealed class Instant_(StrategyRunner runner, bool atOpen, IReadOnlyList<StrategyOccurrence> detected, int bar)
    {
        internal readonly StrategyRunner Runner = runner;
        internal readonly bool AtOpen = atOpen;
        internal readonly IReadOnlyList<StrategyOccurrence> Detected = detected;
        internal readonly int Bar = bar;
        internal readonly HashSet<Guid> Edges = [];
        internal StrategyExpressionEvaluator Evaluator = null!;

        internal bool Matches(StrategyStep step) => step.Mode switch
        {
            StrategyEvaluationMode.OnTime => true,
            StrategyEvaluationMode.OnBarOpen => AtOpen,
            _ => !AtOpen
        };
    }

    private StrategyRunnerState Instant(StrategyRunnerState state, bool atOpen, IReadOnlyList<StrategyOccurrence> detected, int bar)
    {
        var at = new Instant_(this, atOpen, detected, bar);
        long now = _context.CurrentTimeNanoseconds;
        if (now < EvaluateFromNanoseconds) return state;
        Bind(state.Current);
        at.Evaluator = new StrategyExpressionEvaluator(_context);

        // Events of condition steps are edges (false → true) observed at the instants of their mode.
        var previous = state.Previous.ToBuilder();
        foreach (var step in _steps.Where(s => s.PatternId == null && s.Signal == StrategySignalKind.Event && at.Matches(s)))
        {
            if (at.Evaluator.Evaluate(step.Validation).Value is not bool value) continue;
            if (previous.TryGetValue(step.Id, out bool before) && !before && value) at.Edges.Add(step.Id);
            previous[step.Id] = value;
        }
        state = state with { Previous = previous.ToImmutable() };

        // Re-arming of a state step 1: it must be observed false before triggering again.
        var first = _steps[0];
        var latch = new StrategyStateLatch();
        if (!state.FirstStepArmed) latch.Consume();
        bool firstMayTrigger = true;
        if (first.PatternId == null && first.Signal == StrategySignalKind.State && at.Matches(first))
        {
            var bindings = state.Current;
            Bind(null);
            firstMayTrigger = latch.Observe(new StrategyExpressionEvaluator(_context).Evaluate(first.Validation));
            Bind(bindings);
            state = state with { FirstStepArmed = latch.Armed };
        }

        if (state.Current == null)
        {
            if (!at.Matches(first) || !firstMayTrigger && first.PatternId == null && first.Signal == StrategySignalKind.State)
                return state;
            var (valid, occurrence, issue) = TryValidate(at, first, now);
            _ = issue;
            if (!valid) return state;
            var started = new StrategyAttempt(state.NextNumber, now, bar, [], []);
            started = started.With(new(now, bar, StrategyTransitionKind.Started, first.Id, $"Tentative {state.NextNumber}"));
            if (first.PatternId == null && first.Signal == StrategySignalKind.State) latch.Consume();
            state = state with
            {
                Current = started, NextNumber = state.NextNumber + 1, FirstStepArmed = latch.Armed
            };
            state = Validate(state, at, first, occurrence, now);
        }
        else if (state.Current.Outcome == StrategyAttemptOutcome.Active && !state.Current.AllStepsValidated(_steps.Length))
        {
            // Persistent steps already validated must still hold.
            var current = state.Current;
            for (int i = 0; i < current.Bindings.Length; i++)
            {
                var step = _steps[i];
                if (!step.Persistent || !at.Matches(step)) continue;
                var result = at.Evaluator.Evaluate(step.Validation);
                if (result.Value == false)
                    return End(state, at, StrategyAttemptOutcome.Invalidated, StrategyTransitionKind.PersistenceBroken, step.Id,
                        $"Condition persistante de « {step.Name} » devenue fausse.");
                if (result.Error is string error) state = Issue(state, at, step, error);
            }
        }
        else return state;

        // Active steps, with same-instant cascade.
        while (state.Current is { Outcome: StrategyAttemptOutcome.Active } attempt && !attempt.AllStepsValidated(_steps.Length))
        {
            var step = _steps[attempt.Bindings.Length];
            if (Expired(state, step, now) is string expired)
                return End(state, at, StrategyAttemptOutcome.Expired, StrategyTransitionKind.Expired, step.Id, expired);
            if (!at.Matches(step)) break;
            bool invalid = false;
            if (!step.Invalidation.IsEmpty)
            {
                var result = at.Evaluator.Evaluate(step.Invalidation);
                invalid = result.Value == true;
                if (result.Error is string error) state = Issue(state, at, step, error);
            }
            var (valid, occurrence, issue) = TryValidate(at, step, state.ActivatedAtNanoseconds);
            if (issue != null) state = Issue(state, at, step, issue);
            if (invalid && (!valid || step.Conflict == StrategyConflictPolicy.InvalidationFirst))
                return End(state, at, StrategyAttemptOutcome.Invalidated, StrategyTransitionKind.Invalidated, step.Id,
                    valid ? "Invalidation et validation simultanées : invalidation prioritaire." : "Condition d'invalidation vraie.");
            if (!valid) break;
            state = Validate(state, at, step, occurrence, now);
        }
        return state;
    }

    private void Bind(StrategyAttempt? attempt)
    {
        _context.ClearSteps();
        if (attempt == null) return;
        foreach (var binding in attempt.Bindings) _context.Bind(binding);
    }

    private (bool Valid, StrategyOccurrence? Occurrence, string? Issue) TryValidate(Instant_ at, StrategyStep step, long activatedAt)
    {
        if (step.PatternId is Guid patternId)
        {
            foreach (var occurrence in at.Detected.Where(o => o.PatternId == patternId))
            {
                var signal = new StrategyEvent(occurrence.Key, occurrence.AvailableAtNanoseconds);
                if (!_ledger.IsUsable(signal, activatedAt)) continue;
                if (!step.Validation.IsEmpty)
                {
                    var result = at.Evaluator.Evaluate(step.Validation);
                    if (result.Value != true) return (false, null, result.Error);
                }
                _ledger.TryConsume(signal, activatedAt, _context.CurrentTimeNanoseconds);
                return (true, occurrence, null);
            }
            return (false, null, null);
        }
        if (step.Signal == StrategySignalKind.Event) return (at.Edges.Contains(step.Id), null, null);
        var state = at.Evaluator.Evaluate(step.Validation);
        return (state.Value == true, null, state.Error);
    }

    private StrategyRunnerState Validate(StrategyRunnerState state, Instant_ at, StrategyStep step, StrategyOccurrence? occurrence, long now)
    {
        var binding = new StrategyStepBinding(step.Id, now, occurrence);
        _context.Bind(binding);
        at.Evaluator = new StrategyExpressionEvaluator(_context);
        var attempt = state.Current! with { Bindings = state.Current.Bindings.Add(binding) };
        attempt = attempt.With(new(now, at.Bar, StrategyTransitionKind.Validated, step.Id,
            occurrence == null ? step.Name : $"{step.Name} · occurrence {StrategyTime.FormatUtc(occurrence.Key.BarTimestampNanoseconds)}"));
        int next = attempt.Bindings.Length;
        int closed = _context.IsBarOpening ? _context.BarCount - 1 : _context.BarCount;
        if (next < _steps.Length)
        {
            attempt = attempt.With(new(now, at.Bar, StrategyTransitionKind.Activated, _steps[next].Id, _steps[next].Name));
            return state with { Current = attempt, ActivatedAtNanoseconds = now, ActivatedAtClosedCount = closed };
        }
        attempt = attempt.With(new(now, at.Bar, StrategyTransitionKind.Completed, null, "Toutes les étapes sont validées."));
        if (_strategy.Position is { } plan) return StrategyExecution.Prepare(state, attempt, plan, _context, at.Bar);
        return Finish(state, attempt with { Outcome = StrategyAttemptOutcome.Completed, EndedAtNanoseconds = now });
    }

    private string? Expired(StrategyRunnerState state, StrategyStep step, long now)
    {
        var timeout = step.Timeout;
        int closed = _context.IsBarOpening ? _context.BarCount - 1 : _context.BarCount;
        return timeout.Kind switch
        {
            StrategyTimeoutKind.Bars when closed - state.ActivatedAtClosedCount > timeout.Value =>
                $"Délai dépassé ({timeout.Value} bougie(s)) pour « {step.Name} ».",
            StrategyTimeoutKind.Duration when now - state.ActivatedAtNanoseconds > timeout.Value =>
                $"Délai dépassé ({StrategyTime.FormatDuration(timeout.Value)}) pour « {step.Name} ».",
            StrategyTimeoutKind.Until when now > timeout.Value =>
                $"Date limite dépassée ({StrategyTime.FormatUtc(timeout.Value)}) pour « {step.Name} ».",
            _ => null
        };
    }

    private static StrategyRunnerState Issue(StrategyRunnerState state, Instant_ at, StrategyStep step, string error)
    {
        var attempt = state.Current;
        if (attempt == null) return state;
        var last = attempt.Transitions.LastOrDefault(t => t.Kind == StrategyTransitionKind.Issue && t.StepId == step.Id);
        if (last?.Detail == error) return state;
        long now = at.Runner._context.CurrentTimeNanoseconds;
        return state with { Current = attempt.With(new(now, at.Bar, StrategyTransitionKind.Issue, step.Id, error)) };
    }

    private StrategyRunnerState End(StrategyRunnerState state, Instant_ at, StrategyAttemptOutcome outcome,
        StrategyTransitionKind kind, Guid? stepId, string reason)
    {
        long now = _context.CurrentTimeNanoseconds;
        var attempt = state.Current!.With(new(now, at.Bar, kind, stepId, reason)) with
        {
            Outcome = outcome, EndStepId = stepId, Reason = reason, EndedAtNanoseconds = now
        };
        return Finish(state, attempt);
    }

    /// <summary>Stores a finished attempt and returns to the initial waiting state (history kept).</summary>
    internal static StrategyRunnerState Finish(StrategyRunnerState state, StrategyAttempt attempt) => state with
    {
        Finished = state.Finished.Add(attempt), Current = null
    };
}
