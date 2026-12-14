using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static BacktestApp.Controls.PatternTermKind;

namespace BacktestApp.Controls;

internal readonly record struct PatternResult<T>(T? Value, string? Error = null, bool Missing = false)
    where T : struct
{
    internal string Label => Value switch
    {
        true => "Vrai",
        false => "Faux",
        null => (Missing ? "Indisponible" : "Invalide") + $" · {Error}",
        _ => Value.ToString()!
    };
}

/// <summary>One evaluation over preview or market prices, independent of the renderer.</summary>
internal sealed class PatternPreviewEvaluator
{
    private readonly Func<int, PriceActionCandle> _read;
    private int _available;
    private readonly Dictionary<int, CandlePreviewConfiguration> _configuration;
    private readonly Dictionary<Guid, int> _positions;
    private readonly Dictionary<Guid, PatternPreset> _presets;
    private readonly Dictionary<(Guid Id, int Position), decimal> _cache = new();
    private readonly Dictionary<PatternTerm, Dictionary<int, decimal>> _means =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Guid> _active = new();
    private readonly bool _valid;
    private readonly Dictionary<Guid, PatternResult<bool>> _results = new();

    internal PatternPreviewEvaluator(CandleSequencePreview sequence, PatternPresetLibrary library)
        : this(sequence, library, sequence.Candles.Count, null) { }

    private PatternPreviewEvaluator(CandleSequencePreview sequence, PatternPresetLibrary library,
        int available, Func<int, PriceActionCandle>? market)
    {
        _valid = sequence.IsValid && sequence.Candles.DistinctBy(c => c.Id).Count() == sequence.Candles.Count;
        _configuration = _valid ? sequence.Candles.ToDictionary(c => c.BarsAgo) : [];
        _available = available;
        _read = market ?? Preview;
        _positions = _valid ? sequence.Candles.ToDictionary(c => c.Id, c => c.BarsAgo) : [];
        _presets = library.Items.ToDictionary(p => p.Id);
    }

    private PriceActionCandle Preview(int offset)
    {
        var c = _configuration[offset];
        return new(0, c.Open, c.High, c.Low, c.Close, 0);
    }

    internal static PatternResult<bool> EvaluateMarket(CandleSequencePreview configuration,
        PatternPresetLibrary library, int available, Func<int, PriceActionCandle> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var evaluator = new PatternPreviewEvaluator(configuration, library, available, read);
        return evaluator.Evaluate(library.Conditions);
    }

    internal static PatternResult<bool>[] EvaluateHistory(CandleSequencePreview configuration,
        PatternPresetLibrary library, IReadOnlyList<PriceActionCandle> history, CancellationToken token = default)
    {
        var results = new PatternResult<bool>[history.Count];
        int n = 0;
        var evaluator = new PatternPreviewEvaluator(configuration, library, 0, offset => history[n - offset]);
        for (; n < history.Count; n++)
        {
            token.ThrowIfCancellationRequested();
            // Equal timestamps are distinct chart entries. Their original order defines N - 1.
            if (!history[n].IsClosed || (n > 0 && history[n].TimestampNanoseconds < history[n - 1].TimestampNanoseconds))
                throw new ArgumentException("L’historique doit contenir des bougies clôturées par ordre chronologique.");

            // Preset and average cache keys are relative to N, including references anchored at N.
            evaluator._cache.Clear();
            evaluator._means.Clear();
            evaluator._available = n + 1;
            results[n] = evaluator.Evaluate(library.Conditions);
        }
        return results;
    }

    private PriceActionCandle Candle(int offset)
    {
        var candle = _read(offset);
        if (!candle.IsValid) throw new InvalidOperationException($"OHLC invalides pour N − {offset}.");
        return candle;
    }

    internal PatternResult<bool> ResultFor(Guid ruleId) => _results[ruleId];

    internal PatternResult<bool> Evaluate(PatternRule root)
    {
        _results.Clear();
        var result = Visit(root);
        if (!_valid) return new(null, "Séquence OHLC invalide.");
        if (result.Value == null) return result;
        if (_available < _configuration.Count)
            return new(null, $"Historique insuffisant pour N − {_configuration.Count - 1}.", true);
        bool directions = true;
        foreach (var configured in _configuration.Values)
        {
            var candle = _read(configured.BarsAgo);
            if (!candle.IsValid) return new(null, $"OHLC invalides pour {configured.ReferenceLabel}.");
            directions &= configured.Direction switch
            {
                CandleDirectionConstraint.Bullish => candle.Close > candle.Open,
                CandleDirectionConstraint.Bearish => candle.Close < candle.Open,
                _ => true
            };
        }
        return new(result.Value.Value && directions);
    }

    internal PatternResult<bool> EvaluateCondition(PatternRule rule)
    {
        _results.Clear();
        return Visit(rule);
    }

    private PatternResult<bool> Visit(PatternRule rule)
    {
        PatternResult<bool> result;
        if (rule.Comparison is { } comparison)
        {
            result = Compare(comparison);
        }
        else
        {
            // Visit every branch, even when a sibling already determines the Boolean value.
            var children = rule.Children.Select(Visit).ToArray();
            if (children.Any(c => c.Value == null))
                result = children.Where(c => c.Value == null).MinBy(c => c.Missing);
            else
                result = new(children.Length == 0 || (rule.UseOr
                    ? children.Any(c => c.Value == true) : children.All(c => c.Value == true)));
        }
        if (rule.Negated && result.Value is bool value && (rule.Comparison != null || !rule.Children.IsEmpty))
            result = new(!value);
        _results[rule.Id] = result;
        return result;
    }

    private PatternResult<bool> Compare(PatternComparison comparison)
    {
        if (!_positions.TryGetValue(comparison.CandleId, out int position))
            return new(null, "Bougie de référence introuvable.");
        var left = Number(comparison.Left, position);
        var right = Number(comparison.Right, position);
        if (left.Value is not decimal a || right.Value is not decimal b)
        {
            var failure = left.Value == null && (!left.Missing || right.Value != null) ? left : right;
            return new(null, failure.Error, failure.Missing);
        }
        return comparison.Operator switch
        {
            "==" => new(a == b),
            "!=" => new(a != b),
            ">" => new(a > b),
            ">=" => new(a >= b),
            "<" => new(a < b),
            "<=" => new(a <= b),
            "≈" when comparison.Tolerance >= 0 => new(WithinTolerance(a, b, comparison.Tolerance)),
            _ => new(null, "Opérateur ou tolérance invalide.")
        };
    }

    private static bool WithinTolerance(decimal a, decimal b, decimal tolerance)
    {
        try { return Math.Abs(a - b) <= tolerance; }
        catch (OverflowException) { return false; } // Distance exceeds every decimal tolerance.
    }

    internal PatternResult<decimal> Number(PatternTerm term, int position)
    {
        if (!_valid) return new(null, "Séquence OHLC invalide.");
        try { return new(Calculate(term, position)); }
        catch (ArgumentOutOfRangeException e) { return new(null, e.Message, true); }
        catch (InvalidOperationException e) { return new(null, e.Message); }
        catch (DivideByZeroException) { return new(null, "Division par zéro."); }
        catch (OverflowException) { return new(null, "Dépassement numérique."); }
    }

    private int Position(long index)
    {
        if (index < 0 || index >= _available)
            throw new ArgumentOutOfRangeException(null, $"Historique insuffisant pour N − {index}.");
        return (int)index;
    }

    private decimal Calculate(PatternTerm term, int position)
    {
        int arity = PatternTerm.Arity(term.Kind);
        if ((term.Left != null) != (arity > 0) || (term.Right != null) != (arity == 2) || term.Offset < 0)
            throw new InvalidOperationException("Expression incomplète ou décalage invalide.");
        decimal Left() => Calculate(term.Left!, position);
        decimal Right() => Calculate(term.Right!, position);
        int Index() => Position((term.FromN ? 0L : position) + term.Offset);
        return term.Kind switch
        {
            Open => Candle(Index()).Open,
            High => Candle(Index()).High,
            Low => Candle(Index()).Low,
            Close => Candle(Index()).Close,
            Constant or Parameter => term.Value,
            Percent => term.Value / 100m,
            Preset => Resolve(term.Reference, Index()),
            Absolute => Math.Abs(Left()),
            Sign => Math.Sign(Left()),
            Group => Left(),
            Negate => -Left(),
            Add => Left() + Right(),
            Subtract => Left() - Right(),
            Multiply => Left() * Right(),
            Divide => Left() / Right(),
            Minimum => Math.Min(Left(), Right()),
            Maximum => Math.Max(Left(), Right()),
            Average => Mean(term, position, Right()),
            _ => throw new InvalidOperationException("Opération inconnue.")
        };
    }

    private decimal Mean(PatternTerm term, int position, decimal period)
    {
        if (term.Right!.Kind is not (Constant or Parameter) || period < 1 || period != decimal.Truncate(period))
            throw new InvalidOperationException("Période invalide.");
        if (period > _available - position)
            throw new ArgumentOutOfRangeException(null, $"Historique insuffisant pour {period} bougies.");
        // Nested moving averages revisit the same windows at different depths.
        if (!_means.TryGetValue(term, out var windows))
            _means[term] = windows = new Dictionary<int, decimal>();
        if (windows.TryGetValue(position, out decimal cached)) return cached;
        decimal total = 0;
        for (int i = 0; i < (int)period; i++) total += Calculate(term.Left!, position + i);
        return windows[position] = total / period;
    }

    private decimal Resolve(Guid? reference, int position)
    {
        if (reference is not Guid id || !_presets.TryGetValue(id, out var preset))
            throw new InvalidOperationException("Preset introuvable.");
        if (_cache.TryGetValue((id, position), out decimal value)) return value;
        if (!_active.Add(id)) throw new InvalidOperationException($"Dépendance circulaire vers {preset.Name}.");
        try
        {
            value = Calculate(preset.Expression, position);
            _cache.Add((id, position), value);
            return value;
        }
        finally { _active.Remove(id); }
    }
}
