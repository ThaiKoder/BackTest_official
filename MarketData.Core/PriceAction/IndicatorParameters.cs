using System.Text.Json.Serialization;

namespace MarketData.Core.PriceAction;

public enum IndicatorParameterKind : byte
{
    Source,
    Timeframe,
    Lookback,
    Offset,
    Threshold,
    Tolerance,
    Unit,
    Direction,
    MinimumDuration,
    MaximumDuration,
    MinimumDistance,
    MaximumDistance,
    MinimumOccurrences,
    MaximumOccurrences,
    ConfirmationMode,
    Expiration,
    Enabled,
    Custom
}

public enum MeasurementUnit : byte
{
    Ticks,
    Points,
    Percentage,
    Bars,
    Seconds,
    Minutes,
    StandardDeviation,
    MeanRangeMultiple
}

public enum ConfirmationMode : byte
{
    Immediate,
    OnBarClose,
    AfterBars,
    Explicit
}

public sealed record IndicatorParameterDefinition(
    string Key,
    IndicatorParameterKind Kind,
    [property: JsonIgnore] Type ValueType,
    object? DefaultValue,
    bool IsRequired = false)
{
    [JsonPropertyName("valueType")]
    public string SerializableValueType => ValueType.FullName ?? ValueType.Name;
}

public sealed class IndicatorParameterSet
{
    private readonly IReadOnlyDictionary<string, object?> _values;

    public IndicatorParameterSet(
        IReadOnlyList<IndicatorParameterDefinition> definitions,
        IReadOnlyDictionary<string, object?>? values = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        var known = new HashSet<string>(StringComparer.Ordinal);
        var resolved = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (IndicatorParameterDefinition definition in definitions)
        {
            if (!known.Add(definition.Key))
            {
                throw new ArgumentException(
                    $"Duplicate parameter '{definition.Key}'.", nameof(definitions));
            }

            object? value = values is not null && values.TryGetValue(definition.Key, out object? supplied)
                ? supplied
                : definition.DefaultValue;

            if (value is null && definition.IsRequired)
            {
                throw new ArgumentException(
                    $"Required parameter '{definition.Key}' is missing.", nameof(values));
            }

            if (value is not null && !definition.ValueType.IsInstanceOfType(value))
            {
                throw new ArgumentException(
                    $"Parameter '{definition.Key}' expects {definition.ValueType.Name}.",
                    nameof(values));
            }

            resolved.Add(definition.Key, value);
        }

        if (values is not null)
        {
            string? unknown = values.Keys.FirstOrDefault(key => !known.Contains(key));
            if (unknown is not null)
            {
                throw new ArgumentException(
                    $"Unknown parameter '{unknown}'.", nameof(values));
            }
        }

        _values = resolved;
    }

    public IReadOnlyDictionary<string, object?> Values => _values;

    public T Get<T>(string key)
    {
        if (!_values.TryGetValue(key, out object? value) || value is not T typedValue)
        {
            throw new KeyNotFoundException($"Parameter '{key}' is absent or not a {typeof(T).Name}.");
        }

        return typedValue;
    }
}
