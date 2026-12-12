using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BacktestApp.Controls;

internal sealed record PriceActionWorkspaceNodeDocument(
    Guid Id,
    string CatalogId,
    string Name,
    PriceActionCatalogItemKind Kind,
    IReadOnlyDictionary<string, JsonElement> Parameters,
    IndicatorDisplayConfiguration Display,
    bool CalculationEnabled,
    PriceActionNodeVisual? Visual = null,
    CandleSequencePreview? CandleSequence = null);

internal sealed record PriceActionWorkspaceOutputDocument(
    Guid NodeId,
    string OutputKey,
    IndicatorDisplayConfiguration Display);

internal sealed record PriceActionWorkspaceDocument(
    int SchemaVersion,
    Guid Id,
    string Name,
    string Description,
    IReadOnlyList<PriceActionWorkspaceNodeDocument> Nodes,
    IReadOnlyList<PriceActionWorkspaceConnection> Connections,
    IReadOnlyDictionary<string, Guid> References,
    IReadOnlyList<Guid> FormationConditions,
    IReadOnlyList<Guid> ConfirmationConditions,
    IReadOnlyList<Guid> InvalidationConditions,
    IReadOnlyList<Guid> ExpirationConditions,
    IReadOnlyList<PriceActionWorkspaceOutputDocument> Outputs);

internal static class PriceActionWorkspaceDocumentSerializer
{
    internal const int CurrentSchemaVersion = 3;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    internal static string Export(
        PriceActionConfigurationStore store,
        IReadOnlyList<PriceActionCatalogEntry> catalog,
        string? name = null,
        string? description = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(catalog);
        PriceActionWorkspaceValidator.ValidateOrThrow(
            store.Items,
            store.Connections,
            catalog,
            requireCompleteInputs: false);

        PriceActionWorkspaceNodeDocument[] nodes = store.Items.Select(configuration =>
        {
            PriceActionCatalogEntry entry = catalog.First(item =>
                item.Id == configuration.CatalogId);
            var parameters = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (PriceActionParameterMetadata metadata in entry.Parameters)
            {
                configuration.Parameters.TryGetValue(metadata.Key, out object? value);
                parameters.Add(
                    metadata.Key,
                    JsonSerializer.SerializeToElement(value, metadata.ValueType, Options));
            }
            return new PriceActionWorkspaceNodeDocument(
                configuration.Id,
                configuration.CatalogId,
                configuration.Name,
                configuration.Kind,
                parameters,
                configuration.Display,
                configuration.CalculationEnabled,
                configuration.Visual ?? PriceActionNodeVisual.Default(Array.IndexOf(
                    store.Items.ToArray(), configuration)),
                configuration.CandleSequence);
        }).ToArray();
        PriceActionWorkspaceOutputDocument[] outputs = store.Items
            .Where(item => item.Display.IsVisible)
            .Select(item => new PriceActionWorkspaceOutputDocument(
                item.Id,
                item.Display.OutputKey,
                item.Display))
            .ToArray();
        string normalizedName = string.IsNullOrWhiteSpace(name)
            ? store.DocumentName
            : name.Trim();
        string normalizedDescription = description?.Trim() ?? store.DocumentDescription;
        store.SetDocumentMetadata(store.DocumentId, normalizedName, normalizedDescription);
        var document = new PriceActionWorkspaceDocument(
            CurrentSchemaVersion,
            store.DocumentId,
            normalizedName,
            normalizedDescription,
            nodes,
            store.Connections.ToArray(),
            new Dictionary<string, Guid>(StringComparer.Ordinal),
            [],
            [],
            [],
            [],
            outputs);
        return JsonSerializer.Serialize(document, Options);
    }

    internal static PriceActionWorkspaceDocument Import(
        string json,
        PriceActionConfigurationStore store,
        IReadOnlyList<PriceActionCatalogEntry> catalog)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(catalog);
        PriceActionWorkspaceDocument document = JsonSerializer.Deserialize<PriceActionWorkspaceDocument>(
            json,
            Options) ?? throw new JsonException("The workspace document is empty.");
        if (document.SchemaVersion is not 1 and not 2 and not CurrentSchemaVersion)
        {
            throw new NotSupportedException(
                $"Unsupported Price Action schema version {document.SchemaVersion}.");
        }
        if (document.Id == Guid.Empty || string.IsNullOrWhiteSpace(document.Name))
        {
            throw new JsonException("The workspace identifier and name are required.");
        }
        if (document.Nodes.Select(node => node.Id).Distinct().Count() != document.Nodes.Count ||
            document.Nodes.Any(node => node.Id == Guid.Empty))
        {
            throw new JsonException("Workspace node identifiers must be non-empty and unique.");
        }

        var configurations = new List<PriceActionWorkspaceConfiguration>(document.Nodes.Count);
        for (int nodeIndex = 0; nodeIndex < document.Nodes.Count; nodeIndex++)
        {
            PriceActionWorkspaceNodeDocument node = document.Nodes[nodeIndex];
            PriceActionCatalogEntry entry = catalog.FirstOrDefault(item => item.Id == node.CatalogId)
                ?? throw new JsonException($"Unknown safe catalog component '{node.CatalogId}'.");
            var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (PriceActionParameterMetadata metadata in entry.Parameters)
            {
                if (!node.Parameters.TryGetValue(metadata.Key, out JsonElement element))
                {
                    throw new JsonException($"Missing parameter '{metadata.Key}'.");
                }
                parameters.Add(
                    metadata.Key,
                    element.Deserialize(metadata.ValueType, Options));
            }
            string? unknown = node.Parameters.Keys.FirstOrDefault(key =>
                entry.Parameters.All(parameter => parameter.Key != key));
            if (unknown is not null)
            {
                throw new JsonException($"Unknown parameter '{unknown}'.");
            }
            CandleSequencePreview? sequence = node.CandleSequence;
            if (entry.Id == "source.candle.sequence")
            {
                int count = parameters.TryGetValue("previousCandleCount", out object? value) &&
                            value is int typedCount
                    ? typedCount
                    : CandleSequencePreview.DefaultPreviousCandleCount;
                sequence ??= CandleSequencePreview.Create(count);
                if (!sequence.IsValid || sequence.PreviousCandleCount != count)
                {
                    throw new JsonException("The conditional candle sequence is invalid.");
                }
            }
            else if (sequence is not null)
            {
                throw new JsonException("Only the conditional candle sequence can contain candle preview data.");
            }
            configurations.Add(new PriceActionWorkspaceConfiguration(
                node.Id,
                entry.Id,
                string.IsNullOrWhiteSpace(node.Name) ? entry.Name : node.Name.Trim(),
                entry.Kind,
                parameters,
                node.Display.Validate(),
                node.CalculationEnabled,
                node.Visual ?? PriceActionNodeVisual.Default(nodeIndex),
                sequence));
        }

        PriceActionWorkspaceValidator.ValidateOrThrow(
            configurations,
            document.Connections,
            catalog,
            requireCompleteInputs: false);
        ValidateReferences(document, configurations);
        store.Replace(configurations, document.Connections);
        store.SetDocumentMetadata(document.Id, document.Name, document.Description);
        return document;
    }

    private static void ValidateReferences(
        PriceActionWorkspaceDocument document,
        IReadOnlyList<PriceActionWorkspaceConfiguration> nodes)
    {
        var ids = nodes.Select(node => node.Id).ToHashSet();
        IEnumerable<Guid> referenced = document.References.Values
            .Concat(document.FormationConditions)
            .Concat(document.ConfirmationConditions)
            .Concat(document.InvalidationConditions)
            .Concat(document.ExpirationConditions)
            .Concat(document.Outputs.Select(output => output.NodeId));
        if (referenced.Any(id => !ids.Contains(id)))
        {
            throw new JsonException("The document contains a reference to an unknown node.");
        }
    }
}

internal static class PriceActionWorkspaceValidator
{
    internal static IReadOnlyList<string> Validate(
        IReadOnlyList<PriceActionWorkspaceConfiguration> configurations,
        IReadOnlyList<PriceActionWorkspaceConnection> connections,
        IReadOnlyList<PriceActionCatalogEntry> catalog,
        bool requireCompleteInputs = true)
    {
        ArgumentNullException.ThrowIfNull(configurations);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(catalog);
        var errors = new List<string>();
        if (configurations.Select(item => item.Id).Distinct().Count() != configurations.Count)
        {
            errors.Add("Node identifiers must be unique.");
        }
        CandleSequencePreview[] sequences = configurations
            .Select(item => item.CandleSequence)
            .OfType<CandleSequencePreview>()
            .ToArray();
        if (sequences.Select(sequence => sequence.Id).Distinct().Count() != sequences.Length)
        {
            errors.Add("Candle sequence identifiers must be unique.");
        }
        Guid[] candleIds = sequences
            .SelectMany(sequence => sequence.Candles)
            .Select(candle => candle.Id)
            .ToArray();
        if (candleIds.Distinct().Count() != candleIds.Length)
        {
            errors.Add("Preview candle identifiers must be unique across the workspace.");
        }
        var byId = configurations.ToDictionary(item => item.Id);
        var entries = catalog.ToDictionary(item => item.Id, StringComparer.Ordinal);
        foreach (PriceActionWorkspaceConfiguration configuration in configurations)
        {
            if (!entries.TryGetValue(configuration.CatalogId, out PriceActionCatalogEntry? entry))
            {
                errors.Add($"Unknown component '{configuration.CatalogId}'.");
                continue;
            }
            try
            {
                configuration.Display.Validate();
                if (configuration.CatalogId == "source.candle.sequence" &&
                    configuration.CandleSequence?.IsValid != true)
                {
                    errors.Add($"{configuration.Name}: invalid conditional candle sequence.");
                }
                else if (configuration.CatalogId != "source.candle.sequence" &&
                         configuration.CandleSequence is not null)
                {
                    errors.Add($"{configuration.Name}: unexpected candle sequence data.");
                }
                if (configuration.CatalogId == "source.candle.sequence" &&
                    configuration.Parameters.TryGetValue(
                        "previousCandleCount", out object? previousCount) &&
                    previousCount is int count &&
                    configuration.CandleSequence?.PreviousCandleCount != count)
                {
                    errors.Add($"{configuration.Name}: candle count does not match its sequence.");
                }
                if (entry.Outputs.All(output => output.Key != configuration.Display.OutputKey))
                {
                    errors.Add(
                        $"{configuration.Name}: unknown display output " +
                        $"'{configuration.Display.OutputKey}'.");
                }
                if (configuration.Kind == PriceActionCatalogItemKind.Indicator)
                {
                    IPriceActionIndicator indicator = PriceActionIndicatorCatalog.CreateDefault()
                        .Create(configuration.CatalogId);
                    _ = new IndicatorParameterSet(indicator.Descriptor.Parameters, configuration.Parameters);
                }
                else
                {
                    CompositePreset preset = DefaultCompositePresets.Create().Get(configuration.CatalogId);
                    _ = CompositePresetEvaluator.ResolveParameters(
                        preset.Parameters,
                        configuration.Parameters.ToDictionary(
                            pair => pair.Key,
                            pair => (decimal)(pair.Value ?? 0m),
                            StringComparer.Ordinal));
                }
            }
            catch (Exception exception) when (exception is ArgumentException or KeyNotFoundException)
            {
                errors.Add($"{configuration.Name}: {exception.Message}");
            }
        }

        foreach (PriceActionWorkspaceConnection connection in connections)
        {
            if (!byId.TryGetValue(connection.SourceConfigurationId, out PriceActionWorkspaceConfiguration? source) ||
                !byId.TryGetValue(connection.TargetConfigurationId, out PriceActionWorkspaceConfiguration? target))
            {
                errors.Add("A connection references an unknown node.");
                continue;
            }
            if (!entries.TryGetValue(source.CatalogId, out PriceActionCatalogEntry? sourceEntry) ||
                !entries.TryGetValue(target.CatalogId, out PriceActionCatalogEntry? targetEntry))
            {
                continue;
            }
            IndicatorPortDefinition? output = sourceEntry.Outputs.FirstOrDefault(port =>
                port.Key == connection.SourceOutputKey);
            IndicatorPortDefinition? input = targetEntry.Inputs.FirstOrDefault(port =>
                port.Key == connection.TargetInputKey);
            if (output is null || input is null)
            {
                errors.Add("A connection references an unknown port.");
            }
            else if (output.ValueType != input.ValueType)
            {
                errors.Add($"Cannot connect {output.ValueType} to {input.ValueType}.");
            }
        }
        string? duplicateInput = connections
            .GroupBy(item => (item.TargetConfigurationId, item.TargetInputKey))
            .FirstOrDefault(group => group.Count() > 1)?.Key.TargetInputKey;
        if (duplicateInput is not null)
        {
            errors.Add($"Input '{duplicateInput}' has more than one source.");
        }
        if (HasCycle(configurations, connections))
        {
            errors.Add("The workspace contains a circular dependency.");
        }
        if (requireCompleteInputs)
        {
            foreach (PriceActionWorkspaceConfiguration configuration in configurations.Where(item =>
                         item.CalculationEnabled && item.Kind == PriceActionCatalogItemKind.Indicator))
            {
                if (!entries.TryGetValue(configuration.CatalogId, out PriceActionCatalogEntry? entry))
                {
                    continue;
                }
                foreach (IndicatorPortDefinition input in entry.Inputs.Where(input => input.IsRequired))
                {
                    if (!connections.Any(connection =>
                        connection.TargetConfigurationId == configuration.Id &&
                        connection.TargetInputKey == input.Key))
                    {
                        errors.Add($"{configuration.Name}: required input '{input.Key}' is not connected.");
                    }
                }
            }
        }
        return errors.Distinct(StringComparer.Ordinal).ToArray();
    }

    internal static void ValidateOrThrow(
        IReadOnlyList<PriceActionWorkspaceConfiguration> configurations,
        IReadOnlyList<PriceActionWorkspaceConnection> connections,
        IReadOnlyList<PriceActionCatalogEntry> catalog,
        bool requireCompleteInputs = true)
    {
        IReadOnlyList<string> errors = Validate(
            configurations,
            connections,
            catalog,
            requireCompleteInputs);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        }
    }

    private static bool HasCycle(
        IReadOnlyList<PriceActionWorkspaceConfiguration> configurations,
        IReadOnlyList<PriceActionWorkspaceConnection> connections)
    {
        var outgoing = configurations.ToDictionary(item => item.Id, _ => new List<Guid>());
        foreach (PriceActionWorkspaceConnection connection in connections)
        {
            if (outgoing.TryGetValue(connection.SourceConfigurationId, out List<Guid>? targets) &&
                outgoing.ContainsKey(connection.TargetConfigurationId))
            {
                targets.Add(connection.TargetConfigurationId);
            }
        }
        var visiting = new HashSet<Guid>();
        var visited = new HashSet<Guid>();
        bool Visit(Guid id)
        {
            if (!visiting.Add(id))
            {
                return true;
            }
            if (visited.Contains(id))
            {
                visiting.Remove(id);
                return false;
            }
            foreach (Guid target in outgoing[id])
            {
                if (Visit(target))
                {
                    return true;
                }
            }
            visiting.Remove(id);
            visited.Add(id);
            return false;
        }
        return configurations.Any(item => !visited.Contains(item.Id) && Visit(item.Id));
    }
}
