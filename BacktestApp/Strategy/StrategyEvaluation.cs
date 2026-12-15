using BacktestApp.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using static BacktestApp.Controls.PatternTermKind;

namespace BacktestApp.Strategy;

/// <summary>
/// When a condition is evaluated. <see cref="OnBarClose"/>: N is the bar that
/// has just closed (final OHLC). <see cref="OnBarOpen"/>: N is the bar that has
/// just opened; only Open(N) and OpenTime(N) exist, N − 1 is the latest closed
/// bar. <see cref="OnTime"/>: at every advance of the simulated clock; N is the
/// latest closed bar. Intrabar evaluation (OnUpdate) is not offered: without tick
/// data the price path inside a bar is only known at the dataset base resolution.
/// </summary>
internal enum StrategyEvaluationMode
{
    OnBarClose,
    OnBarOpen,
    OnTime
}

/// <summary>
/// Which fields of N a Price Action Studio price expression reads, presets and
/// averages included. Mirrors the offset rules of <see cref="PatternPreviewEvaluator"/>:
/// a node reads bar <c>(FromN ? N : position) + Offset</c>, a preset is evaluated at
/// that bar and an average visits its operand at <c>position + i</c>.
/// </summary>
internal static class StrategyPriceReads
{
    internal static IReadOnlySet<PatternTermKind> FieldsOfN(PatternTerm term, PatternPresetLibrary presets)
    {
        var lookup = presets.Items.ToDictionary(p => p.Id);
        var fields = new HashSet<PatternTermKind>();
        var visitedPresets = new HashSet<(Guid, bool)>();

        void Visit(PatternTerm node, bool atN)
        {
            bool readsN = node.Offset == 0 && (node.FromN || atN);
            switch (node.Kind)
            {
                case Open or High or Low or Close:
                    if (readsN) fields.Add(node.Kind);
                    return;
                case Preset:
                    if (node.Reference is Guid id && lookup.TryGetValue(id, out var preset) && visitedPresets.Add((id, readsN)))
                        Visit(preset.Expression, readsN);
                    return;
                case Average:
                    // The window starts at the current position, so its first bar may
                    // be N. Later bars are older: visiting at the current position
                    // already finds every read of N, anchored (FromN) ones included.
                    Visit(node.Left!, atN);
                    return;
            }
            if (node.Left != null) Visit(node.Left, atN);
            if (node.Right != null) Visit(node.Right, atN);
        }

        Visit(term, true);
        return fields;
    }

    /// <summary>True if the expression only needs what exists when N opens: its open price.</summary>
    internal static bool AvailableAtOpen(PatternTerm term, PatternPresetLibrary presets) =>
        FieldsOfN(term, presets).All(kind => kind == Open);
}

/// <summary>
/// Nature of a signal. An <see cref="Event"/> happens at one instant (a pattern
/// has just been detected) and is consumed once. A <see cref="State"/> can stay
/// true for a while (inside a time window): it must become false again before it
/// can trigger anew.
/// </summary>
internal enum StrategySignalKind
{
    Event,
    State
}

/// <summary>
/// Rising-edge re-arming of a <see cref="StrategySignalKind.State"/>. Initially
/// armed, so a state already true when the backtest starts can trigger. Once
/// consumed it triggers again only after it has been observed false; an
/// unavailable or erroneous result neither triggers nor re-arms.
/// </summary>
internal sealed class StrategyStateLatch
{
    internal bool Armed { get; private set; } = true;

    /// <summary>Records an observation; returns whether the state may trigger now.</summary>
    internal bool Observe(PatternResult<bool> state)
    {
        if (state.Value == false) Armed = true;
        return state.Value == true && Armed;
    }

    internal void Consume() => Armed = false;

    internal void Reset() => Armed = true;
}

/// <summary>
/// Identity of one detection of a pattern: definition, N, ordinal among bars sharing N's
/// timestamp and timeframe of detection (seconds; 0 for a standalone single-series
/// feed). The same definition detected in two timeframes gives two distinct events.
/// </summary>
internal readonly record struct StrategyEventKey(Guid DefinitionId, long BarTimestampNanoseconds, int Ordinal,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int TimeframeSeconds = 0);

/// <summary>A detection, with the instant at which it became known (close of N).</summary>
internal readonly record struct StrategyEvent(StrategyEventKey Key, long AvailableAtNanoseconds);

/// <summary>
/// Consumption of <see cref="StrategySignalKind.Event"/> signals. An event can be
/// used once, and never by a step activated after it happened: a future step is
/// not validated retroactively. <see cref="Rewind"/> forgets consumptions later
/// than an instant, for a step back of the Replay.
/// </summary>
internal sealed class StrategyEventLedger
{
    private readonly Dictionary<StrategyEventKey, long> _consumed = [];

    internal int Count => _consumed.Count;

    internal bool IsUsable(StrategyEvent signal, long activationNanoseconds) =>
        signal.AvailableAtNanoseconds >= activationNanoseconds && !_consumed.ContainsKey(signal.Key);

    internal bool TryConsume(StrategyEvent signal, long activationNanoseconds, long nowNanoseconds)
    {
        if (!IsUsable(signal, activationNanoseconds)) return false;
        _consumed.Add(signal.Key, nowNanoseconds);
        return true;
    }

    internal void Rewind(long throughNanoseconds)
    {
        foreach (var key in _consumed.Where(entry => entry.Value > throughNanoseconds).Select(entry => entry.Key).ToArray())
            _consumed.Remove(key);
    }
}

/// <summary>
/// Named, reusable condition built by the user (for instance "New York Trading
/// Window"), with its evaluation mode. It is always a <see cref="StrategySignalKind.State"/>.
/// Nothing is hard-coded: the content is an ordinary <see cref="StrategyCondition"/>.
/// </summary>
internal sealed record StrategyConditionBlock(Guid Id, string Name, string Description,
    StrategyEvaluationMode Mode, StrategyCondition Condition)
{
    internal void Validate(PatternPresetLibrary presets)
    {
        if (Id == Guid.Empty) throw new InvalidOperationException("Identifiant de bloc absent.");
        if (string.IsNullOrWhiteSpace(Name)) throw new InvalidOperationException("Nommez le bloc de conditions.");
        if (!Enum.IsDefined(Mode)) throw new InvalidOperationException("Mode d'évaluation inconnu.");
        StrategyExpressionEvaluator.Check(Condition ?? throw new InvalidOperationException("Condition absente."),
            presets, Mode);
    }
}
