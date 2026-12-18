using BacktestApp.Controls;
using BacktestApp.Timeframes;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Strategy;

/// <summary>How a step is drawn on the scenario chart.</summary>
internal enum StrategyScenarioStepKind
{
    /// <summary>The candles of a saved pattern, adapted by the Delta solver.</summary>
    Pattern,
    /// <summary>N and the history read by the conditions of the step.</summary>
    Candles,
    /// <summary>No candle: a time zone (purely temporal or logical step).</summary>
    Time
}

/// <summary>One illustrative candle placed on the common axes: synthetic prices, illustrative open time.</summary>
internal sealed record StrategyScenarioCandle(Guid StepId, CandlePreviewConfiguration Candle, long OpenNanoseconds,
    long DurationNanoseconds)
{
    internal int BarsAgo => Candle.BarsAgo;
    internal long EndNanoseconds => OpenNanoseconds + DurationNanoseconds;
}

/// <summary>
/// A step as drawn: its kind, the timeframe of its candles (illustrative when the step follows the chart),
/// its time span, its candles in synthetic prices and the sequence and library used to read their
/// characteristics. <see cref="Solver"/> reports the Delta solver result of a pattern step;
/// <see cref="Adjustment"/> is the translation and the retouches added by the automatic alignment on
/// inter-step comparisons (never saved, recomputed from the definition at every build).
/// </summary>
internal sealed record StrategyScenarioStep(
    Guid StepId,
    int Index,
    string Name,
    StrategyScenarioStepKind Kind,
    int TimeframeSeconds,
    bool IllustrativeTimeframe,
    long StartNanoseconds,
    long EndNanoseconds,
    ImmutableArray<StrategyScenarioCandle> Candles,
    CandleSequencePreview Sequence,
    PatternPresetLibrary Library,
    Guid? PatternId,
    string? Solver,
    string? Window,
    StrategyStepAdjustment? Adjustment = null,
    bool Free = false)
{
    internal bool HasCandles => !Candles.IsEmpty;
    internal decimal High => Candles.IsEmpty ? 0 : Candles.Max(c => c.Candle.High);
    internal decimal Low => Candles.IsEmpty ? 0 : Candles.Min(c => c.Candle.Low);
    internal StrategyScenarioCandle? Candle(int barsAgo) => Candles.FirstOrDefault(c => c.BarsAgo == barsAgo);
}

/// <summary>
/// Rectangle or horizontal line of a pattern step, computed by the existing preview geometry
/// (<see cref="RectangleGeometry.Preview"/>) on the step's synthetic candles. Initial bounds are the
/// drawing's own interval; extended bounds are its configured extensions (null: open towards the
/// edge of the chart, a purely graphic prolongation).
/// </summary>
internal sealed record StrategyScenarioObject(Guid StepId, Guid DrawingId, string Label, bool IsLine, RectangleStyle Style,
    long Start, long End, long? ExtendedStart, long? ExtendedEnd, decimal? Top, decimal? Bottom, decimal? InitialTop,
    decimal? InitialBottom)
{
    internal decimal? Value(StrategyObjectField field) => field switch
    {
        StrategyObjectField.Top or StrategyObjectField.Price1 or StrategyObjectField.Price2 or StrategyObjectField.MaxPrice => Top,
        StrategyObjectField.Bottom => IsLine ? Top : Bottom,
        StrategyObjectField.MinPrice => IsLine ? Top : Bottom,
        StrategyObjectField.InitialTop => InitialTop,
        StrategyObjectField.InitialBottom => IsLine ? InitialTop : InitialBottom,
        StrategyObjectField.Midpoint => Top is decimal t && (IsLine ? Top : Bottom) is decimal b ? (t + b) / 2 : null,
        StrategyObjectField.Height => Top is decimal h && Bottom is decimal l && !IsLine ? h - l : null,
        StrategyObjectField.HeightTicks => Top is decimal th && Bottom is decimal tl && !IsLine ? (th - tl) / FuturesInstrument.Nq.TickSize : null,
        StrategyObjectField.PriceChange => IsLine ? 0 : null,
        _ => null
    };
}

/// <summary>
/// A characteristic of one candle of one step (level or measure, in synthetic prices), or a level of a
/// pattern drawing when <see cref="DrawingId"/> is set.
/// </summary>
internal sealed record StrategyScenarioPoint(Guid StepId, int BarsAgo, PatternAnnotation Annotation, Guid? DrawingId = null)
{
    internal decimal Value => Annotation.Kind == PatternAnnotationKind.Level ? Annotation.Price : Annotation.Top - Annotation.Bottom;
}

/// <summary>
/// Drawing of one comparison of a step. <see cref="Left"/> and <see cref="Right"/> are set when the side
/// is a single characteristic of a drawn candle; otherwise only the full expression is shown.
/// <see cref="Holds"/> is the result on the synthetic prices (null when it cannot be computed there);
/// it is an illustration, never the result of a backtest.
/// </summary>
internal sealed record StrategyScenarioLink(Guid OwnerStepId, Guid ConditionId, StrategyComparison Comparison, bool Invalidation,
    StrategyScenarioPoint? Left, StrategyScenarioPoint? Right, decimal? LeftValue, decimal? RightValue, bool? Holds, string Text)
{
    internal bool IsDrawable => Left != null || Right != null;
}

/// <summary>
/// Trading trigger drawn after the last step: illustrative Entry, SL and TP computed from the position plan
/// on the synthetic candles (<see cref="FromEngine"/> when they come from a simulated attempt of the real
/// engine). A null level cannot be computed on the scenario (time, latest occurrence…); the expression
/// stays the reference and is never replaced by a drawn price.
/// </summary>
internal sealed record StrategyScenarioTrade(StrategyDirection Direction, int Quantity, long StartNanoseconds, long EndNanoseconds,
    decimal? Entry, decimal? StopLoss, decimal? TakeProfit, bool FromEngine, string Note)
{
    internal bool IsComplete => Entry != null && StopLoss != null && TakeProfit != null;

    /// <summary>Whether SL and TP lie on the expected sides of the entry for the direction.</summary>
    internal bool? IsCoherent => IsComplete ? Direction == StrategyDirection.Long
        ? StopLoss < Entry && TakeProfit > Entry : StopLoss > Entry && TakeProfit < Entry : null;
}

/// <summary>Synthetic base series generated from the scenario, for the graphic simulation on the real engine.</summary>
internal sealed record StrategyScenarioSeries(int BaseSeconds, ImmutableArray<PriceActionCandle> Bars, long EvaluateFromNanoseconds,
    ImmutableArray<string> Problems);

/// <summary>
/// Pure construction of the scenario chart from the business definition and the presentation layout.
/// Nothing here changes the strategy: candles come from the patterns (solved by
/// <see cref="PatternGeometrySolver"/>) or from Price Action Studio's default candles, then the manual
/// retouches of the layout are applied; characteristics are read by <see cref="PatternIllustrationBuilder"/>
/// and values by <see cref="PatternPreviewEvaluator"/>. Prices are illustrative.
/// </summary>
internal sealed class StrategyScenario
{
    /// <summary>Illustrative origin of the time axis: Wednesday 3 January 2024, 09:00 in New York.</summary>
    internal static readonly long Origin = StrategyTime.FromUtc(new DateTimeOffset(2024, 1, 3, 14, 0, 0, TimeSpan.Zero));

    /// <summary>Timeframe shown for a step that follows the chart when no chart is open (M5).</summary>
    internal const int DefaultSeconds = 300;

    private StrategyScenario(ImmutableArray<StrategyScenarioStep> steps, ImmutableArray<StrategyScenarioObject> objects,
        ImmutableArray<StrategyScenarioLink> links, ImmutableArray<string> problems, decimal priceOffset,
        ImmutableArray<StrategyScenarioStep> free)
    {
        Steps = steps;
        Free = free;
        Drawn = steps.AddRange(free);
        Objects = objects;
        Links = links;
        Problems = problems;
        PriceOffset = priceOffset;
    }

    internal ImmutableArray<StrategyScenarioStep> Steps { get; }

    /// <summary>
    /// Free candle objects of the construction (refonte §7): drawn on the same axes, never read by the engine, the
    /// alignment, the synthetic series or the position.
    /// </summary>
    internal ImmutableArray<StrategyScenarioStep> Free { get; }

    /// <summary>Everything drawn on the chart: the steps, then the free objects.</summary>
    internal ImmutableArray<StrategyScenarioStep> Drawn { get; }

    /// <summary>Rectangles and lines of the pattern steps, with their stable drawing identifiers.</summary>
    internal ImmutableArray<StrategyScenarioObject> Objects { get; }

    internal ImmutableArray<StrategyScenarioLink> Links { get; }

    /// <summary>Things the scenario cannot illustrate faithfully (overlapping candles, solver limits…).</summary>
    internal ImmutableArray<string> Problems { get; }

    internal decimal PriceOffset { get; }

    internal StrategyScenarioStep? Step(Guid id) => Drawn.FirstOrDefault(s => s.StepId == id);

    internal long Start => Drawn.IsEmpty ? Origin : Drawn.Min(s => s.StartNanoseconds);
    internal long End => Drawn.IsEmpty ? Origin + TimeframeCatalog.Nanoseconds(DefaultSeconds) : Drawn.Max(s => s.EndNanoseconds);

    internal (decimal Low, decimal High) PriceRange()
    {
        var drawn = Drawn.Where(s => s.HasCandles).ToArray();
        return drawn.Length == 0 ? (PriceOffset, PriceOffset + 100) : (drawn.Min(s => s.Low), drawn.Max(s => s.High));
    }

    /// <summary>The characteristics of a drawn candle (OHLC and single-candle presets), merged when they coincide.</summary>
    internal IReadOnlyList<(PatternAnnotation Annotation, IReadOnlyList<string> Names)> Characteristics(Guid stepId, int barsAgo)
    {
        var step = Step(stepId);
        if (step?.Candle(barsAgo) == null) return [];
        var builder = new PatternIllustrationBuilder(step.Library, step.Sequence);
        var merged = new List<(PatternAnnotation Annotation, List<string> Names)>();
        foreach (var (name, term) in Catalogue(step.Library))
        {
            if (builder.Characteristic(term, barsAgo) is not { } annotation) continue;
            int same = merged.FindIndex(m => m.Annotation.SameGeometry(annotation));
            if (same >= 0) merged[same].Names.Add(name);
            else merged.Add((annotation with { Label = name }, [name]));
        }
        return merged.Select(m => (m.Annotation, (IReadOnlyList<string>)m.Names)).ToArray();
    }

    private static IEnumerable<(string Name, PatternTerm Term)> Catalogue(PatternPresetLibrary library) =>
        PatternExpressionSyntax.PriceKinds.Select(k => (k.ToString(), new PatternTerm(k)))
            .Concat(library.Items.Select(p => (PatternExpressionSyntax.Token(PatternTermKind.Preset, p.Name),
                new PatternTerm(PatternTermKind.Preset, Reference: p.Id))));

    // ───────────── construction ─────────────

    /// <param name="chartSeconds">Timeframe of the chart, shown for steps that follow it (illustrative).</param>
    /// <param name="solve">Delta solver of a pattern sequence; null keeps the saved preview prices.</param>
    /// <param name="name">Names of presets, patterns, drawings and steps for the expression texts.</param>
    internal static StrategyScenario Build(StrategyDocument strategy, StrategyScenarioLayout layout,
        IReadOnlyDictionary<Guid, PatternDocument> patterns, PatternPresetLibrary presets, int? chartSeconds = null,
        Func<PatternDocument, GeometryResult>? solve = null, Func<Guid, string>? name = null)
    {
        name ??= id => id.ToString("N")[..8];
        patterns = strategy.WithLocalPatterns(patterns);
        var solved = new Dictionary<Guid, GeometryResult>();
        GeometryResult Solve(PatternDocument pattern) =>
            solved.TryGetValue(pattern.Sequence.Id, out var known) ? known : solved[pattern.Sequence.Id] = solve!(pattern);
        var names = name;
        StrategyScenario Assemble(IReadOnlyDictionary<Guid, StrategyStepAdjustment> auto) =>
            StrategyScenario.Assemble(strategy, layout, patterns, presets, chartSeconds, solve == null ? null : Solve, names, auto);
        var scenario = Assemble(new Dictionary<Guid, StrategyStepAdjustment>());
        // Candles of a pattern belong to its solved geometry: only the context candles added before it may be retouched.
        var own = strategy.Steps.Where(s => s.PatternId is Guid id && patterns.ContainsKey(id))
            .ToDictionary(s => s.Id, s => patterns[s.PatternId!.Value].Sequence.PreviousCandleCount);
        return layout.Display.ManualOnly ? scenario : Align(strategy, layout, scenario, Assemble, own);
    }

    private static StrategyScenario Assemble(StrategyDocument strategy, StrategyScenarioLayout layout,
        IReadOnlyDictionary<Guid, PatternDocument> patterns, PatternPresetLibrary presets, int? chartSeconds,
        Func<PatternDocument, GeometryResult>? solve, Func<Guid, string> name, IReadOnlyDictionary<Guid, StrategyStepAdjustment> auto)
    {
        var problems = new List<string>();
        var steps = ImmutableArray.CreateBuilder<StrategyScenarioStep>();
        decimal offset = layout.Display.PriceOffset;
        long cursor = Origin;
        for (int index = 0; index < strategy.Steps.Length; index++)
        {
            var step = strategy.Steps[index];
            var placement = layout.Step(step.Id);
            var adjustment = auto.GetValueOrDefault(step.Id);
            int stepSeconds = step.Timeframe is > 0 ? step.Timeframe.Value : chartSeconds is > 0 ? chartSeconds.Value : DefaultSeconds;
            bool illustrative = step.Timeframe is not > 0;
            PatternDocument? pattern = step.PatternId is Guid pid && patterns.TryGetValue(pid, out var found) ? found : null;
            var kind = pattern != null ? StrategyScenarioStepKind.Pattern
                : ReadsPrices(step) ? StrategyScenarioStepKind.Candles : StrategyScenarioStepKind.Time;
            int candleSeconds = kind == StrategyScenarioStepKind.Pattern && step.PatternTimeframe is > 0 ? step.PatternTimeframe.Value : stepSeconds;
            long candleNs = TimeframeCatalog.Nanoseconds(candleSeconds);
            string? solverText = null;
            CandleSequencePreview sequence;
            PatternPresetLibrary library;
            if (pattern != null)
            {
                library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);
                sequence = pattern.Sequence;
                // Context candles: the step's own expressions may read before the pattern (N − x).
                int read = HistoryRead(step);
                if (solve != null)
                {
                    var solved = solve(pattern);
                    sequence = solved.Sequence;
                    if (solved.Status != GeometryStatus.Satisfied)
                    {
                        solverText = solved.Message;
                        problems.Add($"{step.Name} : {solved.Message}");
                    }
                }
                if (read > sequence.PreviousCandleCount) sequence = sequence.Resize(read);
            }
            else
            {
                library = presets;
                sequence = kind == StrategyScenarioStepKind.Candles ? CandleSequencePreview.Create(HistoryRead(step)) : CandleSequencePreview.Create(0);
            }
            string? window = null;
            long start, end;
            if (kind == StrategyScenarioStepKind.Time)
            {
                var span = TimeWindow(step, out window);
                long width = span is { } w ? w.End - w.Start
                    : step.Timeout is { Kind: StrategyTimeoutKind.Duration, Value: > 0 } t ? t.Value : 4 * candleNs;
                start = placement.StartNanoseconds ?? span?.Start ?? AlignUp(cursor, candleNs);
                end = start + Math.Max(candleNs, width);
                // A time zone contains the following steps: they start inside it.
                cursor = start;
            }
            else
            {
                start = AlignUp(placement.StartNanoseconds ?? cursor, candleNs);
                end = start + (sequence.PreviousCandleCount + 1) * candleNs;
                cursor = end + candleNs;
            }

            var candles = ImmutableArray.CreateBuilder<StrategyScenarioCandle>();
            var adjusted = new List<CandlePreviewConfiguration>();
            if (kind != StrategyScenarioStepKind.Time)
            {
                foreach (var candle in sequence.Candles.OrderByDescending(c => c.BarsAgo))
                {
                    var synthetic = Apply(candle, adjustment?.Edit(candle.BarsAgo) ?? new(candle.BarsAgo),
                        placement.ShiftY + (adjustment?.ShiftY ?? 0) + offset);
                    adjusted.Add(synthetic);
                    long open = start + (sequence.PreviousCandleCount - candle.BarsAgo) * candleNs;
                    candles.Add(new(step.Id, synthetic, open, candleNs));
                }
            }
            var drawn = kind == StrategyScenarioStepKind.Time ? sequence
                : new CandleSequencePreview(sequence.Id, sequence.PreviousCandleCount, adjusted.ToArray());
            bool candleIllustrative = kind == StrategyScenarioStepKind.Pattern && step.PatternTimeframe is > 0 ? false : illustrative;
            steps.Add(new(step.Id, index, step.Name, kind, candleSeconds, candleIllustrative, start, end, candles.ToImmutable(), drawn, library,
                pattern?.Sequence.Id, solverText, window, adjustment is { IsDefault: false } ? adjustment : null));
        }

        var built = steps.ToImmutable();
        Overlaps(built, problems);
        var free = FreeObjects(strategy, layout, patterns, chartSeconds, solve, cursor, offset, problems);
        var objects = Drawings(built.AddRange(free), patterns, problems);
        var links = BuildLinks(strategy, built, objects, name);
        return new StrategyScenario(built, objects, links, [.. problems], offset, free);
    }

    /// <summary>
    /// The free candle objects (refonte §7), placed after the steps unless moved, with the candles of their local
    /// pattern solved like a pattern step. Their timeframe is the chart's (illustrative).
    /// </summary>
    private static ImmutableArray<StrategyScenarioStep> FreeObjects(StrategyDocument strategy, StrategyScenarioLayout layout,
        IReadOnlyDictionary<Guid, PatternDocument> patterns, int? chartSeconds, Func<PatternDocument, GeometryResult>? solve, long cursor,
        decimal offset, List<string> problems)
    {
        var result = ImmutableArray.CreateBuilder<StrategyScenarioStep>();
        int seconds = chartSeconds is > 0 ? chartSeconds.Value : DefaultSeconds;
        long candleNs = TimeframeCatalog.Nanoseconds(seconds);
        foreach (var id in strategy.Space.ObjectList)
        {
            if (!patterns.TryGetValue(id, out var pattern))
            {
                problems.Add("Objet de bougies illisible.");
                continue;
            }
            var placement = layout.Step(id);
            var library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);
            var sequence = pattern.Sequence;
            string? solverText = null;
            if (solve != null)
            {
                var solved = solve(pattern);
                sequence = solved.Sequence;
                if (solved.Status != GeometryStatus.Satisfied)
                {
                    solverText = solved.Message;
                    problems.Add($"{pattern.Name} : {solved.Message}");
                }
            }
            long start = AlignUp(placement.StartNanoseconds ?? cursor, candleNs);
            long end = start + (sequence.PreviousCandleCount + 1) * candleNs;
            cursor = end + candleNs;
            var candles = ImmutableArray.CreateBuilder<StrategyScenarioCandle>();
            var adjusted = new List<CandlePreviewConfiguration>();
            foreach (var candle in sequence.Candles.OrderByDescending(c => c.BarsAgo))
            {
                var synthetic = Apply(candle, new(candle.BarsAgo), placement.ShiftY + offset);
                adjusted.Add(synthetic);
                candles.Add(new(id, synthetic, start + (sequence.PreviousCandleCount - candle.BarsAgo) * candleNs, candleNs));
            }
            result.Add(new(id, -1, pattern.Name, StrategyScenarioStepKind.Pattern, seconds, true, start, end, candles.ToImmutable(),
                new CandleSequencePreview(sequence.Id, sequence.PreviousCandleCount, adjusted.ToArray()), library, pattern.Sequence.Id,
                solverText, null, null, Free: true));
        }
        return result.ToImmutable();
    }

    /// <summary>
    /// Candle with an alignment change applied on top of its base geometry, keeping valid OHLC by construction:
    /// body base, body length and both wicks are moved independently, never below zero.
    /// </summary>
    internal static CandlePreviewConfiguration Apply(CandlePreviewConfiguration candle, StrategyCandleEdit edit, decimal shift)
    {
        decimal open = candle.Open, close = candle.Close;
        decimal bottom = Math.Min(open, close);
        decimal body = Math.Max(0, Math.Abs(close - open) + edit.DeltaBody);
        decimal upper = Math.Max(0, candle.High - Math.Max(open, close) + edit.DeltaUpperWick);
        decimal lower = Math.Max(0, bottom - candle.Low + edit.DeltaLowerWick);
        decimal baseY = bottom + edit.DeltaY + shift;
        bool rising = close > open || close == open && candle.Direction != CandleDirectionConstraint.Bearish;
        return candle with
        {
            Open = rising ? baseY : baseY + body,
            Close = rising ? baseY + body : baseY,
            High = baseY + body + upper,
            Low = baseY - lower
        };
    }

    // ───────────── alignment on inter-step comparisons (DeltaStepY, then targeted Deltas) ─────────────

    /// <summary>
    /// Moves the illustrative prices so that the required comparisons of each step hold on the drawing.
    /// Steps are handled in business order and only the step owning a comparison moves (earlier steps are
    /// already placed, other steps are never deformed). A translation of the whole step (DeltaStepY) is
    /// preferred; when it cannot satisfy a comparison (bodies, wicks…), one targeted Delta of a candle read by
    /// the comparison is changed. The smallest change that keeps every required comparison of the step true is
    /// chosen. The result
    /// is never saved: it is recomputed from the definition, so nothing accumulates or drifts. A comparison
    /// that cannot be illustrated is reported, never removed, and the strategy stays valid.
    /// </summary>
    private static StrategyScenario Align(StrategyDocument strategy, StrategyScenarioLayout layout, StrategyScenario scenario,
        Func<IReadOnlyDictionary<Guid, StrategyStepAdjustment>, StrategyScenario> assemble, IReadOnlyDictionary<Guid, int> patternCandles)
    {
        var auto = new Dictionary<Guid, StrategyStepAdjustment>();
        var notes = new List<string>();
        decimal tick = FuturesInstrument.Nq.TickSize;
        // §94–95: the comparisons between steps are first solved together, every drawn step being able to move.
        var initial = scenario;
        scenario = Coordinate(strategy, layout, scenario, auto, assemble);
        foreach (var step in strategy.Steps)
        {
            if (scenario.Step(step.Id) is not { HasCandles: true } drawn) continue;
            var required = Required(step.Validation, out bool firstBranch);
            var links = scenario.Links.Where(l => l.OwnerStepId == step.Id && !l.Invalidation && required.Contains(l.ConditionId)).ToArray();
            var crossing = links.Where(l => ReadsOtherStep(l.Comparison, step.Id)).Select(l => l.ConditionId).ToArray();
            // Inside a pattern step the Delta solver already placed the pattern's candles: only comparisons with other
            // steps or with the context candles before the pattern are illustrated here, and only those candles change.
            int fixedBars = patternCandles.TryGetValue(step.Id, out int count) ? count : -1;
            bool Editable(int bar) => bar > fixedBars;
            var targets = links.Where(l => fixedBars < 0 || crossing.Contains(l.ConditionId) || Bars(l).Any(Editable))
                .Select(l => l.ConditionId).ToArray();
            if (firstBranch && targets.Any(id => Link(initial, id)?.Holds == false)) notes.Add($"{step.Name} : condition OU, la branche 1 est illustrée (les autres restent possibles).");
            if (targets.Length == 0 || targets.All(id => Link(scenario, id)?.Holds != false)) continue;
            if (crossing.Length > 0)
                scenario = Solve(scenario, step.Id, targets, (l, t) => l with { ShiftY = l.ShiftY + t });
            // Translation is not enough (or not involved): one targeted Delta of a candle read by a false comparison.
            foreach (var id in targets.Where(id => Link(scenario, id)?.Holds == false).ToArray())
            {
                var link = Link(scenario, id)!;
                var bars = Bars(link).DefaultIfEmpty(0).Where(Editable);
                foreach (int bar in bars)
                {
                    foreach (var delta in new Func<StrategyStepAdjustment, decimal, StrategyStepAdjustment>[]
                    {
                        (l, t) => l.WithEdit(l.Edit(bar) with { DeltaBody = l.Edit(bar).DeltaBody + t }),
                        (l, t) => l.WithEdit(l.Edit(bar) with { DeltaUpperWick = l.Edit(bar).DeltaUpperWick + t }),
                        (l, t) => l.WithEdit(l.Edit(bar) with { DeltaLowerWick = l.Edit(bar).DeltaLowerWick + t })
                    })
                    {
                        var before = auto.GetValueOrDefault(step.Id);
                        var attempt = Solve(scenario, step.Id, targets, delta);
                        if (targets.All(t => Link(attempt, t)?.Holds != false)) { scenario = attempt; goto next; }
                        if (before == null) auto.Remove(step.Id); else auto[step.Id] = before;
                    }
                }
            }
            next:
            foreach (var id in targets.Where(id => Link(scenario, id)?.Holds == false))
                notes.Add($"{step.Name} : « {Link(scenario, id)!.Text} » n'est pas illustrable avec ces bougies " +
                    "(limite de la prévisualisation ; la condition reste valide et sera évaluée par le moteur).");
        }
        return notes.Count == 0 ? scenario
            : new StrategyScenario(scenario.Steps, scenario.Objects, scenario.Links, scenario.Problems.AddRange(notes.Distinct()), scenario.PriceOffset,
                scenario.Free);

        // One variable t added to the step by `apply`: each comparison is linear in t on the drawing (measured with a
        // probe at t = 1); the interval where all of them hold is intersected and the value closest to 0 is kept.
        StrategyScenario Solve(StrategyScenario current, Guid stepId, IReadOnlyCollection<Guid> conditions,
            Func<StrategyStepAdjustment, decimal, StrategyStepAdjustment> apply)
        {
            var baseline = auto.GetValueOrDefault(stepId) ?? new StrategyStepAdjustment(stepId);
            auto[stepId] = apply(baseline, 1);
            var probe = assemble(auto);
            auto[stepId] = baseline;
            decimal low = decimal.MinValue, high = decimal.MaxValue;
            bool constrained = false;
            foreach (var id in conditions)
            {
                if (Link(current, id) is not { LeftValue: decimal l0, RightValue: decimal r0 } a ||
                    Link(probe, id) is not { LeftValue: decimal l1, RightValue: decimal r1 }) continue;
                decimal d0 = l0 - r0, slope = l1 - r1 - d0;
                if (slope == 0) continue;
                constrained = true;
                string op = a.Comparison.Operator;
                if (op == "==") { decimal t = -d0 / slope; (low, high) = (Math.Max(low, t), Math.Min(high, t)); continue; }
                if (op == "!=") { if (d0 == 0) low = Math.Max(low, tick / Math.Abs(slope) * Math.Sign(slope)); continue; }
                // sign * (d0 + slope * t) >= margin
                decimal sign = op is ">" or ">=" ? 1 : -1, margin = op is ">" or "<" ? tick : 0;
                decimal c = sign * slope, bound = (margin - sign * d0) / c;
                if (c > 0) low = Math.Max(low, bound); else high = Math.Min(high, bound);
            }
            if (!constrained || low > high) return current;
            decimal value = Math.Clamp(0m, low, high);
            // Whole ticks when the interval allows them, so that labels stay readable.
            decimal rounded = value >= 0 ? Math.Ceiling(value / tick) * tick : Math.Floor(value / tick) * tick;
            if (rounded >= low && rounded <= high) value = rounded;
            if (value == 0) return current;
            auto[stepId] = apply(baseline, value);
            return assemble(auto);
        }
    }

    /// <summary>Weight of moving a step that does not own a false comparison: it moves only when its owner cannot.</summary>
    private const decimal OtherStepMoveWeight = 4;

    /// <summary>
    /// Global coordination of the steps (§94–95): one vertical translation per step drawn with candles,
    /// all solved together so that every required comparison between steps holds at once. The step owning a
    /// false comparison is preferred (weight 1), so a scenario already illustrable step by step is unchanged;
    /// an earlier or later step moves only when needed (several steps constraining each other).
    /// Each comparison is measured on the assembled drawing at t = 0 and with each step translated by one point,
    /// so the problem stays linear; the result is assembled again and kept only if every comparison holds.
    /// Steps are never linked Open/Close to each other (their spacing in time is not specified, §96) and the
    /// business order of validation is never changed. Otherwise the scenario is returned as it was.
    /// </summary>
    private static StrategyScenario Coordinate(StrategyDocument strategy, StrategyScenarioLayout layout, StrategyScenario scenario,
        Dictionary<Guid, StrategyStepAdjustment> auto, Func<IReadOnlyDictionary<Guid, StrategyStepAdjustment>, StrategyScenario> assemble)
    {
        decimal tick = FuturesInstrument.Nq.TickSize;
        var targets = new List<Guid>();
        foreach (var step in strategy.Steps)
        {
            if (scenario.Step(step.Id) is not { HasCandles: true }) continue;
            var required = Required(step.Validation, out _);
            targets.AddRange(scenario.Links.Where(l => l.OwnerStepId == step.Id && !l.Invalidation && required.Contains(l.ConditionId) &&
                l.Comparison.Operator != "!=" && ReadsOtherStep(l.Comparison, step.Id)).Select(l => l.ConditionId));
        }
        if (targets.All(id => Link(scenario, id)?.Holds != false)) return scenario;
        var movable = scenario.Steps.Where(s => s.HasCandles).Select(s => s.StepId).ToArray();
        if (movable.Length == 0) return scenario;
        var owners = targets.Where(id => Link(scenario, id)!.Holds == false).Select(id => Link(scenario, id)!.OwnerStepId).ToHashSet();

        static decimal? Difference(StrategyScenario drawn, Guid id) =>
            Link(drawn, id) is { LeftValue: decimal left, RightValue: decimal right } ? left - right : null;
        var slopes = new Dictionary<Guid, decimal[]>();
        for (int s = 0; s < movable.Length; s++)
        {
            var probeLayouts = new Dictionary<Guid, StrategyStepAdjustment>(auto);
            var baseline = probeLayouts.GetValueOrDefault(movable[s]) ?? new StrategyStepAdjustment(movable[s]);
            probeLayouts[movable[s]] = baseline with { ShiftY = baseline.ShiftY + 1 };
            var probe = assemble(probeLayouts);
            foreach (var id in targets)
            {
                if (Difference(scenario, id) is not decimal d0 || Difference(probe, id) is not decimal d1) continue;
                if (!slopes.TryGetValue(id, out var row)) slopes[id] = row = new decimal[movable.Length];
                row[s] = d1 - d0;
            }
        }
        if (slopes.Count == 0) return scenario;

        decimal[]? Solve(bool wholeTicks)
        {
            using var context = new Microsoft.Z3.Context();
            using var optimizer = context.MkOptimize();
            optimizer.Set("timeout", 2000);
            Microsoft.Z3.RatNum Number(decimal value) => context.MkReal(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var shifts = movable.Select((_, i) => wholeTicks
                ? (Microsoft.Z3.ArithExpr)context.MkMul(Number(tick), context.MkInt2Real(context.MkIntConst($"ticks_{i}")))
                : context.MkRealConst($"shift_{i}")).ToArray();
            foreach (var (id, row) in slopes)
            {
                var link = Link(scenario, id)!;
                if (row.All(v => v == 0)) continue;
                var value = (Microsoft.Z3.ArithExpr)context.MkAdd(row.Select((slope, i) => (Microsoft.Z3.ArithExpr)context.MkMul(Number(slope), shifts[i]))
                    .Append(Number(Difference(scenario, id)!.Value)).ToArray());
                optimizer.Assert(link.Comparison.Operator switch
                {
                    ">" => context.MkGe(value, Number(tick)),
                    ">=" => context.MkGe(value, Number(0)),
                    "<" => context.MkLe(value, Number(-tick)),
                    "<=" => context.MkLe(value, Number(0)),
                    _ => context.MkEq(value, Number(0))
                });
            }
            var costs = movable.Select((stepId, i) =>
            {
                var cost = (Microsoft.Z3.ArithExpr)context.MkRealConst($"cost_{i}");
                optimizer.Assert(context.MkGe(cost, shifts[i]), context.MkGe(cost, context.MkUnaryMinus(shifts[i])));
                return (Microsoft.Z3.ArithExpr)context.MkMul(Number(owners.Contains(stepId) ? 1 : OtherStepMoveWeight), cost);
            }).ToArray();
            optimizer.MkMinimize(context.MkAdd(costs));
            if (optimizer.Check() != Microsoft.Z3.Status.SATISFIABLE) return null;
            using var model = optimizer.Model;
            return shifts.Select(shift =>
            {
                var number = (Microsoft.Z3.RatNum)model.Evaluate(shift, true);
                return decimal.Round((decimal)number.BigIntNumerator / (decimal)number.BigIntDenominator, 4);
            }).ToArray();
        }

        // Whole ticks keep the labels readable; exact values when the comparisons need a finer step.
        foreach (bool wholeTicks in new[] { true, false })
        {
            if (Solve(wholeTicks) is not { } values || values.All(v => v == 0)) continue;
            var candidate = new Dictionary<Guid, StrategyStepAdjustment>(auto);
            for (int i = 0; i < movable.Length; i++)
            {
                if (values[i] == 0) continue;
                var baseline = candidate.GetValueOrDefault(movable[i]) ?? new StrategyStepAdjustment(movable[i]);
                candidate[movable[i]] = baseline with { ShiftY = baseline.ShiftY + values[i] };
            }
            var placed = assemble(candidate);
            if (!targets.All(id => Link(placed, id)?.Holds != false)) continue;
            foreach (var (id, value) in candidate) auto[id] = value;
            return placed;
        }
        return scenario;
    }

    /// <summary>Candles of its own step read by a comparison: its drawn ends and the N − x of its price expressions.</summary>
    private static IEnumerable<int> Bars(StrategyScenarioLink link) =>
        new[] { link.Left, link.Right }.Where(p => p != null && p.StepId == link.OwnerStepId && p.DrawingId == null)
            .Select(p => p!.BarsAgo)
            .Concat(link.Comparison.Left.Nodes().Concat(link.Comparison.Right.Nodes())
                .Where(t => t.Kind == StrategyTermKind.Price && t.Price != null)
                .SelectMany(t => t.Price!.Nodes()).Select(p => p.Offset))
            .Distinct();

    private static StrategyScenarioLink? Link(StrategyScenario scenario, Guid conditionId) =>
        scenario.Links.FirstOrDefault(l => l.ConditionId == conditionId);

    /// <summary>
    /// Comparisons that must hold for the step to validate: leaves reached through AND groups. In an OR group
    /// the first branch is the one illustrated (the others stay alternatives, never made mandatory); negated
    /// nodes are not illustrated.
    /// </summary>
    private static HashSet<Guid> Required(StrategyCondition root, out bool firstBranch)
    {
        var ids = new HashSet<Guid>();
        bool or = false;
        Visit(root);
        firstBranch = or;
        return ids;

        void Visit(StrategyCondition node)
        {
            if (node.Negated) return;
            if (node.Comparison != null) { ids.Add(node.Id); return; }
            if (node.UseOr && node.Children.Length > 1)
            {
                or = true;
                Visit(node.Children[0]);
                return;
            }
            foreach (var child in node.Children) Visit(child);
        }
    }

    /// <summary>Whether a comparison reads an occurrence or a drawing acquired by another step.</summary>
    private static bool ReadsOtherStep(StrategyComparison comparison, Guid stepId) =>
        comparison.Left.Nodes().Concat(comparison.Right.Nodes()).Any(t =>
            t.Occurrence is { Selector: StrategyOccurrenceSelector.Step } r && r.StepId != stepId);

    private static long AlignUp(long value, long step)
    {
        if (step <= 0) return value;
        long rest = ((value % step) + step) % step;
        return rest == 0 ? value : value - rest + step;
    }

    /// <summary>Whether a step reads candle prices (its own or those of an earlier occurrence).</summary>
    internal static bool ReadsPrices(StrategyStep step) => Terms(step).Any(t =>
        t.Kind is StrategyTermKind.Price or StrategyTermKind.OccurrencePrice or StrategyTermKind.ObjectField or StrategyTermKind.LinePriceAt);

    /// <summary>History read directly by the step's own price expressions (N − x), the illustrative count of previous candles.</summary>
    internal static int HistoryRead(StrategyStep step) => Terms(step)
        .Where(t => t.Kind == StrategyTermKind.Price && t.Price != null)
        .SelectMany(t => t.Price!.Nodes()).Select(p => p.Offset).DefaultIfEmpty(0).Max();

    private static IEnumerable<StrategyTerm> Terms(StrategyStep step) =>
        step.Validation.Comparisons().Concat(step.Invalidation.Comparisons()).SelectMany(c => c.Left.Nodes().Concat(c.Right.Nodes()));

    /// <summary>
    /// Trading window read from comparisons between a time of day and a fixed time in the same zone, such as
    /// <c>TimeOfDay(CurrentTime) [America/New_York] >= 09:30 [America/New_York]</c>, placed on the illustrative day.
    /// </summary>
    internal static (long Start, long End)? TimeWindow(StrategyStep step, out string? label)
    {
        label = null;
        long? lower = null, upper = null;
        string? zone = null;
        foreach (var comparison in step.Validation.Comparisons())
        {
            var (left, op, right) = (comparison.Left, comparison.Operator, comparison.Right);
            if (left.Kind == StrategyTermKind.TimeOfDayConstant && right.Kind == StrategyTermKind.TimeOfDayOf)
            {
                (left, right) = (right, left);
                op = op switch { ">" => "<", ">=" => "<=", "<" => ">", "<=" => ">=", _ => op };
            }
            if (left.Kind != StrategyTermKind.TimeOfDayOf || right.Kind != StrategyTermKind.TimeOfDayConstant || right.Zone == null) continue;
            if (zone != null && zone != right.Zone) continue;
            zone = right.Zone;
            if (op is ">" or ">=") lower = lower is long l ? Math.Max(l, right.Nanoseconds) : right.Nanoseconds;
            else if (op is "<" or "<=") upper = upper is long u ? Math.Min(u, right.Nanoseconds) : right.Nanoseconds;
        }
        if (zone == null || lower == null && upper == null) return null;
        long from = lower ?? 0, to = upper ?? StrategyValue.NanosecondsPerDay;
        if (to <= from) return null;
        try
        {
            var day = StrategyTime.ToLocal(Origin, zone).Local.Date;
            long start = StrategyTime.FromLocal(day.AddTicks(from / 100), zone);
            long end = StrategyTime.FromLocal(day.AddTicks(to / 100), zone);
            label = $"{StrategyTime.FormatTimeOfDay(from)} – {StrategyTime.FormatTimeOfDay(to)} [{zone}]";
            return (start, end);
        }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Drawings of the pattern steps on the common axes; a position in bars from N becomes an instant.</summary>
    private static ImmutableArray<StrategyScenarioObject> Drawings(ImmutableArray<StrategyScenarioStep> steps,
        IReadOnlyDictionary<Guid, PatternDocument> patterns, List<string> problems)
    {
        var objects = ImmutableArray.CreateBuilder<StrategyScenarioObject>();
        foreach (var step in steps)
        {
            if (step.PatternId is not Guid id || !patterns.TryGetValue(id, out var pattern) || step.Candle(0) == null) continue;
            for (int i = 0; i < pattern.Rectangles.Length; i++)
            {
                var drawing = pattern.Rectangles[i];
                string label = $"{(drawing.Options.IsLine ? "Ligne" : "Rectangle")} {i + 1}";
                try
                {
                    var geometry = RectangleGeometry.Preview(drawing, pattern.PreviewAxis, step.Sequence, step.Library);
                    objects.Add(ProjectDrawing(step, drawing, geometry, label));
                }
                catch (Exception error) when (error is System.IO.InvalidDataException or InvalidOperationException or ArithmeticException)
                {
                    problems.Add($"{step.Name} · {label} : non représentable ({error.Message}).");
                }
            }
        }
        return objects.ToImmutable();
    }

    internal static StrategyScenarioObject ProjectDrawing(StrategyScenarioStep step, PatternRectangle drawing,
        RectangleGeometry geometry, string label)
    {
        var n = step.Candle(0) ?? throw new InvalidOperationException("Bougie N introuvable.");
        long Time(double position) => n.OpenNanoseconds + (long)Math.Round(position * n.DurationNanoseconds) + n.DurationNanoseconds / 2;
        var initial = geometry.Initial;
        var effective = geometry.Effective;
        long start = initial.Left is double l ? Time(l) : step.StartNanoseconds;
        long end = initial.Right is double r ? Time(r) : step.EndNanoseconds;
        return new(step.StepId, drawing.Id, label, drawing.Options.IsLine, drawing.Options.Style, start, end,
            effective.Left is double el ? Time(el) : null, effective.Right is double er ? Time(er) : null,
            effective.Top, effective.Bottom, initial.Top, initial.Bottom);
    }

    private static void Overlaps(ImmutableArray<StrategyScenarioStep> steps, List<string> problems)
    {
        var drawn = steps.Where(s => s.HasCandles).ToArray();
        for (int i = 0; i < drawn.Length; i++)
            for (int j = i + 1; j < drawn.Length; j++)
                if (drawn[i].StartNanoseconds < drawn[j].EndNanoseconds && drawn[j].StartNanoseconds < drawn[i].EndNanoseconds)
                    problems.Add($"Bougies simultanées : « {drawn[i].Name} » et « {drawn[j].Name} » couvrent la même période ; " +
                        "leurs prix synthétiques ne forment pas un historique unique (la simulation garde l'étape la plus récente).");
    }

    // ───────────── comparisons ─────────────

    private static ImmutableArray<StrategyScenarioLink> BuildLinks(StrategyDocument strategy, ImmutableArray<StrategyScenarioStep> steps,
        ImmutableArray<StrategyScenarioObject> objects, Func<Guid, string> name)
    {
        var links = ImmutableArray.CreateBuilder<StrategyScenarioLink>();
        var builders = new Dictionary<Guid, PatternIllustrationBuilder>();
        PatternIllustrationBuilder? Builder(StrategyScenarioStep step)
        {
            if (!step.HasCandles) return null;
            if (!builders.TryGetValue(step.StepId, out var builder))
                builders[step.StepId] = builder = new PatternIllustrationBuilder(step.Library, step.Sequence);
            return builder;
        }
        foreach (var step in strategy.Steps)
        {
            var owner = steps.FirstOrDefault(s => s.StepId == step.Id);
            if (owner == null) continue;
            foreach (var (root, invalidation) in new[] { (step.Validation, false), (step.Invalidation, true) })
                foreach (var node in root.Nodes())
                {
                    if (node.Comparison is not { } comparison) continue;
                    var left = Point(comparison.Left, owner);
                    var right = Point(comparison.Right, owner);
                    decimal? lv = left?.Value ?? Value(comparison.Left, owner);
                    decimal? rv = right?.Value ?? Value(comparison.Right, owner);
                    bool? holds = lv is decimal a && rv is decimal b ? Compare(a, comparison.Operator, b) : null;
                    if (holds is bool h && node.Negated) holds = !h;
                    links.Add(new(step.Id, node.Id, comparison, invalidation, left, right, lv, rv, holds,
                        (node.Negated ? "NOT " : "") + comparison.Describe(name)));
                }
        }
        return links.ToImmutable();

        StrategyScenarioObject? Drawing(StrategyTerm term) => term.Occurrence is { Selector: StrategyOccurrenceSelector.Step } r &&
            term.DrawingId is Guid drawing ? objects.FirstOrDefault(o => o.StepId == r.StepId && o.DrawingId == drawing) : null;

        StrategyScenarioPoint? Point(StrategyTerm term, StrategyScenarioStep owner)
        {
            if (term.Kind == StrategyTermKind.ObjectField && Drawing(term) is { } shape && shape.Value(term.Field) is decimal level &&
                term.Field is not (StrategyObjectField.Height or StrategyObjectField.HeightTicks or StrategyObjectField.PriceChange))
                return new(shape.StepId, 0, new(PatternAnnotationKind.Level, 0, level, level, $"{shape.Label}.{term.Field}"), shape.DrawingId);
            StrategyScenarioStep? target = term.Kind switch
            {
                StrategyTermKind.Price when term.Timeframe is null || term.Timeframe == owner.TimeframeSeconds => owner,
                StrategyTermKind.OccurrencePrice when term.Occurrence is { Selector: StrategyOccurrenceSelector.Step } r =>
                    steps.FirstOrDefault(s => s.StepId == r.StepId),
                _ => null
            };
            if (target == null || term.Price is not { } price || Builder(target) is not { } builder) return null;
            return builder.Characteristic(price, price.Offset) is { } annotation ? new(target.StepId, price.Offset, annotation) : null;
        }

        decimal? Value(StrategyTerm term, StrategyScenarioStep owner)
        {
            decimal? Binary(Func<decimal, decimal, decimal> f)
            {
                try { return Value(term.Left!, owner) is decimal a && Value(term.Right!, owner) is decimal b ? f(a, b) : null; }
                catch (Exception e) when (e is DivideByZeroException or OverflowException) { return null; }
            }
            switch (term.Kind)
            {
                case StrategyTermKind.Constant: return term.Number;
                case StrategyTermKind.ObjectField: return Drawing(term)?.Value(term.Field);
                case StrategyTermKind.TickSize: return FuturesInstrument.Nq.TickSize;
                case StrategyTermKind.TickValue: return FuturesInstrument.Nq.TickValue;
                case StrategyTermKind.PointValue: return FuturesInstrument.Nq.PointValue;
                case StrategyTermKind.Add: return Binary((a, b) => a + b);
                case StrategyTermKind.Subtract: return Binary((a, b) => a - b);
                case StrategyTermKind.Multiply: return Binary((a, b) => a * b);
                case StrategyTermKind.Divide: return Binary((a, b) => a / b);
                case StrategyTermKind.Minimum: return Binary(Math.Min);
                case StrategyTermKind.Maximum: return Binary(Math.Max);
                case StrategyTermKind.Absolute: return Value(term.Left!, owner) is decimal v ? Math.Abs(v) : null;
                case StrategyTermKind.Negate: return Value(term.Left!, owner) is decimal n ? -n : null;
                case StrategyTermKind.Price or StrategyTermKind.OccurrencePrice:
                {
                    var target = term.Kind == StrategyTermKind.Price ? owner
                        : term.Occurrence is { Selector: StrategyOccurrenceSelector.Step } r ? steps.FirstOrDefault(s => s.StepId == r.StepId) : null;
                    if (target is not { HasCandles: true } || term.Price == null) return null;
                    if (term.Kind == StrategyTermKind.Price && term.Timeframe is int tf && tf != owner.TimeframeSeconds) return null;
                    try { return new PatternPreviewEvaluator(target.Sequence, target.Library).Number(term.Price, 0).Value; }
                    catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or ArgumentException) { return null; }
                }
                default: return null;
            }
        }
    }

    internal static bool Compare(decimal left, string op, decimal right) => op switch
    {
        "==" => left == right,
        "!=" => left != right,
        ">" => left > right,
        ">=" => left >= right,
        "<" => left < right,
        "<=" => left <= right,
        _ => false
    };

    /// <summary>
    /// Value of a price expression on the synthetic candles, evaluated as at the end of <paramref name="stepId"/>
    /// (null when it reads something the scenario does not draw: time, objects, latest occurrences…).
    /// </summary>
    internal decimal? PriceAt(Guid stepId, StrategyTerm term)
    {
        var step = Step(stepId);
        if (step == null) return null;
        var probe = new StrategyComparison(term, "==", StrategyTerm.Const(0));
        var fake = new StrategyStep(stepId, step.Name, "", null, StrategyEvaluationMode.OnBarClose, StrategySignalKind.State,
            StrategyCondition.Leaf(probe), StrategyCondition.None(), StrategyTimeout.Unlimited);
        var links = BuildLinks(new StrategyDocument(Guid.Empty, "", "", [fake]), Steps, Objects, id => "");
        return links.FirstOrDefault()?.LeftValue;
    }

    /// <summary>Illustrative levels of <paramref name="plan"/>, evaluated as at the end of the last step.</summary>
    internal StrategyScenarioTrade? Trade(StrategyPositionPlan? plan)
    {
        if (plan == null || Steps.IsEmpty) return null;
        var last = Steps[^1];
        var priced = Steps.LastOrDefault(s => s.HasCandles);
        long width = (priced?.Candles[^1].DurationNanoseconds ?? TimeframeCatalog.Nanoseconds(DefaultSeconds)) * 6;
        long start = Math.Max(last.EndNanoseconds, priced?.EndNanoseconds ?? last.EndNanoseconds);
        decimal? entry = plan.Entry == StrategyEntryKind.Limit
            ? plan.EntryPrice is { } limit ? PriceAt(last.StepId, limit) : null
            : priced?.Candles[^1].Candle.Close; // Next open ≈ last close of the scenario (gaps are not imagined).
        decimal? stop = PriceAt(last.StepId, plan.StopLoss);
        decimal? target = plan.TakeProfit is { } tp ? PriceAt(last.StepId, tp)
            : entry is decimal e && stop is decimal sl && plan.RiskReward is decimal rr
                ? plan.Direction == StrategyDirection.Long ? e + Math.Abs(e - sl) * rr : e - Math.Abs(e - sl) * rr
                : null;
        string note = plan.Entry == StrategyEntryKind.Limit ? "Entrée limite calculée" : "Entrée au marché : ouverture suivante (illustrée par la dernière clôture)";
        if (entry == null || stop == null || target == null) note += " · niveau non calculable sur le scénario, voir l'expression";
        return new(plan.Direction, plan.Quantity, start, start + width, entry, stop, target, false, note);
    }

    // ───────────── synthetic series ─────────────

    /// <summary>
    /// Base series for the graphic simulation: the base interval is the greatest common divisor of the drawn
    /// timeframes (and of <paramref name="chartSeconds"/>), each drawn candle is split into base bars whose
    /// aggregation gives back exactly its OHLC, and periods without candles are filled with flat bars at the
    /// last close. These bars are synthetic: they are never mixed with market data.
    /// </summary>
    internal StrategyScenarioSeries ToSeries(int? chartSeconds = null, int leadingBars = 30, int trailingBars = 30)
    {
        var problems = new List<string>();
        var drawn = Steps.Where(s => s.HasCandles).ToArray();
        int gcd = Steps.Select(s => s.TimeframeSeconds).Append(chartSeconds ?? DefaultSeconds).Aggregate(Gcd);
        int baseSeconds = Math.Max(1, gcd);
        long baseNs = TimeframeCatalog.Nanoseconds(baseSeconds);
        if (drawn.Length == 0)
            return new(baseSeconds, [], Start, ["Aucune bougie dessinée : la simulation n'a aucun prix à lire."]);

        // Later steps (in business order) win when candles overlap.
        var slots = new SortedDictionary<long, (decimal Open, decimal High, decimal Low, decimal Close, bool Filler)>();
        foreach (var step in drawn.OrderBy(s => s.Index))
            foreach (var candle in step.Candles)
            {
                int parts = (int)Math.Max(1, candle.DurationNanoseconds / baseNs);
                var c = candle.Candle;
                for (int i = 0; i < parts; i++)
                {
                    long time = candle.OpenNanoseconds + i * baseNs;
                    slots[time] = Split(c, i, parts);
                }
            }
        long first = Math.Min(slots.Keys.First(), Start) - leadingBars * baseNs;
        long last = Math.Max(slots.Keys.Last(), End - baseNs) + trailingBars * baseNs;
        var bars = ImmutableArray.CreateBuilder<PriceActionCandle>();
        decimal previous = slots.Values.First().Open;
        for (long time = first; time <= last; time += baseNs)
        {
            if (slots.TryGetValue(time, out var bar))
            {
                bars.Add(new(time, bar.Open, bar.High, bar.Low, bar.Close, 1));
                previous = bar.Close;
            }
            else bars.Add(new(time, previous, previous, previous, previous, 0));
        }
        if (Problems.Any(p => p.StartsWith("Bougies simultanées", StringComparison.Ordinal)))
            problems.Add("Des étapes se chevauchent : la série synthétique garde les bougies de l'étape la plus récente.");
        return new(baseSeconds, bars.ToImmutable(), Start, [.. problems]);

        static (decimal, decimal, decimal, decimal, bool) Split(CandlePreviewConfiguration c, int index, int parts)
        {
            if (parts == 1) return (c.Open, c.High, c.Low, c.Close, false);
            // First base bar reaches both extremes from the open; the next ones walk linearly to the close.
            if (index == 0) return (c.Open, c.High, c.Low, c.Open, false);
            decimal from = c.Open + (c.Close - c.Open) * (index - 1) / (parts - 1);
            decimal to = c.Open + (c.Close - c.Open) * index / (parts - 1);
            return (from, Math.Max(from, to), Math.Min(from, to), to, false);
        }
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return Math.Abs(a);
    }
}
