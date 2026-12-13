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

internal enum PriceActionCatalogFamily
{
    MarketData,
    CandleSelection,
    Mathematics,
    Drawing,
    Patterns,
    Structure,
    Interactions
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
    PriceActionCatalogFamily Family,
    string Description,
    PriceActionCatalogItemKind Kind,
    IReadOnlyList<PriceActionParameterMetadata> Parameters,
    IReadOnlyList<IndicatorPortDefinition> Inputs,
    IReadOnlyList<IndicatorPortDefinition> Outputs,
    IndicatorDisplayConfiguration DefaultDisplay,
    bool IsVisibleInCatalog = true)
{
    public override string ToString() => Name;
}

internal static class PriceActionWorkspaceCatalog
{
    private static readonly HashSet<string> LegacyAliasIds = new(StringComparer.Ordinal)
    {
        "candle.pin_bar.bullish.standard.v1",
        "candle.pin_bar.bearish.standard.v1",
        "reaction.sr_flip.standard.v1"
    };

    private static readonly Lazy<IReadOnlyList<PriceActionCatalogEntry>> DefaultCatalog =
        new(BuildDefault, isThreadSafe: true);

    internal static IReadOnlyList<PriceActionCatalogEntry> CreateDefault() =>
        DefaultCatalog.Value;

    private static IReadOnlyList<PriceActionCatalogEntry> BuildDefault()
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
                FamilyFor(descriptor),
                descriptor.Description,
                PriceActionCatalogItemKind.Indicator,
                descriptor.Parameters.Select(parameter => ParameterMetadata(
                    descriptor.Id,
                    parameter)).ToArray(),
                descriptor.Inputs,
                descriptor.Outputs,
                descriptor.Display ?? DefaultDisplay(descriptor),
                descriptor.Id != "composite.preset"));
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
                FamilyFor(preset.Category),
                $"{preset.Description} {preset.CriteriaDocumentation}",
                PriceActionCatalogItemKind.CompositePreset,
                preset.Parameters.Select(parameter => new PriceActionParameterMetadata(
                    parameter.Key,
                    typeof(decimal),
                    parameter.DefaultValue,
                    parameter.Minimum,
                    parameter.Maximum)).ToArray(),
                [],
                [
                    new IndicatorPortDefinition(CompositeOutputKeys.Match, IndicatorValueType.Boolean),
                    new IndicatorPortDefinition(CompositeOutputKeys.Bias, IndicatorValueType.Number),
                    new IndicatorPortDefinition(CompositeOutputKeys.Version, IndicatorValueType.Number),
                    new IndicatorPortDefinition(CompositeOutputKeys.CriterionCount, IndicatorValueType.Number)
                ],
                new IndicatorDisplayConfiguration(
                    preset.Category == CompositePresetCategory.MarketStructure
                        ? IndicatorDisplayKind.Label
                        : IndicatorDisplayKind.Composite,
                    "composite.match",
                    BiasColor(preset.Bias),
                    Size: 8,
                    Text: preset.Concept,
                    Position: StructureLabelPosition(preset),
                    ShowInvalidated: false),
                !LegacyAliasIds.Contains(preset.Id))));
        return entries;
    }

    private static PriceActionParameterMetadata ParameterMetadata(
        string indicatorId,
        IndicatorParameterDefinition parameter) =>
        indicatorId == "source.candle.sequence" && parameter.Key == "previousCandleCount"
            ? new PriceActionParameterMetadata(
                parameter.Key,
                parameter.ValueType,
                parameter.DefaultValue,
                0,
                CandleSequencePreview.MaximumPreviousCandleCount)
            : new PriceActionParameterMetadata(
                parameter.Key,
                parameter.ValueType,
                parameter.DefaultValue);

    private static PriceActionCatalogFamily FamilyFor(IndicatorDescriptor descriptor)
    {
        if (descriptor.Id is "source.candle.select" or "source.candle.matching")
        {
            return PriceActionCatalogFamily.CandleSelection;
        }
        return descriptor.Category switch
        {
            IndicatorCategory.Source or IndicatorCategory.Candle or
                IndicatorCategory.Period or IndicatorCategory.Temporal =>
                PriceActionCatalogFamily.MarketData,
            IndicatorCategory.Mathematical or IndicatorCategory.Comparison or
                IndicatorCategory.Logical or IndicatorCategory.Movement or
                IndicatorCategory.Volatility => PriceActionCatalogFamily.Mathematics,
            IndicatorCategory.Level or IndicatorCategory.Geometry =>
                PriceActionCatalogFamily.Drawing,
            IndicatorCategory.Extrema or IndicatorCategory.Gap =>
                PriceActionCatalogFamily.Structure,
            IndicatorCategory.Interaction or IndicatorCategory.Sequence =>
                PriceActionCatalogFamily.Interactions,
            _ => PriceActionCatalogFamily.Patterns
        };
    }

    private static PriceActionCatalogFamily FamilyFor(CompositePresetCategory category) =>
        category switch
        {
            CompositePresetCategory.Candlestick or CompositePresetCategory.ChartPattern =>
                PriceActionCatalogFamily.Patterns,
            CompositePresetCategory.MarketStructure => PriceActionCatalogFamily.Structure,
            CompositePresetCategory.LevelReaction => PriceActionCatalogFamily.Interactions,
            _ => PriceActionCatalogFamily.Mathematics
        };

    private static IndicatorDisplayConfiguration DefaultDisplay(IndicatorDescriptor descriptor)
    {
        IndicatorDisplayKind kind = descriptor.Id switch
        {
            "drawing.point_from_number" => IndicatorDisplayKind.Point,
            "drawing.segment_from_points" => IndicatorDisplayKind.Segment,
            "drawing.rectangle_from_points" or "drawing.rectangle_when" =>
                IndicatorDisplayKind.Zone,
            _ => descriptor.Category switch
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
            }
        };
        if (descriptor.Id == "session.metrics")
        {
            kind = IndicatorDisplayKind.Zone;
        }
        string outputKey = PreferredOutput(descriptor, kind)?.Key ?? descriptor.Id;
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

    private static IndicatorPortDefinition? PreferredOutput(
        IndicatorDescriptor descriptor,
        IndicatorDisplayKind kind)
    {
        IndicatorValueType[] preferred = kind switch
        {
            IndicatorDisplayKind.Zone => [IndicatorValueType.Zone],
            IndicatorDisplayKind.HorizontalLine => [IndicatorValueType.Level, IndicatorValueType.Number],
            IndicatorDisplayKind.Line => [IndicatorValueType.Line, IndicatorValueType.Segment],
            IndicatorDisplayKind.Curve => [IndicatorValueType.Curve, IndicatorValueType.Series],
            IndicatorDisplayKind.Point => [IndicatorValueType.Pivot, IndicatorValueType.Point],
            IndicatorDisplayKind.Marker => [IndicatorValueType.Event, IndicatorValueType.Point],
            IndicatorDisplayKind.Composite =>
                [IndicatorValueType.Pattern, IndicatorValueType.Sequence, IndicatorValueType.Boolean],
            _ => [IndicatorValueType.Number, IndicatorValueType.Boolean]
        };
        return preferred.Select(type => descriptor.Outputs.FirstOrDefault(output =>
                output.ValueType == type))
            .FirstOrDefault(output => output is not null)
            ?? descriptor.Outputs.FirstOrDefault();
    }

    private static string BiasColor(CompositeBias bias) => bias switch
    {
        CompositeBias.Bullish => "#089982",
        CompositeBias.Bearish => "#F23645",
        _ => "#134EC3"
    };

    private static IndicatorLabelPosition StructureLabelPosition(CompositePreset preset)
    {
        if (preset.Category != CompositePresetCategory.MarketStructure)
        {
            return IndicatorLabelPosition.Auto;
        }
        return preset.Id.Contains(".hl.", StringComparison.Ordinal) ||
               preset.Id.Contains(".ll.", StringComparison.Ordinal) ||
               preset.Id.Contains("equal_low", StringComparison.Ordinal)
            ? IndicatorLabelPosition.Below
            : IndicatorLabelPosition.Above;
    }
}

internal sealed record PriceActionWorkspaceConfiguration(
    Guid Id,
    string CatalogId,
    string Name,
    PriceActionCatalogItemKind Kind,
    IReadOnlyDictionary<string, object?> Parameters,
    IndicatorDisplayConfiguration Display,
    bool CalculationEnabled = true,
    PriceActionNodeVisual? Visual = null,
    CandleSequencePreview? CandleSequence = null)
{
    public override string ToString() => Name;
}

internal sealed record PriceActionNodeVisual(
    double X,
    double Y,
    double Width = 230,
    bool IsCollapsed = false,
    int ZIndex = 0)
{
    internal static PriceActionNodeVisual Default(int index) => new(
        40 + (index % 3) * 270,
        40 + (index / 3) * 240,
        ZIndex: index);
}

internal sealed record PriceActionWorkspaceConnection(
    Guid SourceConfigurationId,
    string SourceOutputKey,
    Guid TargetConfigurationId,
    string TargetInputKey)
{
    public override string ToString() =>
        $"{SourceConfigurationId.ToString()[..8]}.{SourceOutputKey} → " +
        $"{TargetConfigurationId.ToString()[..8]}.{TargetInputKey}";
}

internal sealed class PriceActionConfigurationStore
{
    private readonly List<PriceActionWorkspaceConfiguration> _items = [];
    private readonly List<PriceActionWorkspaceConnection> _connections = [];

    internal event EventHandler? Changed;
    internal event EventHandler? DocumentMetadataChanged;

    internal IReadOnlyList<PriceActionWorkspaceConfiguration> Items => _items;
    internal IReadOnlyList<PriceActionWorkspaceConnection> Connections => _connections;
    internal string? SavedDocumentJson { get; private set; }
    internal Guid DocumentId { get; private set; } = Guid.NewGuid();
    internal string DocumentName { get; private set; } = "Custom Price Action indicator";
    internal string DocumentDescription { get; private set; } = string.Empty;

    internal PriceActionWorkspaceConfiguration Add(
        PriceActionCatalogEntry entry,
        IReadOnlyDictionary<string, object?> parameters,
        IndicatorDisplayConfiguration display,
        bool calculationEnabled = true,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ValidateParameters(entry, parameters);
        display.Validate();
        ValidateDisplayOutput(entry, display);
        var configuration = new PriceActionWorkspaceConfiguration(
            Guid.NewGuid(),
            entry.Id,
            NormalizeNodeName(name, entry.Name),
            entry.Kind,
            new Dictionary<string, object?>(parameters, StringComparer.Ordinal),
            display,
            calculationEnabled,
            PriceActionNodeVisual.Default(_items.Count),
            entry.Id == "source.candle.sequence"
                ? CandleSequencePreview.Create(GetPreviousCandleCount(parameters))
                : null);
        _items.Add(configuration);
        Changed?.Invoke(this, EventArgs.Empty);
        return configuration;
    }

    private static string NormalizeNodeName(string? name, string fallback)
    {
        string normalized = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(normalized);
        return normalized;
    }

    internal void Update(PriceActionWorkspaceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration.Name);
        configuration = configuration with { Name = configuration.Name.Trim() };
        configuration.Display.Validate();
        PriceActionCatalogEntry entry = PriceActionWorkspaceCatalog.CreateDefault()
            .First(item => item.Id == configuration.CatalogId);
        ValidateParameters(entry, configuration.Parameters);
        ValidateDisplayOutput(entry, configuration.Display);
        if (entry.Id == "source.candle.sequence")
        {
            int previousCount = GetPreviousCandleCount(configuration.Parameters);
            CandleSequencePreview sequence = configuration.CandleSequence ??
                CandleSequencePreview.Create(previousCount);
            configuration = configuration with
            {
                CandleSequence = sequence.PreviousCandleCount == previousCount
                    ? sequence
                    : sequence.Resize(previousCount)
            };
            if (!configuration.CandleSequence.IsValid)
            {
                throw new ArgumentException("The conditional candle sequence is invalid.");
            }
        }
        else
        {
            configuration = configuration with { CandleSequence = null };
        }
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
        ValidateRemoval(id);
        int removed = _items.RemoveAll(item => item.Id == id);
        if (removed > 0)
        {
            _connections.RemoveAll(connection =>
                connection.SourceConfigurationId == id ||
                connection.TargetConfigurationId == id);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed > 0;
    }

    internal void ValidateRemoval(Guid id)
    {
        PriceActionWorkspaceConfiguration? item = _items.FirstOrDefault(value => value.Id == id);
        if (item is not null && IsNamedReusableDefinition(item.CatalogId) &&
            _connections.Any(connection => connection.SourceConfigurationId == id))
        {
            throw new InvalidOperationException(
                $"Named definition '{item.Name}' is still used by another node.");
        }
    }

    internal void SetDisplayVisibility(Guid id, bool isVisible)
    {
        PriceActionWorkspaceConfiguration item = _items.First(value => value.Id == id);
        Update(item with { Display = item.Display with { IsVisible = isVisible } });
    }

    internal void UpdateVisual(Guid id, PriceActionNodeVisual visual)
    {
        ArgumentNullException.ThrowIfNull(visual);
        if (!double.IsFinite(visual.X) || !double.IsFinite(visual.Y) ||
            !double.IsFinite(visual.Width) || visual.Width < 180)
        {
            throw new ArgumentOutOfRangeException(nameof(visual));
        }
        PriceActionWorkspaceConfiguration item = _items.First(value => value.Id == id);
        Update(item with { Visual = visual });
    }

    internal PriceActionWorkspaceConfiguration Duplicate(Guid id)
    {
        PriceActionWorkspaceConfiguration source = _items.First(item => item.Id == id);
        PriceActionWorkspaceConfiguration duplicate = source with
        {
            Id = Guid.NewGuid(),
            Name = $"{source.Name} copy",
            Parameters = new Dictionary<string, object?>(source.Parameters, StringComparer.Ordinal),
            CandleSequence = source.CandleSequence is null
                ? null
                : DuplicateSequence(source.CandleSequence),
            Visual = (source.Visual ?? PriceActionNodeVisual.Default(_items.Count)) with
            {
                X = (source.Visual?.X ?? 40) + 32,
                Y = (source.Visual?.Y ?? 40) + 32,
                ZIndex = _items.Count
            }
        };
        _items.Add(duplicate);
        if (IsNamedReusableDefinition(source.CatalogId))
        {
            PriceActionWorkspaceConnection[] expressionConnections = _connections
                .Where(connection => connection.TargetConfigurationId == source.Id)
                .Select(connection => connection with { TargetConfigurationId = duplicate.Id })
                .ToArray();
            _connections.AddRange(expressionConnections);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return duplicate;
    }

    private static bool IsNamedReusableDefinition(string catalogId) =>
        catalogId is "preset.numeric.named" or "preset.boolean.named";

    private static CandleSequencePreview DuplicateSequence(CandleSequencePreview source) =>
        new(
            Guid.NewGuid(),
            source.PreviousCandleCount,
            source.Candles.Select(candle => candle with { Id = Guid.NewGuid() }).ToArray());

    private static int GetPreviousCandleCount(IReadOnlyDictionary<string, object?> parameters) =>
        parameters.TryGetValue("previousCandleCount", out object? value) && value is int count
            ? count
            : throw new ArgumentException("The previous candle count is required.", nameof(parameters));

    internal void AddConnection(
        PriceActionWorkspaceConnection connection,
        IReadOnlyList<PriceActionCatalogEntry> catalog)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(catalog);
        if (connection.SourceConfigurationId == connection.TargetConfigurationId)
        {
            throw new InvalidOperationException("A node cannot be connected to itself.");
        }

        PriceActionWorkspaceConfiguration source = _items.FirstOrDefault(item =>
            item.Id == connection.SourceConfigurationId)
            ?? throw new KeyNotFoundException("Unknown source node.");
        PriceActionWorkspaceConfiguration target = _items.FirstOrDefault(item =>
            item.Id == connection.TargetConfigurationId)
            ?? throw new KeyNotFoundException("Unknown target node.");
        PriceActionCatalogEntry sourceEntry = catalog.First(item => item.Id == source.CatalogId);
        PriceActionCatalogEntry targetEntry = catalog.First(item => item.Id == target.CatalogId);
        IndicatorPortDefinition sourcePort = sourceEntry.Outputs.FirstOrDefault(port =>
            port.Key == connection.SourceOutputKey)
            ?? throw new KeyNotFoundException("Unknown source output.");
        IndicatorPortDefinition targetPort = targetEntry.Inputs.FirstOrDefault(port =>
            port.Key == connection.TargetInputKey)
            ?? throw new KeyNotFoundException("Unknown target input.");
        if (sourcePort.ValueType != targetPort.ValueType)
        {
            throw new InvalidOperationException(
                $"Cannot connect {sourcePort.ValueType} to {targetPort.ValueType}.");
        }
        if (_connections.Any(item =>
            item.TargetConfigurationId == connection.TargetConfigurationId &&
            item.TargetInputKey == connection.TargetInputKey))
        {
            throw new InvalidOperationException("This input is already connected.");
        }
        if (_connections.Contains(connection))
        {
            throw new InvalidOperationException("This connection already exists.");
        }

        _connections.Add(connection);
        try
        {
            PriceActionWorkspaceValidator.ValidateOrThrow(
                _items,
                _connections,
                catalog,
                requireCompleteInputs: false);
        }
        catch
        {
            _connections.Remove(connection);
            throw;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal bool RemoveConnection(PriceActionWorkspaceConnection connection)
    {
        bool removed = _connections.Remove(connection);
        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        return removed;
    }

    internal void Replace(
        IEnumerable<PriceActionWorkspaceConfiguration> items,
        IEnumerable<PriceActionWorkspaceConnection> connections)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(connections);
        _items.Clear();
        _items.AddRange(items);
        _connections.Clear();
        _connections.AddRange(connections);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void SaveDocument(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        SavedDocumentJson = json;
    }

    internal void Reset()
    {
        _items.Clear();
        _connections.Clear();
        SavedDocumentJson = null;
        DocumentId = Guid.NewGuid();
        DocumentName = "Custom Price Action indicator";
        DocumentDescription = string.Empty;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void SetDocumentMetadata(Guid id, string name, string description)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("A workspace identifier cannot be empty.", nameof(id));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string normalizedName = name.Trim();
        string normalizedDescription = description?.Trim() ?? string.Empty;
        bool changed = DocumentId != id ||
                       DocumentName != normalizedName ||
                       DocumentDescription != normalizedDescription;
        DocumentId = id;
        DocumentName = normalizedName;
        DocumentDescription = normalizedDescription;
        if (changed)
        {
            DocumentMetadataChanged?.Invoke(this, EventArgs.Empty);
        }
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

    private static void ValidateDisplayOutput(
        PriceActionCatalogEntry entry,
        IndicatorDisplayConfiguration display)
    {
        if (entry.Outputs.All(output => output.Key != display.OutputKey))
        {
            throw new ArgumentException(
                $"Unknown display output '{display.OutputKey}' for '{entry.Name}'.",
                nameof(display));
        }
    }
}
