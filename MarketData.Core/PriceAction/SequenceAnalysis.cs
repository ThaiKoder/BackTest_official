using System.Security.Cryptography;
using System.Text;

namespace MarketData.Core.PriceAction;

public enum SequenceState : byte
{
    Searching,
    Forming,
    PendingConfirmation,
    Confirmed,
    Invalidated,
    Expired
}

public enum SequenceTerminalTransition : byte
{
    Confirmation,
    Invalidation,
    Expiration
}

public sealed record SequenceStepDefinition(
    string Key,
    IReadOnlySet<string> EventKinds,
    int MinimumOccurrences = 1,
    int MaximumOccurrences = 1,
    bool IsOptional = false,
    bool RequiresConsecutive = false,
    long MinimumDistanceNanoseconds = 0,
    long? MaximumDelayNanoseconds = null);

public sealed record SequenceDefinition(
    string Id,
    IReadOnlyList<SequenceStepDefinition> Steps,
    IReadOnlySet<string>? ConfirmationEventKinds = null,
    IReadOnlySet<string>? InvalidationEventKinds = null,
    long? ExpirationNanoseconds = null,
    IReadOnlyList<SequenceTerminalTransition>? TransitionPriority = null);

public sealed record SequenceInstance(
    Guid Id,
    string DefinitionId,
    SequenceState State,
    long StartedAtNanoseconds,
    long LastDetectionTimestampNanoseconds,
    long? FormationTimestampNanoseconds,
    long? ConfirmationTimestampNanoseconds,
    long? InvalidationTimestampNanoseconds,
    long? ExpirationTimestampNanoseconds,
    IReadOnlyDictionary<string, IReadOnlyList<PriceActionEvent>> References)
{
    public IReadOnlyList<PriceActionEvent> GetReferences(string stepKey) =>
        References.TryGetValue(stepKey, out IReadOnlyList<PriceActionEvent>? values)
            ? values
            : throw new KeyNotFoundException($"Unknown or unmatched sequence step '{stepKey}'.");
}

public sealed record SequenceEngineResult(
    IReadOnlyList<SequenceInstance> Instances,
    IReadOnlyList<SequenceInstance> ChangedInstances,
    IReadOnlyDictionary<string, SequenceState> ConfigurationStates);

public sealed class PriceSequenceEngine
{
    private static readonly IReadOnlyList<SequenceTerminalTransition> DefaultPriority =
    [
        SequenceTerminalTransition.Invalidation,
        SequenceTerminalTransition.Expiration,
        SequenceTerminalTransition.Confirmation
    ];

    private readonly IReadOnlyDictionary<string, SequenceDefinition> _definitions;
    private readonly Dictionary<string, List<MutableInstance>> _instances;
    private readonly HashSet<Guid> _processedEvents = [];
    private long? _lastTimestamp;

    public PriceSequenceEngine(IEnumerable<SequenceDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        SequenceDefinition[] values = definitions.ToArray();
        if (values.Length == 0)
        {
            throw new ArgumentException("At least one sequence definition is required.", nameof(definitions));
        }

        foreach (SequenceDefinition definition in values)
        {
            Validate(definition);
        }

        if (values.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != values.Length)
        {
            throw new ArgumentException("Sequence definition identifiers must be unique.", nameof(definitions));
        }

        _definitions = values.ToDictionary(item => item.Id, StringComparer.Ordinal);
        _instances = values.ToDictionary(
            item => item.Id,
            _ => new List<MutableInstance>(),
            StringComparer.Ordinal);
    }

    public SequenceEngineResult Process(PriceActionEvent occurrence)
    {
        ValidateEvent(occurrence);
        if (_lastTimestamp > occurrence.DetectionTimestampNanoseconds)
        {
            throw new ArgumentException("Sequence events must be processed chronologically.", nameof(occurrence));
        }

        if (!_processedEvents.Add(occurrence.Id))
        {
            return Snapshot([]);
        }

        _lastTimestamp = occurrence.DetectionTimestampNanoseconds;
        var changed = new List<MutableInstance>();
        foreach (SequenceDefinition definition in _definitions.Values)
        {
            List<MutableInstance> instances = _instances[definition.Id];
            foreach (MutableInstance instance in instances.Where(item => !item.IsTerminal).ToArray())
            {
                if (Advance(definition, instance, occurrence))
                {
                    changed.Add(instance);
                }
            }

            var candidate = new MutableInstance(
                SequenceIdentity.Create(definition.Id, occurrence.Id),
                definition.Id,
                occurrence.DetectionTimestampNanoseconds);
            if (FindMatchingStep(definition, candidate, occurrence) >= 0)
            {
                MutableInstance instance = candidate;
                instances.Add(instance);
                Consume(definition, instance, occurrence);
                ResolveTerminalTransitions(definition, instance, occurrence, false);
                changed.Add(instance);
            }
        }

        return Snapshot(changed);
    }

    public SequenceEngineResult Process(IEnumerable<PriceActionEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        SequenceEngineResult result = Snapshot([]);
        foreach (PriceActionEvent occurrence in events
                     .OrderBy(item => item.DetectionTimestampNanoseconds)
                     .ThenBy(item => item.Id))
        {
            result = Process(occurrence);
        }

        return result;
    }

    public void Reset()
    {
        foreach (List<MutableInstance> instances in _instances.Values)
        {
            instances.Clear();
        }

        _processedEvents.Clear();
        _lastTimestamp = null;
    }

    private bool Advance(
        SequenceDefinition definition,
        MutableInstance instance,
        PriceActionEvent occurrence)
    {
        SequenceState previousState = instance.State;
        int previousStep = instance.StepIndex;
        int previousCount = instance.TotalReferenceCount;
        bool expired = IsExpired(definition, instance, occurrence);
        bool consecutiveFailure = false;
        if (!expired)
        {
            consecutiveFailure = !Consume(definition, instance, occurrence);
        }

        ResolveTerminalTransitions(
            definition,
            instance,
            occurrence,
            expired,
            consecutiveFailure);
        instance.LastDetectionTimestampNanoseconds = occurrence.DetectionTimestampNanoseconds;
        return previousState != instance.State || previousStep != instance.StepIndex ||
            previousCount != instance.TotalReferenceCount;
    }

    private static bool Consume(
        SequenceDefinition definition,
        MutableInstance instance,
        PriceActionEvent occurrence)
    {
        if (instance.State is SequenceState.PendingConfirmation or SequenceState.Confirmed or
            SequenceState.Invalidated or SequenceState.Expired)
        {
            return true;
        }

        int candidateIndex = FindMatchingStep(definition, instance, occurrence);
        if (candidateIndex < 0)
        {
            SequenceStepDefinition expected = definition.Steps[instance.StepIndex];
            return !expected.RequiresConsecutive;
        }

        instance.StepIndex = candidateIndex;
        SequenceStepDefinition step = definition.Steps[candidateIndex];
        instance.AddReference(step.Key, occurrence);
        int count = instance.ReferenceCount(step.Key);
        if (count >= step.MaximumOccurrences)
        {
            instance.StepIndex++;
        }

        AdvanceCompletedOptionalSteps(definition, instance);
        if (instance.StepIndex >= definition.Steps.Count)
        {
            instance.State = SequenceState.PendingConfirmation;
            instance.FormationTimestampNanoseconds = occurrence.DetectionTimestampNanoseconds;
        }
        else
        {
            instance.State = SequenceState.Forming;
        }

        return true;
    }

    private static int FindMatchingStep(
        SequenceDefinition definition,
        MutableInstance instance,
        PriceActionEvent occurrence)
    {
        for (int index = instance.StepIndex; index < definition.Steps.Count; index++)
        {
            SequenceStepDefinition step = definition.Steps[index];
            int count = instance.ReferenceCount(step.Key);
            bool maySkip = step.IsOptional || count >= step.MinimumOccurrences;
            if (Matches(step, occurrence) &&
                count < step.MaximumOccurrences &&
                MeetsDistance(step, occurrence, instance.LastReference))
            {
                return index;
            }

            if (!maySkip)
            {
                return -1;
            }
        }

        return -1;
    }

    private static void AdvanceCompletedOptionalSteps(
        SequenceDefinition definition,
        MutableInstance instance)
    {
        while (instance.StepIndex < definition.Steps.Count)
        {
            SequenceStepDefinition step = definition.Steps[instance.StepIndex];
            int count = instance.ReferenceCount(step.Key);
            if (count >= step.MaximumOccurrences)
            {
                instance.StepIndex++;
                continue;
            }

            if (step.IsOptional && definition.Steps
                    .Skip(instance.StepIndex)
                    .All(item => item.IsOptional))
            {
                instance.StepIndex = definition.Steps.Count;
            }

            break;
        }
    }

    private static bool IsExpired(
        SequenceDefinition definition,
        MutableInstance instance,
        PriceActionEvent occurrence)
    {
        long timestamp = occurrence.DetectionTimestampNanoseconds;
        if (definition.ExpirationNanoseconds.HasValue &&
            timestamp - instance.StartedAtNanoseconds > definition.ExpirationNanoseconds.Value)
        {
            return true;
        }

        if (instance.StepIndex >= definition.Steps.Count)
        {
            return false;
        }

        SequenceStepDefinition step = definition.Steps[instance.StepIndex];
        return step.MaximumDelayNanoseconds.HasValue && instance.LastReference is not null &&
            timestamp - instance.LastReference.DetectionTimestampNanoseconds >
            step.MaximumDelayNanoseconds.Value;
    }

    private static void ResolveTerminalTransitions(
        SequenceDefinition definition,
        MutableInstance instance,
        PriceActionEvent occurrence,
        bool expired,
        bool consecutiveFailure = false)
    {
        bool invalidated = consecutiveFailure ||
            (definition.InvalidationEventKinds?.Contains(occurrence.Kind) ?? false);
        bool confirmed = instance.State == SequenceState.PendingConfirmation &&
            ((definition.ConfirmationEventKinds?.Count ?? 0) == 0 ||
             definition.ConfirmationEventKinds!.Contains(occurrence.Kind));
        IReadOnlyList<SequenceTerminalTransition> priority =
            definition.TransitionPriority ?? DefaultPriority;
        foreach (SequenceTerminalTransition transition in priority)
        {
            if (transition == SequenceTerminalTransition.Invalidation && invalidated)
            {
                instance.State = SequenceState.Invalidated;
                instance.InvalidationTimestampNanoseconds = occurrence.DetectionTimestampNanoseconds;
                return;
            }

            if (transition == SequenceTerminalTransition.Expiration && expired)
            {
                instance.State = SequenceState.Expired;
                instance.ExpirationTimestampNanoseconds = occurrence.DetectionTimestampNanoseconds;
                return;
            }

            if (transition == SequenceTerminalTransition.Confirmation && confirmed)
            {
                instance.State = SequenceState.Confirmed;
                instance.ConfirmationTimestampNanoseconds = occurrence.DetectionTimestampNanoseconds;
                return;
            }
        }
    }

    private SequenceEngineResult Snapshot(IEnumerable<MutableInstance> changed)
    {
        SequenceInstance[] all = _instances.Values
            .SelectMany(item => item)
            .Select(item => item.Snapshot())
            .OrderBy(item => item.StartedAtNanoseconds)
            .ThenBy(item => item.Id)
            .ToArray();
        SequenceInstance[] changedValues = changed
            .Distinct()
            .Select(item => item.Snapshot())
            .ToArray();
        IReadOnlyDictionary<string, SequenceState> states = _definitions.Keys.ToDictionary(
            id => id,
            id => ConfigurationState(_instances[id]),
            StringComparer.Ordinal);
        return new SequenceEngineResult(all, changedValues, states);
    }

    private static SequenceState ConfigurationState(IReadOnlyCollection<MutableInstance> instances)
    {
        MutableInstance? active = instances
            .Where(item => !item.IsTerminal)
            .OrderByDescending(item => item.StartedAtNanoseconds)
            .FirstOrDefault();
        return active?.State ?? instances
            .OrderByDescending(item => item.LastDetectionTimestampNanoseconds)
            .FirstOrDefault()?.State ?? SequenceState.Searching;
    }

    private static bool Matches(SequenceStepDefinition step, PriceActionEvent occurrence) =>
        step.EventKinds.Contains(occurrence.Kind);

    private static bool MeetsDistance(
        SequenceStepDefinition step,
        PriceActionEvent occurrence,
        PriceActionEvent? previous) =>
        previous is null ||
        occurrence.DetectionTimestampNanoseconds - previous.DetectionTimestampNanoseconds >=
        step.MinimumDistanceNanoseconds;

    private static void Validate(SequenceDefinition definition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Id);
        ArgumentNullException.ThrowIfNull(definition.Steps);
        if (definition.Steps.Count == 0)
        {
            throw new ArgumentException("A sequence requires at least one step.", nameof(definition));
        }

        if (definition.ExpirationNanoseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(definition));
        }

        if (definition.Steps.Select(item => item.Key).Distinct(StringComparer.Ordinal).Count() !=
            definition.Steps.Count)
        {
            throw new ArgumentException("Sequence step keys must be unique.", nameof(definition));
        }

        foreach (SequenceStepDefinition step in definition.Steps)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(step.Key);
            if (step.EventKinds is null || step.EventKinds.Count == 0 ||
                step.EventKinds.Any(string.IsNullOrWhiteSpace))
            {
                throw new ArgumentException("Every sequence step requires event kinds.", nameof(definition));
            }

            if (step.MinimumOccurrences < 0 || step.MaximumOccurrences <= 0 ||
                step.MinimumOccurrences > step.MaximumOccurrences ||
                (!step.IsOptional && step.MinimumOccurrences == 0) ||
                step.MinimumDistanceNanoseconds < 0 || step.MaximumDelayNanoseconds < 0)
            {
                throw new ArgumentException("A sequence step has invalid constraints.", nameof(definition));
            }
        }

        IReadOnlyList<SequenceTerminalTransition> priority =
            definition.TransitionPriority ?? DefaultPriority;
        if (priority.Count != 3 || priority.Distinct().Count() != 3)
        {
            throw new ArgumentException(
                "Transition priority must contain each terminal transition exactly once.",
                nameof(definition));
        }
    }

    private static void ValidateEvent(PriceActionEvent occurrence)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        ArgumentException.ThrowIfNullOrWhiteSpace(occurrence.Kind);
        if (occurrence.FormationTimestampNanoseconds > occurrence.DetectionTimestampNanoseconds ||
            occurrence.ConfirmationTimestampNanoseconds < occurrence.DetectionTimestampNanoseconds ||
            occurrence.InvalidationTimestampNanoseconds < occurrence.DetectionTimestampNanoseconds ||
            (occurrence.State == ConfirmationState.Confirmed &&
             !occurrence.ConfirmationTimestampNanoseconds.HasValue) ||
            (occurrence.State == ConfirmationState.Invalidated &&
             !occurrence.InvalidationTimestampNanoseconds.HasValue))
        {
            throw new ArgumentException("The event timestamps or state are inconsistent.", nameof(occurrence));
        }
    }

    private sealed class MutableInstance
    {
        private readonly Dictionary<string, List<PriceActionEvent>> _references =
            new(StringComparer.Ordinal);

        internal MutableInstance(Guid id, string definitionId, long startedAt)
        {
            Id = id;
            DefinitionId = definitionId;
            StartedAtNanoseconds = startedAt;
            LastDetectionTimestampNanoseconds = startedAt;
        }

        internal Guid Id { get; }
        internal string DefinitionId { get; }
        internal SequenceState State { get; set; } = SequenceState.Forming;
        internal long StartedAtNanoseconds { get; }
        internal long LastDetectionTimestampNanoseconds { get; set; }
        internal long? FormationTimestampNanoseconds { get; set; }
        internal long? ConfirmationTimestampNanoseconds { get; set; }
        internal long? InvalidationTimestampNanoseconds { get; set; }
        internal long? ExpirationTimestampNanoseconds { get; set; }
        internal int StepIndex { get; set; }
        internal PriceActionEvent? LastReference { get; private set; }
        internal int TotalReferenceCount => _references.Values.Sum(item => item.Count);
        internal bool IsTerminal => State is SequenceState.Confirmed or SequenceState.Invalidated or SequenceState.Expired;

        internal int ReferenceCount(string key) =>
            _references.TryGetValue(key, out List<PriceActionEvent>? values) ? values.Count : 0;

        internal void AddReference(string key, PriceActionEvent occurrence)
        {
            if (!_references.TryGetValue(key, out List<PriceActionEvent>? values))
            {
                values = [];
                _references.Add(key, values);
            }

            values.Add(occurrence);
            LastReference = occurrence;
            LastDetectionTimestampNanoseconds = occurrence.DetectionTimestampNanoseconds;
        }

        internal SequenceInstance Snapshot() => new(
            Id,
            DefinitionId,
            State,
            StartedAtNanoseconds,
            LastDetectionTimestampNanoseconds,
            FormationTimestampNanoseconds,
            ConfirmationTimestampNanoseconds,
            InvalidationTimestampNanoseconds,
            ExpirationTimestampNanoseconds,
            _references.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyList<PriceActionEvent>)pair.Value.ToArray(),
                StringComparer.Ordinal));
    }
}

internal static class SequenceIdentity
{
    internal static Guid Create(string definitionId, Guid firstEventId)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{definitionId}|{firstEventId:N}"));
        return new Guid(hash.AsSpan(0, 16));
    }
}
