using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

internal enum PriceActionCatalogItemKind
{
    Indicator,
    CompositePreset
}

internal sealed record PriceActionParameterMetadata(
    string Key,
    Type ValueType,
    object? DefaultValue,
    decimal? Minimum = null,
    decimal? Maximum = null);

internal sealed record PriceActionCatalogEntry(
    string Id,
    string Name,
    string Category,
    string Description,
    PriceActionCatalogItemKind Kind,
    IReadOnlyList<PriceActionParameterMetadata> Parameters,
    IndicatorDisplayConfiguration DefaultDisplay)
{
    public override string ToString() => Name;
}

internal static class PriceActionWorkspaceCatalog
{
    internal static IReadOnlyList<PriceActionCatalogEntry> CreateDefault()
    {
        var entries = new List<PriceActionCatalogEntry>();
        IndicatorRegistry indicators = PriceActionIndicatorCatalog.CreateDefault();
        foreach (string id in indicators.Identifiers.OrderBy(value => value, StringComparer.Ordinal))
        {
            IndicatorDescriptor descriptor = indicators.Create(id).Descriptor;
            entries.Add(new PriceActionCatalogEntry(
                descriptor.Id,
                descriptor.Name,
                descriptor.Category.ToString(),
                descriptor.Description,
                PriceActionCatalogItemKind.Indicator,
                descriptor.Parameters.Select(parameter => new PriceActionParameterMetadata(
                    parameter.Key,
                    parameter.ValueType,
                    parameter.DefaultValue)).ToArray(),
                descriptor.Display ?? DefaultDisplay(descriptor)));
        }

        CompositePresetRegistry presets = DefaultCompositePresets.Create();
        entries.AddRange(presets.Presets
            .OrderBy(preset => preset.Category)
            .ThenBy(preset => preset.Concept, StringComparer.Ordinal)
            .ThenBy(preset => preset.Id, StringComparer.Ordinal)
            .Select(preset => new PriceActionCatalogEntry(
                preset.Id,
                preset.Concept,
                preset.Category.ToString(),
                $"{preset.Description} {preset.CriteriaDocumentation}",
                PriceActionCatalogItemKind.CompositePreset,
                preset.Parameters.Select(parameter => new PriceActionParameterMetadata(
                    parameter.Key,
                    typeof(decimal),
                    parameter.DefaultValue,
                    parameter.Minimum,
                    parameter.Maximum)).ToArray(),
                new IndicatorDisplayConfiguration(
                    IndicatorDisplayKind.Composite,
                    "composite.match",
                    BiasColor(preset.Bias),
                    Size: 8,
                    Text: preset.Concept,
                    ShowInvalidated: false))));
        return entries;
    }

    private static IndicatorDisplayConfiguration DefaultDisplay(IndicatorDescriptor descriptor)
    {
        IndicatorDisplayKind kind = descriptor.Category switch
        {
            IndicatorCategory.Level => IndicatorDisplayKind.HorizontalLine,
            IndicatorCategory.Geometry => IndicatorDisplayKind.Line,
            IndicatorCategory.Extrema => IndicatorDisplayKind.Point,
            IndicatorCategory.Gap => IndicatorDisplayKind.Zone,
            IndicatorCategory.Interaction => IndicatorDisplayKind.Marker,
            IndicatorCategory.Sequence => IndicatorDisplayKind.Composite,
            IndicatorCategory.Composite => IndicatorDisplayKind.Composite,
            IndicatorCategory.Candle => IndicatorDisplayKind.CandleColor,
            _ => IndicatorDisplayKind.NumericSeries
        };
        string outputKey = descriptor.Outputs.FirstOrDefault()?.Key ?? descriptor.Id;
        return new IndicatorDisplayConfiguration(
            kind,
            outputKey,
            "#134EC3",
            kind == IndicatorDisplayKind.Zone ? 0.22 : 0.9,
            1.2,
            true,
            Size: 6,
            Text: descriptor.Name);
    }

    private static string BiasColor(CompositeBias bias) => bias switch
    {
        CompositeBias.Bullish => "#089982",
        CompositeBias.Bearish => "#F23645",
        _ => "#134EC3"
    };
}

internal sealed record PriceActionWorkspaceConfiguration(
    Guid Id,
    string CatalogId,
    string Name,
    PriceActionCatalogItemKind Kind,
    IReadOnlyDictionary<string, object?> Parameters,
    IndicatorDisplayConfiguration Display,
    bool CalculationEnabled = true)
{
    public override string ToString() => Name;
}

internal sealed class PriceActionConfigurationStore
{
    private readonly List<PriceActionWorkspaceConfiguration> _items = [];

    internal event EventHandler? Changed;

    internal IReadOnlyList<PriceActionWorkspaceConfiguration> Items => _items;

    internal PriceActionWorkspaceConfiguration Add(
        PriceActionCatalogEntry entry,
        IReadOnlyDictionary<string, object?> parameters,
        IndicatorDisplayConfiguration display,
        bool calculationEnabled = true)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ValidateParameters(entry, parameters);
        display.Validate();
        var configuration = new PriceActionWorkspaceConfiguration(
            Guid.NewGuid(),
            entry.Id,
            entry.Name,
            entry.Kind,
            new Dictionary<string, object?>(parameters, StringComparer.Ordinal),
            display,
            calculationEnabled);
        _items.Add(configuration);
        Changed?.Invoke(this, EventArgs.Empty);
        return configuration;
    }

    internal void Update(PriceActionWorkspaceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Display.Validate();
        int index = _items.FindIndex(item => item.Id == configuration.Id);
        if (index < 0)
        {
            throw new KeyNotFoundException("Unknown Price Action configuration.");
        }

        _items[index] = configuration;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal bool Remove(Guid id)
    {
        int removed = _items.RemoveAll(item => item.Id == id);
        if (removed > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed > 0;
    }

    internal void SetDisplayVisibility(Guid id, bool isVisible)
    {
        PriceActionWorkspaceConfiguration item = _items.First(value => value.Id == id);
        Update(item with { Display = item.Display with { IsVisible = isVisible } });
    }

    private static void ValidateParameters(
        PriceActionCatalogEntry entry,
        IReadOnlyDictionary<string, object?> parameters)
    {
        foreach (PriceActionParameterMetadata definition in entry.Parameters)
        {
            if (!parameters.TryGetValue(definition.Key, out object? value))
            {
                throw new ArgumentException($"Missing parameter '{definition.Key}'.", nameof(parameters));
            }

            if (value is not null && !definition.ValueType.IsInstanceOfType(value))
            {
                throw new ArgumentException(
                    $"Parameter '{definition.Key}' expects {definition.ValueType.Name}.",
                    nameof(parameters));
            }

            if (value is decimal number &&
                (number < definition.Minimum || number > definition.Maximum))
            {
                throw new ArgumentOutOfRangeException(definition.Key);
            }
        }

        string? unknown = parameters.Keys.FirstOrDefault(key =>
            entry.Parameters.All(definition => definition.Key != key));
        if (unknown is not null)
        {
            throw new ArgumentException($"Unknown parameter '{unknown}'.", nameof(parameters));
        }
    }
}
