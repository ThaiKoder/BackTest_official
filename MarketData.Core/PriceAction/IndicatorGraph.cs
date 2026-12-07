using System.Text.Json;

namespace MarketData.Core.PriceAction;

public readonly record struct IndicatorInputReference(Guid NodeId, string InputKey);

public sealed record IndicatorConnection(
    Guid SourceNodeId,
    string SourceOutputKey,
    Guid TargetNodeId,
    string TargetInputKey);

public sealed record IndicatorGraphResult(
    long TimestampNanoseconds,
    IReadOnlyDictionary<Guid, IndicatorResult> NodeResults);

public sealed class IndicatorGraphBuilder
{
    private readonly Dictionary<Guid, IndicatorGraphNode> _nodes = new();
    private readonly List<IndicatorConnection> _connections = new();

    public void Add(
        Guid nodeId,
        IPriceActionIndicator indicator,
        IReadOnlyDictionary<string, object?>? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(indicator);
        if (nodeId == Guid.Empty)
        {
            throw new ArgumentException("A node identifier cannot be empty.", nameof(nodeId));
        }

        if (_nodes.ContainsKey(nodeId))
        {
            throw new ArgumentException($"Node '{nodeId}' already exists.", nameof(nodeId));
        }

        ValidateDescriptor(indicator.Descriptor);
        var parameterSet = new IndicatorParameterSet(indicator.Descriptor.Parameters, parameters);
        _nodes.Add(nodeId, new IndicatorGraphNode(nodeId, indicator, parameterSet.Values));
    }

    public void Connect(
        Guid sourceNodeId,
        string sourceOutputKey,
        Guid targetNodeId,
        string targetInputKey)
    {
        IndicatorGraphNode source = RequireNode(sourceNodeId);
        IndicatorGraphNode target = RequireNode(targetNodeId);
        IndicatorPortDefinition sourcePort = RequirePort(
            source.Indicator.Descriptor.Outputs, sourceOutputKey, "output");
        IndicatorPortDefinition targetPort = RequirePort(
            target.Indicator.Descriptor.Inputs, targetInputKey, "input");

        if (sourcePort.ValueType != targetPort.ValueType)
        {
            throw new InvalidOperationException(
                $"Cannot connect {sourcePort.ValueType} to {targetPort.ValueType}.");
        }

        if (_connections.Any(connection =>
            connection.TargetNodeId == targetNodeId &&
            string.Equals(connection.TargetInputKey, targetInputKey, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                $"Input '{targetInputKey}' of node '{targetNodeId}' is already connected.");
        }

        _connections.Add(new IndicatorConnection(
            sourceNodeId,
            sourceOutputKey,
            targetNodeId,
            targetInputKey));
    }

    public IndicatorGraph Build(IndicatorInitializationContext initialization)
    {
        ArgumentNullException.ThrowIfNull(initialization);
        ValidateInitialization(initialization);
        IReadOnlyList<Guid> order = TopologicalOrder();
        return new IndicatorGraph(_nodes, _connections, order, initialization);
    }

    private IReadOnlyList<Guid> TopologicalOrder()
    {
        var incoming = _nodes.Keys.ToDictionary(nodeId => nodeId, _ => 0);
        var outgoing = _nodes.Keys.ToDictionary(nodeId => nodeId, _ => new List<Guid>());
        foreach (IndicatorConnection connection in _connections)
        {
            incoming[connection.TargetNodeId]++;
            outgoing[connection.SourceNodeId].Add(connection.TargetNodeId);
        }

        var ready = new Queue<Guid>(incoming.Where(item => item.Value == 0).Select(item => item.Key));
        var order = new List<Guid>(_nodes.Count);
        while (ready.TryDequeue(out Guid nodeId))
        {
            order.Add(nodeId);
            foreach (Guid dependent in outgoing[nodeId])
            {
                incoming[dependent]--;
                if (incoming[dependent] == 0)
                {
                    ready.Enqueue(dependent);
                }
            }
        }

        if (order.Count != _nodes.Count)
        {
            throw new InvalidOperationException("The indicator graph contains a circular dependency.");
        }

        return order;
    }

    private IndicatorGraphNode RequireNode(Guid nodeId) =>
        _nodes.TryGetValue(nodeId, out IndicatorGraphNode? node)
            ? node
            : throw new KeyNotFoundException($"Unknown indicator node '{nodeId}'.");

    private static IndicatorPortDefinition RequirePort(
        IReadOnlyList<IndicatorPortDefinition> ports,
        string key,
        string role) =>
        ports.FirstOrDefault(port => string.Equals(port.Key, key, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException($"Unknown indicator {role} '{key}'.");

    private static void ValidateDescriptor(IndicatorDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.Name);
        ArgumentOutOfRangeException.ThrowIfNegative(descriptor.MinimumHistory);
        ValidateUniquePorts(descriptor.Inputs, "input");
        ValidateUniquePorts(descriptor.Outputs, "output");
    }

    private static void ValidateUniquePorts(
        IReadOnlyList<IndicatorPortDefinition> ports,
        string role)
    {
        ArgumentNullException.ThrowIfNull(ports);
        string? duplicate = ports
            .GroupBy(port => port.Key, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1)?.Key;
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Duplicate {role} port '{duplicate}'.");
        }
    }

    private static void ValidateInitialization(IndicatorInitializationContext initialization)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(initialization.InstrumentId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(initialization.TickSize);
        if (initialization.Timeframe <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(initialization.Timeframe));
        }
    }
}

public sealed class IndicatorGraph
{
    private readonly IReadOnlyDictionary<Guid, IndicatorGraphNode> _nodes;
    private readonly IReadOnlyList<IndicatorConnection> _connections;
    private readonly IReadOnlyDictionary<Guid, IReadOnlyList<IndicatorConnection>>
        _incomingConnections;
    private readonly IReadOnlyList<Guid> _order;
    private readonly IReadOnlyDictionary<Guid, Guid> _canonicalNodes;

    internal IndicatorGraph(
        IReadOnlyDictionary<Guid, IndicatorGraphNode> nodes,
        IReadOnlyList<IndicatorConnection> connections,
        IReadOnlyList<Guid> order,
        IndicatorInitializationContext initialization)
    {
        _nodes = new Dictionary<Guid, IndicatorGraphNode>(nodes);
        _connections = connections.ToArray();
        _incomingConnections = _nodes.Keys.ToDictionary(
            nodeId => nodeId,
            nodeId => (IReadOnlyList<IndicatorConnection>)_connections
                .Where(connection => connection.TargetNodeId == nodeId)
                .ToArray());
        _order = order.ToArray();
        _canonicalNodes = FindCanonicalNodes();

        foreach (Guid nodeId in _order.Where(nodeId => _canonicalNodes[nodeId] == nodeId))
        {
            IndicatorGraphNode node = _nodes[nodeId];
            node.Indicator.Initialize(initialization with { Parameters = node.Parameters });
        }
    }

    public int NodeCount => _nodes.Count;

    public int CalculationCount => _canonicalNodes.Count(item => item.Key == item.Value);

    public IndicatorGraphResult Update(
        long timestampNanoseconds,
        long sequenceNumber,
        PriceActionCandle? candle = null,
        IReadOnlyDictionary<IndicatorInputReference, IndicatorValue>? externalInputs = null)
    {
        var results = new Dictionary<Guid, IndicatorResult>(_nodes.Count);
        foreach (Guid nodeId in _order)
        {
            Guid canonicalId = _canonicalNodes[nodeId];
            if (canonicalId != nodeId)
            {
                results[nodeId] = results[canonicalId];
                continue;
            }

            IndicatorGraphNode node = _nodes[nodeId];
            IReadOnlyDictionary<string, IndicatorValue> inputs = ResolveInputs(
                nodeId, results, externalInputs);
            ValidateRequiredInputs(node.Indicator.Descriptor.Inputs, inputs, nodeId);

            IndicatorResult result = node.Indicator.Update(new IndicatorUpdateContext(
                timestampNanoseconds,
                sequenceNumber,
                candle,
                inputs));
            ValidateResult(node.Indicator.Descriptor, result, timestampNanoseconds);
            results.Add(nodeId, result);
        }

        return new IndicatorGraphResult(timestampNanoseconds, results);
    }

    public IReadOnlyList<IndicatorGraphResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        Reset();
        var results = new List<IndicatorGraphResult>(history.Count);
        foreach (IndicatorUpdateContext update in history)
        {
            var external = update.Inputs.ToDictionary(
                item => new IndicatorInputReference(Guid.Empty, item.Key),
                item => item.Value);
            results.Add(Update(
                update.TimestampNanoseconds,
                update.SequenceNumber,
                update.Candle,
                external));
        }

        return results;
    }

    public void Reset()
    {
        foreach (Guid nodeId in _order.Where(nodeId => _canonicalNodes[nodeId] == nodeId))
        {
            _nodes[nodeId].Indicator.Reset();
        }
    }

    private IReadOnlyDictionary<Guid, Guid> FindCanonicalNodes()
    {
        var canonicalBySignature = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var canonicalNodes = new Dictionary<Guid, Guid>(_nodes.Count);
        foreach (Guid nodeId in _order)
        {
            IndicatorGraphNode node = _nodes[nodeId];
            IReadOnlyList<IndicatorConnection> incoming = _incomingConnections[nodeId];
            string dependencies = string.Join(",", incoming
                .OrderBy(connection => connection.TargetInputKey, StringComparer.Ordinal)
                .Select(connection =>
                    $"{connection.TargetInputKey}={canonicalNodes[connection.SourceNodeId]}:{connection.SourceOutputKey}"));
            bool hasExternalInput = node.Indicator.Descriptor.Inputs.Any(port =>
                incoming.All(connection => !string.Equals(
                    connection.TargetInputKey,
                    port.Key,
                    StringComparison.Ordinal)));
            string parameters = JsonSerializer.Serialize(
                node.Parameters.OrderBy(item => item.Key, StringComparer.Ordinal));
            string signature =
                $"{node.Indicator.Descriptor.Id}|{node.Indicator.Descriptor.Version}|{parameters}|{dependencies}" +
                (hasExternalInput ? $"|external:{nodeId}" : string.Empty);

            if (!canonicalBySignature.TryGetValue(signature, out Guid canonicalId))
            {
                canonicalId = nodeId;
                canonicalBySignature.Add(signature, nodeId);
            }

            canonicalNodes.Add(nodeId, canonicalId);
        }

        return canonicalNodes;
    }

    private IReadOnlyDictionary<string, IndicatorValue> ResolveInputs(
        Guid nodeId,
        IReadOnlyDictionary<Guid, IndicatorResult> results,
        IReadOnlyDictionary<IndicatorInputReference, IndicatorValue>? externalInputs)
    {
        var inputs = new Dictionary<string, IndicatorValue>(StringComparer.Ordinal);
        foreach (IndicatorConnection connection in _incomingConnections[nodeId])
        {
            Guid sourceId = _canonicalNodes[connection.SourceNodeId];
            inputs.Add(
                connection.TargetInputKey,
                results[sourceId].Outputs[connection.SourceOutputKey]);
        }

        if (externalInputs is not null)
        {
            foreach ((IndicatorInputReference reference, IndicatorValue value) in externalInputs)
            {
                if ((reference.NodeId == nodeId || reference.NodeId == Guid.Empty) &&
                    _nodes[nodeId].Indicator.Descriptor.Inputs.Any(port =>
                        string.Equals(port.Key, reference.InputKey, StringComparison.Ordinal)) &&
                    !inputs.ContainsKey(reference.InputKey))
                {
                    inputs.Add(reference.InputKey, value);
                }
            }
        }

        return inputs;
    }

    private static void ValidateRequiredInputs(
        IReadOnlyList<IndicatorPortDefinition> ports,
        IReadOnlyDictionary<string, IndicatorValue> inputs,
        Guid nodeId)
    {
        foreach (IndicatorPortDefinition port in ports)
        {
            if (port.IsRequired && !inputs.ContainsKey(port.Key))
            {
                throw new InvalidOperationException(
                    $"Required input '{port.Key}' of node '{nodeId}' has no value.");
            }

            if (inputs.TryGetValue(port.Key, out IndicatorValue value) && value.Type != port.ValueType)
            {
                throw new InvalidOperationException(
                    $"Input '{port.Key}' expects {port.ValueType}, received {value.Type}.");
            }
        }
    }

    private static void ValidateResult(
        IndicatorDescriptor descriptor,
        IndicatorResult result,
        long expectedTimestamp)
    {
        if (result.TimestampNanoseconds != expectedTimestamp)
        {
            throw new InvalidOperationException(
                $"Indicator '{descriptor.Id}' returned a result for another timestamp.");
        }

        foreach (IndicatorPortDefinition port in descriptor.Outputs)
        {
            if (!result.Outputs.TryGetValue(port.Key, out IndicatorValue value))
            {
                throw new InvalidOperationException(
                    $"Indicator '{descriptor.Id}' did not produce output '{port.Key}'.");
            }

            if (value.Type != port.ValueType)
            {
                throw new InvalidOperationException(
                    $"Output '{port.Key}' declared {port.ValueType}, received {value.Type}.");
            }
        }
    }
}

internal sealed record IndicatorGraphNode(
    Guid Id,
    IPriceActionIndicator Indicator,
    IReadOnlyDictionary<string, object?> Parameters);
