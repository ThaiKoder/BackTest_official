using BacktestApp.Controls;
using BacktestApp.Timeframes;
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
/// <para>
/// Multi-timeframe (phase 10): the bars appended are the dataset's <b>base</b> series,
/// whatever the chart shows. A <see cref="TimeframeClock"/> derives from them the
/// closed bars of every timeframe the strategy uses; each timeframe has its own
/// <see cref="StrategyMarketContext"/> and its own <see cref="StrategyPatternFeed"/>,
/// all moved to the same instant. Each base bar gives up to three instants with the
/// same time ordering: late closes of buckets interrupted by a gap (at its opening),
/// its opening, then its close. A step is evaluated in its own timeframe: at the
/// closes of that timeframe (<see cref="StrategyEvaluationMode.OnBarClose"/>), at its
/// openings (<see cref="StrategyEvaluationMode.OnBarOpen"/>) or at every opening and
/// close of the base series (<see cref="StrategyEvaluationMode.OnTime"/>). Bar delays
/// count closed bars of the step's timeframe; positions are executed on base bars.
/// </para>
/// </summary>
internal sealed class StrategyRunner
{
    /// <summary>One followed timeframe: its context, its pattern detections and its closed series.</summary>
    private sealed class Frame(int seconds, StrategyMarketContext context, StrategyPatternFeed feed)
    {
        internal readonly int Seconds = seconds;
        internal readonly StrategyMarketContext Context = context;
        internal readonly StrategyPatternFeed Feed = feed;
    }

    private enum Phase { LateClose, Open, Close }

    private static readonly IReadOnlyDictionary<int, PriceActionCandle> NoOpening = new Dictionary<int, PriceActionCandle>();

    private readonly StrategyDocument _strategy;
    private readonly ImmutableArray<StrategyStep> _steps;
    private readonly StrategyTimeframePlan _plan;
    private readonly TimeframeClock _clock;
    private readonly Dictionary<Guid, int> _stepIndex;
    private readonly Dictionary<int, Frame> _frames = [];
    private readonly Frame _base;
    /// <summary>Candles of each step constrained relatively to a candle of an earlier step.</summary>
    private readonly Dictionary<Guid, (int BarsAgo, CandleTiming Timing, Guid StepId, int ReferenceBarsAgo)[]> _timings = [];
    private readonly StrategyEventLedger _ledger = new();
    private readonly List<StrategyRunnerState> _states = [StrategyRunnerState.Initial];

    /// <param name="barDurationNanoseconds">Duration of the base bars appended to the runner.</param>
    /// <param name="chartTimeframeSeconds">
    /// Chart timeframe frozen for this execution: it replaces every "chart timeframe"
    /// choice of the strategy. By default the base interval (single-timeframe run).
    /// </param>
    internal StrategyRunner(StrategyDocument strategy, IReadOnlyDictionary<Guid, PatternDocument> patterns,
        PatternPresetLibrary presets, FuturesInstrument instrument, long barDurationNanoseconds,
        int? chartTimeframeSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        patterns = strategy.WithLocalPatterns(patterns);
        var single = StrategyTimeframes.Single(barDurationNanoseconds);
        var timeframes = single with { ChartSeconds = chartTimeframeSeconds ?? single.BaseSeconds };
        var problems = strategy.Diagnose(patterns, presets, timeframes);
        if (problems.Count != 0)
            throw new InvalidOperationException("Stratégie non exécutable : " + string.Join(" ", problems.Select(p => p.Message)));
        _strategy = strategy;
        _steps = strategy.Steps;
        _plan = new StrategyTimeframePlan(strategy, timeframes);
        _stepIndex = _steps.Select((step, index) => (step.Id, index)).ToDictionary(x => x.Id, x => x.index);
        _clock = new TimeframeClock(timeframes.BaseSeconds, _plan.All);
        StrategyMarketContext? owner = null;
        foreach (int seconds in _plan.All)
        {
            long duration = TimeframeCatalog.Nanoseconds(seconds);
            var feed = new StrategyPatternFeed(_plan.PatternsIn(seconds).Select(id => patterns[id]), duration, seconds);
            var context = new StrategyMarketContext(presets, instrument, duration)
            {
                TimeframeSeconds = seconds, Occurrences = feed, Frames = Context
            };
            if (owner == null) owner = context;
            else context.ShareSteps(owner);
            _frames[seconds] = new Frame(seconds, context, feed);
        }
        _base = _frames[timeframes.BaseSeconds];
        for (int i = 0; i < _steps.Length; i++)
        {
            if (_steps[i].PatternId is not Guid id) continue;
            _timed |= patterns[id].Sequence.Candles.Any(c => c.Timing != null);
            var links = CandleTimingRules.External(patterns[id].Sequence).Select(c =>
            {
                var (step, barsAgo) = strategy.TimingReference(patterns, i, c.Timing!.Relation!.CandleId)!.Value;
                return (c.BarsAgo, c.Timing, step.Id, barsAgo);
            }).ToArray();
            if (links.Length > 0) _timings[_steps[i].Id] = links;
        }
    }

    private readonly bool _timed;
    private const long TimedWarmupSeconds = 4 * 86_400;

    /// <summary>
    /// Whether the candles constrained relatively to an earlier step are the nearest compatible ones before or after
    /// the candle retained by that step. Only closed bars are read.
    /// </summary>
    private bool FollowsSteps(StrategyStep step, StrategyOccurrence occurrence)
    {
        if (!_timings.TryGetValue(step.Id, out var links)) return true;
        foreach (var (barsAgo, timing, referenceStep, referenceBarsAgo) in links)
        {
            if (!_base.Context.Steps.TryGetValue(referenceStep, out var binding) || binding.Occurrence is not { } retained) return false;
            var frame = _frames[retained.TimeframeSeconds];
            var reference = frame.Feed.Bars[retained.RankOf(referenceBarsAgo)];
            var feed = _frames[occurrence.TimeframeSeconds].Feed;
            int count = occurrence.Rank + 1;
            var search = new CandleTimeSearch(offset => feed.Bars[count - 1 - offset], count, TimeframeCatalog.Nanoseconds(feed.TimeframeSeconds));
            var found = timing.Relation!.Position == CandleTimingPosition.After
                ? search.After(timing, frame.Context.CloseTimeOf(reference) + 1) : search.Before(timing, reference.TimestampNanoseconds, 0);
            if (!found.Found || count - 1 - found.Offset != occurrence.RankOf(barsAgo)) return false;
        }
        return true;
    }

    private StrategyMarketContext? Context(int seconds) => _frames.TryGetValue(seconds, out var frame) ? frame.Context : null;

    /// <summary>
    /// Base bars to feed before the first evaluated instant so that about a hundred bars
    /// of the largest timeframe exist (N − x, averages and patterns of that timeframe);
    /// 0 when the strategy only reads the base series (the caller's own warm-up applies). A temporal constraint needs
    /// several days, to find the candle of the day before.
    /// </summary>
    internal int WarmupBars => (int)Math.Min(int.MaxValue, Math.Max(_plan.All[^1] == _plan.Timeframes.BaseSeconds ? 0
        : 100L * (_plan.All[^1] / _plan.Timeframes.BaseSeconds), _timed ? TimedWarmupSeconds / _plan.Timeframes.BaseSeconds : 0));

    /// <summary>Timeframes resolved for this execution (chart timeframe frozen at its creation).</summary>
    internal StrategyTimeframePlan Timeframes => _plan;

    /// <summary>Timeframe in seconds in which step <paramref name="index"/> is evaluated.</summary>
    internal int StepTimeframe(int index) => _plan.StepSeconds[index];

    /// <summary>
    /// First simulated instant at which steps are evaluated. Earlier bars only warm up
    /// the history (N − x, pattern detections) and never create attempts.
    /// </summary>
    internal long EvaluateFromNanoseconds { get; init; } = long.MinValue;

    internal StrategyDocument Strategy => _strategy;

    /// <summary>Duration of the base bars.</summary>
    internal long BarDurationNanoseconds => _base.Context.BarDurationNanoseconds;
    internal int BarCount => _clock.BaseBars.Count;

    /// <summary>Base bars processed so far; transitions and positions are indexed in this series.</summary>
    internal IReadOnlyList<PriceActionCandle> Bars => _clock.BaseBars;
    internal StrategyRunnerState State => _states[^1];

    /// <summary>Finished attempts followed by the current one, if any.</summary>
    internal IReadOnlyList<StrategyAttempt> Attempts =>
        State.Current is { } current ? [.. State.Finished, current] : State.Finished;

    /// <summary>Index of the step the current attempt waits for (0 when waiting for step 1).</summary>
    internal int ActiveStepIndex => State.Current?.Bindings.Length ?? 0;

    /// <summary>
    /// Occurrences of a pattern detected in <paramref name="seconds"/> (every followed
    /// timeframe when null), in order of availability.
    /// </summary>
    internal IReadOnlyList<StrategyOccurrence> OccurrencesOf(Guid patternId, int? seconds = null) =>
        _frames.Values.Where(frame => seconds == null || frame.Seconds == seconds)
            .SelectMany(frame => frame.Feed.OccurrencesOf(patternId))
            .OrderBy(o => o.AvailableAtNanoseconds).ThenBy(o => o.TimeframeSeconds).ToArray();

    /// <summary>Processes the next closed base bar: late closes of interrupted buckets, its opening, then its close.</summary>
    internal void Append(PriceActionCandle bar)
    {
        int index = _clock.BaseBars.Count;
        var state = State;
        var opening = _clock.Open(bar);
        long now = bar.TimestampNanoseconds;
        var late = Closes(opening);
        if (late.Count != 0)
        {
            MoveAll(now, NoOpening);
            state = Instant(state, Phase.LateClose, late, index);
        }
        var opened = opening.Where(e => e.Kind == TimeframeEventKind.Open).ToDictionary(e => e.Seconds, e => e.Bar);
        MoveAll(now, opened);
        state = Instant(state, Phase.Open, opened.Keys.ToHashSet(), index);
        if (_strategy.Position is { } plan && now >= EvaluateFromNanoseconds)
            state = StrategyExecution.Process(state, bar, index, plan, _base.Context.Instrument, BarDurationNanoseconds,
                _frames[_plan.PositionSeconds].Context.CurrentBarIndex);

        var closed = Closes(_clock.Close());
        MoveAll(_clock.Now, NoOpening);
        state = Instant(state, Phase.Close, closed, index);
        _states.Add(state);
    }

    /// <summary>Feeds the closed bars of the events to their pattern detection; returns the timeframes that closed.</summary>
    private HashSet<int> Closes(IReadOnlyList<TimeframeEvent> events)
    {
        var closed = new HashSet<int>();
        foreach (var e in events)
        {
            if (e.Kind != TimeframeEventKind.Close || !_frames.TryGetValue(e.Seconds, out var frame)) continue;
            frame.Feed.Append(e.Bar);
            closed.Add(e.Seconds);
        }
        return closed;
    }

    /// <summary>Moves every context to <paramref name="now"/>; those in <paramref name="opened"/> expose their opening bar.</summary>
    private void MoveAll(long now, IReadOnlyDictionary<int, PriceActionCandle> opened)
    {
        foreach (var frame in _frames.Values)
        {
            var bars = _clock.Series(frame.Seconds).Bars;
            int count = bars.Count;
            PriceActionCandle Ago(int i) => bars[count - 1 - i];
            if (opened.TryGetValue(frame.Seconds, out var bar)) frame.Context.MoveToBarOpen(bar.TimestampNanoseconds, bar.Open, count, Ago);
            else frame.Context.MoveTo(now, count, Ago);
        }
    }

    /// <summary>
    /// Step back of the Replay: keeps exactly the state reached after <paramref name="barCount"/>
    /// base bars. Later validations, attempts and positions are removed; nothing is recomputed.
    /// </summary>
    internal void Rewind(int barCount)
    {
        if (barCount < 0 || barCount > BarCount) throw new ArgumentOutOfRangeException(nameof(barCount));
        if (barCount == BarCount) return;
        long through = barCount == 0 ? long.MinValue : _base.Context.CloseTimeOf(_clock.BaseBars[barCount - 1]);
        _states.RemoveRange(barCount + 1, _states.Count - barCount - 1);
        _clock.Rewind(barCount);
        foreach (var frame in _frames.Values) frame.Feed.Rewind(_clock.Series(frame.Seconds).Count);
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

    private sealed class Instant_(StrategyRunner runner, Phase phase, IReadOnlySet<int> events, int bar)
    {
        internal readonly StrategyRunner Runner = runner;
        internal readonly Phase Phase = phase;
        /// <summary>Timeframes that close (close phases) or open (opening phase) at this instant.</summary>
        internal readonly IReadOnlySet<int> Events = events;
        internal readonly int Bar = bar;
        internal readonly HashSet<Guid> Edges = [];
        private readonly Dictionary<int, StrategyExpressionEvaluator> _evaluators = [];

        internal int Timeframe(StrategyStep step) => Runner._plan.StepSeconds[Runner._stepIndex[step.Id]];

        internal StrategyMarketContext Context(StrategyStep step) => Runner._frames[Timeframe(step)].Context;

        /// <summary>Evaluator in the step's timeframe; rebuilt after a validation changes the bindings.</summary>
        internal StrategyExpressionEvaluator Evaluator(StrategyStep step)
        {
            int seconds = Timeframe(step);
            if (!_evaluators.TryGetValue(seconds, out var evaluator))
                _evaluators[seconds] = evaluator = new StrategyExpressionEvaluator(Runner._frames[seconds].Context);
            return evaluator;
        }

        internal void Invalidate() => _evaluators.Clear();

        internal bool Matches(StrategyStep step) => step.Mode switch
        {
            StrategyEvaluationMode.OnTime => Phase != Phase.LateClose,
            StrategyEvaluationMode.OnBarOpen => Phase == Phase.Open && Events.Contains(Timeframe(step)),
            _ => Phase != Phase.Open && Events.Contains(Timeframe(step))
        };
    }

    private long Now => _base.Context.CurrentTimeNanoseconds;

    private StrategyRunnerState Instant(StrategyRunnerState state, Phase phase, IReadOnlySet<int> events, int bar)
    {
        var at = new Instant_(this, phase, events, bar);
        long now = Now;
        if (now < EvaluateFromNanoseconds) return state;
        Bind(state.Current);

        // Events of condition steps are edges (false → true) observed at the instants of their mode.
        var previous = state.Previous.ToBuilder();
        foreach (var step in _steps.Where(s => s.PatternId == null && s.Signal == StrategySignalKind.Event && at.Matches(s)))
        {
            if (at.Evaluator(step).Evaluate(step.Validation).Value is not bool value) continue;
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
            firstMayTrigger = latch.Observe(new StrategyExpressionEvaluator(at.Context(first)).Evaluate(first.Validation));
            Bind(bindings);
            state = state with { FirstStepArmed = latch.Armed };
        }

        if (state.Current == null)
        {
            if (!at.Matches(first) || !firstMayTrigger && first.PatternId == null && first.Signal == StrategySignalKind.State)
                return state;
            var (valid, occurrence, issue) = TryValidate(at, first, long.MinValue);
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
                var result = at.Evaluator(step).Evaluate(step.Validation);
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
            if (Expired(state, at, step, now) is string expired)
                return End(state, at, StrategyAttemptOutcome.Expired, StrategyTransitionKind.Expired, step.Id, expired);
            if (!at.Matches(step)) break;
            bool invalid = false;
            if (!step.Invalidation.IsEmpty)
            {
                var result = at.Evaluator(step).Evaluate(step.Invalidation);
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
        var context = _base.Context;
        context.ClearSteps();
        if (attempt == null) return;
        foreach (var binding in attempt.Bindings) context.Bind(binding);
    }

    /// <summary>
    /// Validation of a step. A pattern step takes the first usable occurrence detected,
    /// in the pattern's timeframe, since the previous bar of the step's timeframe closed
    /// (exactly the occurrences of the bar that has just closed when both timeframes are
    /// the same) and not before the step's activation.
    /// </summary>
    private (bool Valid, StrategyOccurrence? Occurrence, string? Issue) TryValidate(Instant_ at, StrategyStep step, long activatedAt)
    {
        if (step.PatternId is Guid patternId)
        {
            var context = at.Context(step);
            long now = context.CurrentTimeNanoseconds;
            long after = context.Bar(1) is { } previous ? context.CloseTimeOf(previous) : long.MinValue;
            var occurrences = _frames[_plan.PatternSeconds[_stepIndex[step.Id]]].Feed.OccurrencesOf(patternId);
            int first = occurrences.Count;
            while (first > 0 && occurrences[first - 1].AvailableAtNanoseconds > after) first--;
            for (int i = first; i < occurrences.Count; i++)
            {
                var occurrence = occurrences[i];
                if (occurrence.AvailableAtNanoseconds > now) break;
                var signal = new StrategyEvent(occurrence.Key, occurrence.AvailableAtNanoseconds);
                if (!_ledger.IsUsable(signal, activatedAt) || !FollowsSteps(step, occurrence)) continue;
                if (!step.Validation.IsEmpty)
                {
                    var result = at.Evaluator(step).Evaluate(step.Validation);
                    if (result.Value != true) return (false, null, result.Error);
                }
                _ledger.TryConsume(signal, activatedAt, now);
                return (true, occurrence, null);
            }
            return (false, null, null);
        }
        if (step.Signal == StrategySignalKind.Event) return (at.Edges.Contains(step.Id), null, null);
        var state = at.Evaluator(step).Evaluate(step.Validation);
        return (state.Value == true, null, state.Error);
    }

    private StrategyRunnerState Validate(StrategyRunnerState state, Instant_ at, StrategyStep step, StrategyOccurrence? occurrence, long now)
    {
        var binding = new StrategyStepBinding(step.Id, now, occurrence);
        _base.Context.Bind(binding);
        at.Invalidate();
        var attempt = state.Current! with { Bindings = state.Current.Bindings.Add(binding) };
        string frame = TimeframeCatalog.Label(at.Timeframe(step));
        attempt = attempt.With(new(now, at.Bar, StrategyTransitionKind.Validated, step.Id,
            occurrence == null ? $"{step.Name} [{frame}]"
                : $"{step.Name} [{frame}] · occurrence {TimeframeCatalog.Label(occurrence.TimeframeSeconds)} " +
                  StrategyTime.FormatUtc(occurrence.Key.BarTimestampNanoseconds)));
        int next = attempt.Bindings.Length;
        if (next < _steps.Length)
        {
            var following = _steps[next];
            int closed = at.Context(following).ClosedCount;
            attempt = attempt.With(new(now, at.Bar, StrategyTransitionKind.Activated, following.Id,
                $"{following.Name} [{TimeframeCatalog.Label(at.Timeframe(following))}]"));
            return state with { Current = attempt, ActivatedAtNanoseconds = now, ActivatedAtClosedCount = closed };
        }
        attempt = attempt.With(new(now, at.Bar, StrategyTransitionKind.Completed, null, "Toutes les étapes sont validées."));
        if (_strategy.Position is { } plan)
        {
            var context = _frames[_plan.PositionSeconds].Context;
            return StrategyExecution.Prepare(state, attempt, plan, context, at.Bar, _base.Context.Bar(0)!.Value.Close,
                context.CurrentBarIndex);
        }
        return Finish(state, attempt with { Outcome = StrategyAttemptOutcome.Completed, EndedAtNanoseconds = now });
    }

    private string? Expired(StrategyRunnerState state, Instant_ at, StrategyStep step, long now)
    {
        var timeout = step.Timeout;
        int closed = at.Context(step).ClosedCount;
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
        long now = at.Runner.Now;
        return state with { Current = attempt.With(new(now, at.Bar, StrategyTransitionKind.Issue, step.Id, error)) };
    }

    private StrategyRunnerState End(StrategyRunnerState state, Instant_ at, StrategyAttemptOutcome outcome,
        StrategyTransitionKind kind, Guid? stepId, string reason)
    {
        long now = Now;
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
