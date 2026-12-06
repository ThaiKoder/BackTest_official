namespace MarketData.Core.PriceAction;

public enum CompositePresetCategory : byte
{
    MarketStructure,
    MovementRegime,
    Candlestick,
    ChartPattern,
    LevelReaction
}

public enum CompositeBias : sbyte
{
    Bearish = -1,
    Neutral = 0,
    Bullish = 1
}

public enum CompositeComparison : byte
{
    GreaterThan,
    GreaterOrEqual,
    LessThan,
    LessOrEqual,
    Equal,
    ApproximatelyEqual,
    EventOccurred
}

public sealed record CompositeParameterDefinition(
    string Key,
    decimal DefaultValue,
    decimal? Minimum = null,
    decimal? Maximum = null);

public sealed record CompositeCriterion(
    string SourceKey,
    CompositeComparison Comparison,
    string? OperandKey = null,
    bool OperandIsMetric = false,
    decimal? Constant = null,
    string? ToleranceParameterKey = null);

public sealed record CompositeObservation(
    IReadOnlyDictionary<string, decimal> Metrics,
    IReadOnlyList<string> Events);

public sealed record CompositePreset(
    string Id,
    string Concept,
    CompositePresetCategory Category,
    CompositeBias Bias,
    Version Version,
    string Description,
    string CriteriaDocumentation,
    IReadOnlyList<CompositeCriterion> Criteria,
    IReadOnlyList<CompositeParameterDefinition> Parameters,
    SequenceDefinition? Sequence = null,
    string? SymmetryFamily = null);

public static class CompositePresetEvaluator
{
    public static bool Evaluate(
        CompositePreset preset,
        CompositeObservation observation,
        IReadOnlyDictionary<string, decimal>? parameterOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(observation);
        IReadOnlyDictionary<string, decimal> parameters = ResolveParameters(
            preset.Parameters, parameterOverrides);
        bool criteriaMatch = preset.Criteria.All(criterion => Evaluate(
            criterion, observation, parameters));
        return criteriaMatch && (preset.Sequence is null ||
            SequenceMatches(preset.Sequence, observation.Events));
    }

    public static IReadOnlyDictionary<string, decimal> ResolveParameters(
        IReadOnlyList<CompositeParameterDefinition> definitions,
        IReadOnlyDictionary<string, decimal>? overrides = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (definitions.Select(item => item.Key).Distinct(StringComparer.Ordinal).Count() !=
            definitions.Count)
        {
            throw new ArgumentException("Composite parameter keys must be unique.", nameof(definitions));
        }

        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (CompositeParameterDefinition definition in definitions)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(definition.Key);
            decimal value = overrides is not null &&
                overrides.TryGetValue(definition.Key, out decimal supplied)
                    ? supplied
                    : definition.DefaultValue;
            if (value < definition.Minimum || value > definition.Maximum)
            {
                throw new ArgumentOutOfRangeException(
                    definition.Key, value, "Composite parameter is outside its declared bounds.");
            }

            values.Add(definition.Key, value);
        }

        if (overrides is not null)
        {
            string? unknown = overrides.Keys.FirstOrDefault(key => !values.ContainsKey(key));
            if (unknown is not null)
            {
                throw new ArgumentException($"Unknown composite parameter '{unknown}'.", nameof(overrides));
            }
        }

        return values;
    }

    private static bool Evaluate(
        CompositeCriterion criterion,
        CompositeObservation observation,
        IReadOnlyDictionary<string, decimal> parameters)
    {
        if (criterion.Comparison == CompositeComparison.EventOccurred)
        {
            return observation.Events.Contains(criterion.SourceKey);
        }

        if (!observation.Metrics.TryGetValue(criterion.SourceKey, out decimal left))
        {
            return false;
        }

        decimal metricOperand = 0;
        if (criterion.OperandIsMetric &&
            (criterion.OperandKey is null ||
             !observation.Metrics.TryGetValue(criterion.OperandKey, out metricOperand)))
        {
            return false;
        }

        decimal right = criterion.Constant ??
            (criterion.OperandIsMetric
                ? metricOperand
                : criterion.OperandKey is not null
                    ? parameters[criterion.OperandKey]
                    : throw new InvalidOperationException("A metric criterion requires an operand."));
        return criterion.Comparison switch
        {
            CompositeComparison.GreaterThan => ComparisonOperators.GreaterThan(left, right),
            CompositeComparison.GreaterOrEqual => ComparisonOperators.GreaterOrEqual(left, right),
            CompositeComparison.LessThan => ComparisonOperators.LessThan(left, right),
            CompositeComparison.LessOrEqual => ComparisonOperators.LessOrEqual(left, right),
            CompositeComparison.Equal => ComparisonOperators.Equal(left, right),
            CompositeComparison.ApproximatelyEqual => ComparisonOperators.ApproximatelyEqual(
                left,
                right,
                criterion.ToleranceParameterKey is not null
                    ? parameters[criterion.ToleranceParameterKey]
                    : throw new InvalidOperationException(
                        "Approximate criteria require a tolerance parameter.")),
            _ => throw new InvalidOperationException(
                $"Unsupported composite comparison '{criterion.Comparison}'.")
        };
    }

    private static bool SequenceMatches(
        SequenceDefinition definition,
        IReadOnlyList<string> eventKinds)
    {
        var engine = new PriceSequenceEngine([definition]);
        SequenceEngineResult? result = null;
        for (int index = 0; index < eventKinds.Count; index++)
        {
            string kind = eventKinds[index];
            long timestamp = index;
            result = engine.Process(new PriceActionEvent(
                SequenceIdentity.Create($"{definition.Id}:{index}", Guid.Empty),
                kind,
                timestamp,
                timestamp,
                ConfirmationState.Confirmed,
                timestamp));
        }

        return result?.Instances.Any(item => item.State == SequenceState.Confirmed) == true;
    }
}

public sealed class CompositePresetRegistry
{
    private readonly Dictionary<string, CompositePreset> _presets =
        new(StringComparer.Ordinal);

    public IReadOnlyCollection<CompositePreset> Presets => _presets.Values;

    public void Register(CompositePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentException.ThrowIfNullOrWhiteSpace(preset.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(preset.Concept);
        ArgumentException.ThrowIfNullOrWhiteSpace(preset.Description);
        ArgumentException.ThrowIfNullOrWhiteSpace(preset.CriteriaDocumentation);
        if (preset.Version.Major <= 0)
        {
            throw new ArgumentException("Composite presets require a positive major version.", nameof(preset));
        }

        CompositePresetEvaluator.ResolveParameters(preset.Parameters);
        var parameterKeys = preset.Parameters
            .Select(item => item.Key)
            .ToHashSet(StringComparer.Ordinal);
        foreach (CompositeCriterion criterion in preset.Criteria)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(criterion.SourceKey);
            if (criterion.Comparison == CompositeComparison.EventOccurred)
            {
                continue;
            }

            if (!criterion.Constant.HasValue && criterion.OperandKey is null)
            {
                throw new ArgumentException(
                    "Metric criteria require a constant, parameter or metric operand.", nameof(preset));
            }

            if (!criterion.OperandIsMetric && criterion.OperandKey is not null &&
                !parameterKeys.Contains(criterion.OperandKey))
            {
                throw new ArgumentException(
                    $"Criterion references unknown parameter '{criterion.OperandKey}'.", nameof(preset));
            }

            if (criterion.Comparison == CompositeComparison.ApproximatelyEqual &&
                (criterion.ToleranceParameterKey is null ||
                 !parameterKeys.Contains(criterion.ToleranceParameterKey)))
            {
                throw new ArgumentException(
                    "Approximate criteria require a declared tolerance parameter.", nameof(preset));
            }
        }

        if (preset.Sequence is not null)
        {
            _ = new PriceSequenceEngine([preset.Sequence]);
        }

        if (!_presets.TryAdd(preset.Id, preset))
        {
            throw new InvalidOperationException($"Composite preset '{preset.Id}' is already registered.");
        }
    }

    public CompositePreset Get(string id) =>
        _presets.TryGetValue(id, out CompositePreset? preset)
            ? preset
            : throw new KeyNotFoundException($"Unknown composite preset '{id}'.");

    public IReadOnlyList<CompositePreset> FindByConcept(string concept) =>
        _presets.Values
            .Where(item => string.Equals(item.Concept, concept, StringComparison.Ordinal))
            .OrderBy(item => item.Id, StringComparer.Ordinal)
            .ToArray();
}
