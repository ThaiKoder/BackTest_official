using Avalonia;
using Avalonia.Media;
using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Indicators;

internal sealed record PriceActionWorkspacePreview(
    long ProcessedCandles,
    int PublishedItems,
    int CurrentMatches,
    string? Error = null,
    int RetainedEvents = 0,
    int CalculationCount = 0);

/// <summary>
/// Executes the safe Price Action graph before its rendering adapters. The chart
/// remains unaware of graph semantics and continues to feed ordinary
/// <see cref="IGraphIndicator"/> instances.
/// </summary>
internal sealed class PriceActionWorkspaceRuntime : IGraphIndicator
{
    private const int EventHistoryLimit = 10_000;
    private readonly IndicatorRegistry _registry = PriceActionIndicatorCatalog.CreateDefault();
    private readonly CompositePresetRegistry _presets = DefaultCompositePresets.Create();
    private IReadOnlyList<PriceActionWorkspaceConfiguration> _configurations = [];
    private IReadOnlyList<PriceActionWorkspaceConnection> _connections = [];
    private IReadOnlyDictionary<Guid, PriceActionWorkspaceConfiguration> _configurationById =
        new Dictionary<Guid, PriceActionWorkspaceConfiguration>();
    private IReadOnlyDictionary<Guid, PriceActionCatalogEntry> _entries =
        new Dictionary<Guid, PriceActionCatalogEntry>();
    private IReadOnlyDictionary<Guid, PriceActionGraphIndicatorAdapter> _adapters =
        new Dictionary<Guid, PriceActionGraphIndicatorAdapter>();
    private readonly Dictionary<Guid, List<PriceActionRenderItem>> _published = [];
    private readonly List<string> _eventHistory = [];
    private readonly HashSet<Guid> _processedPivots = [];
    private readonly Dictionary<Guid, CompositePreset> _compositeByConfigurationId = [];
    private IndicatorGraph? _graph;
    private HashSet<Guid> _graphNodeIds = [];
    private LocalPivotDetector _automaticPivots = CreateAutomaticPivots();
    private PricePivot? _previousHigh;
    private PricePivot? _previousLow;
    private TimeSpan _timeframe = TimeSpan.FromMinutes(1);
    private decimal _tickSize = 0.25m;
    private long _sequenceNumber;
    private decimal _lastClose;
    private bool _needsAutomaticStructurePivots;

    public string Name => "Price Action runtime";

    internal PriceActionWorkspacePreview Preview { get; private set; } = new(0, 0, 0);
    internal IReadOnlyList<string> ValidationErrors { get; private set; } = [];

    internal void Configure(
        IReadOnlyList<PriceActionWorkspaceConfiguration> configurations,
        IReadOnlyList<PriceActionWorkspaceConnection> connections,
        IReadOnlyList<PriceActionCatalogEntry> catalog,
        IReadOnlyDictionary<Guid, PriceActionGraphIndicatorAdapter> adapters,
        TimeSpan timeframe,
        decimal tickSize = 0.25m)
    {
        ArgumentNullException.ThrowIfNull(configurations);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(adapters);
        if (timeframe <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeframe));
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tickSize);

        _configurations = configurations.ToArray();
        _connections = connections.ToArray();
        _configurationById = _configurations.ToDictionary(item => item.Id);
        _entries = configurations.ToDictionary(
            item => item.Id,
            item => catalog.First(entry => entry.Id == item.CatalogId));
        _adapters = new Dictionary<Guid, PriceActionGraphIndicatorAdapter>(adapters);
        _compositeByConfigurationId.Clear();
        foreach (PriceActionWorkspaceConfiguration configuration in _configurations.Where(item =>
                     item.Kind == PriceActionCatalogItemKind.CompositePreset))
        {
            _compositeByConfigurationId.Add(
                configuration.Id,
                _presets.Get(configuration.CatalogId));
        }
        _timeframe = timeframe;
        _tickSize = tickSize;
        ValidationErrors = PriceActionWorkspaceValidator.Validate(
            _configurations,
            _connections,
            catalog);
        BuildExecutableGraph();
        _needsAutomaticStructurePivots = CalculateNeedsAutomaticStructurePivots();
        Reset();
    }

    public void Reset()
    {
        _graph?.Reset();
        _automaticPivots = CreateAutomaticPivots();
        _previousHigh = null;
        _previousLow = null;
        _sequenceNumber = 0;
        _lastClose = 0;
        _eventHistory.Clear();
        _processedPivots.Clear();
        _published.Clear();
        foreach (PriceActionGraphIndicatorAdapter adapter in _adapters.Values)
        {
            adapter.Publish([]);
        }
        Preview = new PriceActionWorkspacePreview(0, 0, 0,
            ValidationErrors.Count == 0 ? null : string.Join(" ", ValidationErrors));
    }

    public void OnCandle(
        long ts,
        long open,
        long high,
        long low,
        long close,
        uint volume,
        byte sym,
        double priceScale)
    {
        if (priceScale <= 0)
        {
            return;
        }

        try
        {
            decimal scale = (decimal)priceScale;
            var candle = new PriceActionCandle(
                ts,
                open / scale,
                high / scale,
                low / scale,
                close / scale,
                volume);
            _lastClose = candle.Close;
            long sequence = _sequenceNumber++;
            _processedPivots.Clear();
            var metrics = new Dictionary<string, decimal>(StringComparer.Ordinal);
            var currentEvents = new List<string>();
            var eventPoints = new Dictionary<string, PricePoint>(StringComparer.Ordinal);
            int matches = 0;

            if (_graph is not null)
            {
                IndicatorGraphResult result = _graph.Update(ts, sequence, candle);
                foreach ((Guid nodeId, IndicatorResult nodeResult) in result.NodeResults)
                {
                    PriceActionWorkspaceConfiguration configuration = _configurationById[nodeId];
                    CollectObservation(nodeId, nodeResult, metrics, currentEvents, eventPoints);
                    PublishConfiguredOutput(configuration, nodeResult, candle.Close);
                }
            }

            if (NeedsAutomaticStructurePivots())
            {
                PivotDetectionResult detected = _automaticPivots.Update(sequence, candle);
                if (detected.Confirmed is not null)
                {
                    CollectPivotRelation(detected.Confirmed, currentEvents, eventPoints);
                }
            }

            foreach (PriceActionWorkspaceConfiguration configuration in
                     _configurations.Where(item =>
                         item.CalculationEnabled &&
                         item.Kind == PriceActionCatalogItemKind.CompositePreset))
            {
                CompositePreset preset = _compositeByConfigurationId[configuration.Id];
                IReadOnlyDictionary<string, decimal> overrides = configuration.Parameters
                    .ToDictionary(
                        item => item.Key,
                        item => (decimal)(item.Value ?? 0m),
                        StringComparer.Ordinal);
                IReadOnlyList<string> observationEvents = preset.Sequence is null
                    ? currentEvents
                    : _eventHistory.Concat(currentEvents).ToArray();
                bool match = CompositePresetEvaluator.Evaluate(
                    preset,
                    new CompositeObservation(metrics, observationEvents),
                    overrides);
                if (!match)
                {
                    continue;
                }

                matches++;
                PricePoint point = FindEventPoint(preset, eventPoints) ??
                    new PricePoint(ts, candle.Close);
                Append(configuration.Id, new PriceActionRenderItem(
                    configuration.Display.Kind,
                    [new PriceActionRenderPoint(point.TimestampNanoseconds, (double)point.Price)],
                    ConfirmationState.Confirmed,
                    configuration.Display.Text ?? preset.Concept));
            }

            _eventHistory.AddRange(currentEvents);
            if (_eventHistory.Count > EventHistoryLimit)
            {
                _eventHistory.RemoveRange(0, _eventHistory.Count - EventHistoryLimit);
            }
            PublishAdapters();
            Preview = new PriceActionWorkspacePreview(
                _sequenceNumber,
                _published.Values.Sum(items => items.Count),
                matches,
                RetainedEvents: _eventHistory.Count,
                CalculationCount: _graph?.CalculationCount ?? 0);
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            Preview = Preview with { Error = exception.Message };
        }
    }

    public void Render(
        DrawingContext ctx,
        Rect plot,
        Func<long, double> tsToX,
        Func<double, double> priceToY)
    {
        // Rendering is delegated to the adapters configured in phase 14.
    }

    private void BuildExecutableGraph()
    {
        var executable = _configurations
            .Where(item => item.CalculationEnabled && item.Kind == PriceActionCatalogItemKind.Indicator)
            .Select(item => item.Id)
            .ToHashSet();
        bool changed;
        do
        {
            changed = false;
            foreach (Guid nodeId in executable.ToArray())
            {
                PriceActionCatalogEntry entry = _entries[nodeId];
                bool missing = entry.Inputs.Where(input => input.IsRequired).Any(input =>
                    !_connections.Any(connection =>
                        connection.TargetConfigurationId == nodeId &&
                        connection.TargetInputKey == input.Key &&
                        executable.Contains(connection.SourceConfigurationId)));
                if (missing)
                {
                    executable.Remove(nodeId);
                    changed = true;
                }
            }
        } while (changed);

        _graphNodeIds = executable;
        if (executable.Count == 0)
        {
            _graph = null;
            return;
        }

        var builder = new IndicatorGraphBuilder();
        foreach (PriceActionWorkspaceConfiguration configuration in
                 _configurations.Where(item => executable.Contains(item.Id)))
        {
            builder.Add(
                configuration.Id,
                _registry.Create(configuration.CatalogId),
                configuration.Parameters);
        }
        foreach (PriceActionWorkspaceConnection connection in _connections.Where(connection =>
                     executable.Contains(connection.SourceConfigurationId) &&
                     executable.Contains(connection.TargetConfigurationId)))
        {
            builder.Connect(
                connection.SourceConfigurationId,
                connection.SourceOutputKey,
                connection.TargetConfigurationId,
                connection.TargetInputKey);
        }
        _graph = builder.Build(new IndicatorInitializationContext(
            "chart",
            _tickSize,
            _timeframe,
            new Dictionary<string, object?>()));
    }

    private void CollectObservation(
        Guid nodeId,
        IndicatorResult result,
        IDictionary<string, decimal> metrics,
        ICollection<string> events,
        IDictionary<string, PricePoint> eventPoints)
    {
        foreach ((string key, IndicatorValue value) in result.Outputs)
        {
            if (!value.IsValid)
            {
                continue;
            }
            switch (value.Value)
            {
                case decimal number:
                    metrics[key] = number;
                    metrics[$"{nodeId:N}.{key}"] = number;
                    break;
                case bool boolean:
                    metrics[key] = boolean ? 1 : 0;
                    metrics[$"{nodeId:N}.{key}"] = boolean ? 1 : 0;
                    break;
                case PriceActionEvent priceEvent:
                    events.Add(priceEvent.Kind);
                    eventPoints[priceEvent.Kind] = EventPoint(priceEvent, _lastClose);
                    break;
                case EventSequence sequence:
                    foreach (PriceActionEvent sequenceEvent in sequence.Events)
                    {
                        events.Add(sequenceEvent.Kind);
                        eventPoints[sequenceEvent.Kind] = EventPoint(sequenceEvent, _lastClose);
                    }
                    break;
                case PricePivot pivot:
                    CollectPivotRelation(pivot, events, eventPoints);
                    break;
            }
        }
    }

    private void CollectPivotRelation(
        PricePivot pivot,
        ICollection<string> events,
        IDictionary<string, PricePoint> eventPoints)
    {
        if (pivot.State != ConfirmationState.Confirmed || !_processedPivots.Add(pivot.Id))
        {
            return;
        }
        PricePivot? previous = pivot.Direction == PriceDirection.Up ? _previousHigh : _previousLow;
        if (pivot.Direction == PriceDirection.Up)
        {
            _previousHigh = pivot;
        }
        else if (pivot.Direction == PriceDirection.Down)
        {
            _previousLow = pivot;
        }
        if (previous is null)
        {
            return;
        }
        PivotRelation relation = PivotAnalysis.Compare(previous, pivot, _tickSize / 2);
        string? kind = relation switch
        {
            PivotRelation.HigherHigh => "pivot.hh",
            PivotRelation.HigherLow => "pivot.hl",
            PivotRelation.LowerHigh => "pivot.lh",
            PivotRelation.LowerLow => "pivot.ll",
            PivotRelation.EqualHigh => "pivot.equal_high",
            PivotRelation.EqualLow => "pivot.equal_low",
            _ => null
        };
        if (kind is null)
        {
            return;
        }
        events.Add(kind);
        eventPoints[kind] = pivot.Point;
    }

    private void PublishConfiguredOutput(
        PriceActionWorkspaceConfiguration configuration,
        IndicatorResult result,
        decimal currentClose)
    {
        if (!result.Outputs.TryGetValue(configuration.Display.OutputKey, out IndicatorValue value) ||
            !value.IsValid)
        {
            return;
        }
        foreach (PriceActionRenderItem item in ConvertValue(configuration, value, result.TimestampNanoseconds, currentClose))
        {
            Append(configuration.Id, item);
        }
    }

    private IEnumerable<PriceActionRenderItem> ConvertValue(
        PriceActionWorkspaceConfiguration configuration,
        IndicatorValue value,
        long timestamp,
        decimal currentClose)
    {
        string? text = configuration.Display.Text;
        switch (value.Value)
        {
            case decimal number:
                yield return Item(configuration, [new(timestamp, (double)number)], text: text);
                break;
            case bool boolean when boolean:
                yield return Item(configuration, [new(timestamp, (double)currentClose)], text: text);
                break;
            case PriceActionCandle candle:
                yield return Item(configuration,
                    [
                        new(candle.TimestampNanoseconds, (double)candle.High),
                        new(candle.TimestampNanoseconds, (double)candle.Low)
                    ],
                    text: text);
                break;
            case PricePoint point:
                yield return Item(configuration, [Point(point)], text: text);
                break;
            case PricePivot pivot:
                yield return Item(configuration, [Point(pivot.Point)], pivot.State, text);
                break;
            case PriceSegment segment:
                yield return Item(configuration, [Point(segment.Start), Point(segment.End)], text: text);
                break;
            case PriceLevel level:
                yield return Item(configuration,
                    [new(level.CreatedAtNanoseconds, (double)level.Price), new(timestamp, (double)level.Price)],
                    text: text);
                break;
            case PriceZone zone:
                yield return ZoneItem(configuration, zone, timestamp, text);
                break;
            case PriceGap gap:
                yield return ZoneItem(configuration, gap.Zone, timestamp, text);
                break;
            case PriceLine line:
                long previousTimestamp = timestamp - checked(_timeframe.Ticks * 100L);
                yield return Item(configuration,
                    [
                        new(previousTimestamp, (double)line.Evaluate(previousTimestamp)),
                        new(timestamp, (double)line.Evaluate(timestamp))
                    ],
                    text: text);
                break;
            case PriceCurve curve:
                const int curveSamples = 32;
                decimal curveSpan = curve.DomainEnd - curve.DomainStart;
                PriceActionRenderPoint[] curvePoints = Enumerable.Range(0, curveSamples)
                    .Select(index =>
                    {
                        decimal x = curve.DomainStart +
                            (curveSpan * index / (curveSamples - 1));
                        return new PriceActionRenderPoint(
                            decimal.ToInt64(x),
                            (double)CurveGeometry.Evaluate(curve, x));
                    })
                    .ToArray();
                yield return Item(configuration, curvePoints, text: text);
                break;
            case IPriceInteractionTarget target:
                InteractionTargetRange range = target.Evaluate(timestamp);
                long targetStart = timestamp - checked(_timeframe.Ticks * 100L);
                yield return Item(configuration,
                    [
                        new(targetStart, (double)range.Upper),
                        new(timestamp, (double)range.Lower)
                    ],
                    text: text,
                    identity: target.Id);
                break;
            case PriceActionEvent priceEvent:
                PricePoint eventPoint = EventPoint(priceEvent, currentClose);
                yield return Item(configuration, [Point(eventPoint)], priceEvent.State,
                    text ?? priceEvent.Kind);
                break;
            case EventSequence sequence:
                yield return Item(configuration,
                    sequence.Events.Select(item => Point(EventPoint(item, currentClose))).ToArray(),
                    sequence.State,
                    text);
                break;
            case SequenceEngineResult sequenceResult:
                foreach (SequenceInstance instance in sequenceResult.ChangedInstances)
                {
                    ConfirmationState state = instance.State switch
                    {
                        SequenceState.Confirmed => ConfirmationState.Confirmed,
                        SequenceState.Invalidated or SequenceState.Expired =>
                            ConfirmationState.Invalidated,
                        _ => ConfirmationState.Provisional
                    };
                    yield return Item(configuration,
                        [
                            new(instance.StartedAtNanoseconds, (double)currentClose),
                            new(instance.LastDetectionTimestampNanoseconds, (double)currentClose)
                        ],
                        state,
                        text ?? instance.DefinitionId,
                        instance.Id);
                }
                break;
            case PricePattern pattern:
                yield return Item(configuration,
                    pattern.Sequence.Events.Select(item => Point(EventPoint(item, currentClose))).ToArray(),
                    pattern.State,
                    text ?? pattern.DefinitionId);
                break;
            case TimeSeries series:
                PriceActionRenderPoint[] points = series.TimestampsNanoseconds
                    .Zip(series.Values)
                    .Where(pair => pair.Second is decimal)
                    .Select(pair => new PriceActionRenderPoint(
                        pair.First,
                        (double)(decimal)pair.Second!))
                    .ToArray();
                if (points.Length > 0)
                {
                    yield return Item(configuration, points, text: text);
                }
                break;
        }
    }

    private static PriceActionRenderItem Item(
        PriceActionWorkspaceConfiguration configuration,
        IReadOnlyList<PriceActionRenderPoint> points,
        ConfirmationState state = ConfirmationState.Confirmed,
        string? text = null,
        Guid? identity = null) =>
        new(configuration.Display.Kind, points, state, text, identity);

    private PriceActionRenderItem ZoneItem(
        PriceActionWorkspaceConfiguration configuration,
        PriceZone zone,
        long timestamp,
        string? text)
    {
        long zoneEnd = zone.EndTimestampNanoseconds ?? timestamp;
        if (configuration.Display.LengthBars.HasValue)
        {
            long timeframeNanoseconds = checked(_timeframe.Ticks * 100L);
            long configuredEnd = checked(
                zone.CreatedAtNanoseconds +
                (configuration.Display.LengthBars.Value * timeframeNanoseconds));
            zoneEnd = Math.Min(zoneEnd, configuredEnd);
        }
        return Item(configuration,
            [
                new(zone.CreatedAtNanoseconds, (double)zone.Upper),
                new(zoneEnd, (double)zone.Lower)
            ],
            text: text,
            identity: zone.Id);
    }

    private static PriceActionRenderPoint Point(PricePoint point) =>
        new(point.TimestampNanoseconds, (double)point.Price);

    private static PricePoint EventPoint(PriceActionEvent priceEvent, decimal fallbackPrice)
    {
        decimal price = fallbackPrice;
        if (priceEvent.Data is not null)
        {
            foreach (string key in new[] { "price", "level", "close", "value" })
            {
                if (priceEvent.Data.TryGetValue(key, out object? value) && value is decimal typed)
                {
                    price = typed;
                    break;
                }
            }
        }
        return new PricePoint(priceEvent.FormationTimestampNanoseconds, price);
    }

    private PricePoint? FindEventPoint(
        CompositePreset preset,
        IReadOnlyDictionary<string, PricePoint> eventPoints)
    {
        foreach (CompositeCriterion criterion in preset.Criteria)
        {
            if (criterion.Comparison == CompositeComparison.EventOccurred &&
                eventPoints.TryGetValue(criterion.SourceKey, out PricePoint point))
            {
                return point;
            }
        }
        return null;
    }

    private void Append(Guid configurationId, PriceActionRenderItem item)
    {
        if (!_published.TryGetValue(configurationId, out List<PriceActionRenderItem>? items))
        {
            items = [];
            _published.Add(configurationId, items);
        }
        if (item.Identity.HasValue)
        {
            int existing = items.FindIndex(candidate => candidate.Identity == item.Identity);
            if (existing >= 0)
            {
                items[existing] = item;
                return;
            }
        }
        items.Add(item);
        int historyLimit = _configurationById[configurationId].Display.HistoryLimit;
        if (items.Count > historyLimit)
        {
            items.RemoveRange(0, items.Count - historyLimit);
        }
    }

    private void PublishAdapters()
    {
        foreach ((Guid id, PriceActionGraphIndicatorAdapter adapter) in _adapters)
        {
            adapter.Publish(_published.TryGetValue(id, out List<PriceActionRenderItem>? items)
                ? items
                : []);
        }
    }

    private bool NeedsAutomaticStructurePivots() => _needsAutomaticStructurePivots;

    private bool CalculateNeedsAutomaticStructurePivots() =>
        _configurations.Any(item =>
            item.CalculationEnabled &&
            item.Kind == PriceActionCatalogItemKind.CompositePreset &&
            _compositeByConfigurationId[item.Id].Criteria.Any(criterion =>
                criterion.SourceKey.StartsWith("pivot.", StringComparison.Ordinal))) &&
        !_graphNodeIds.Any(id => _configurationById[id].CatalogId is
            "pivot.local" or "pivot.reversal");

    private static LocalPivotDetector CreateAutomaticPivots() =>
        new(new LocalPivotOptions(2, 2, PricePlateauPolicy.Reject, 0, 1));
}
