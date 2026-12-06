namespace MarketData.Core.PriceAction;

public static class LogicalOperators
{
    public static bool And(bool left, bool right) => left && right;
    public static bool Or(bool left, bool right) => left || right;
    public static bool Not(bool value) => !value;
    public static bool Xor(bool left, bool right) => left ^ right;
    public static bool All(IEnumerable<bool> values) => Materialize(values).All(value => value);
    public static bool Any(IEnumerable<bool> values) => Materialize(values).Any(value => value);
    public static bool None(IEnumerable<bool> values) => !Any(values);
    public static bool AtLeast(IEnumerable<bool> values, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return Count(values) >= count;
    }

    public static bool Exactly(IEnumerable<bool> values, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return Count(values) == count;
    }
    public static int Count(IEnumerable<bool> values) => Materialize(values).Count(value => value);

    private static bool[] Materialize(IEnumerable<bool> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return values.ToArray();
    }
}

public static class TemporalOperators
{
    public static bool Before(PriceActionEvent first, PriceActionEvent second) =>
        first.DetectionTimestampNanoseconds < second.DetectionTimestampNanoseconds;

    public static bool After(PriceActionEvent first, PriceActionEvent second) => Before(second, first);

    public static bool Within(PriceActionEvent first, PriceActionEvent second, long maximumNanoseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumNanoseconds);
        return AbsoluteDistance(first, second) <= maximumNanoseconds;
    }

    public static bool Since(PriceActionEvent occurrence, long timestampNanoseconds) =>
        occurrence.DetectionTimestampNanoseconds >= timestampNanoseconds;

    public static bool Until(PriceActionEvent occurrence, long timestampNanoseconds) =>
        occurrence.DetectionTimestampNanoseconds <= timestampNanoseconds;

    public static bool Consecutive(
        IEnumerable<PriceActionEvent> events,
        long expectedStepNanoseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedStepNanoseconds);
        PriceActionEvent[] ordered = Ordered(events);
        for (int index = 1; index < ordered.Length; index++)
        {
            if (ordered[index].DetectionTimestampNanoseconds -
                ordered[index - 1].DetectionTimestampNanoseconds != expectedStepNanoseconds)
            {
                return false;
            }
        }

        return true;
    }

    public static bool Occurred(
        IEnumerable<PriceActionEvent> events,
        string kind,
        long? sinceNanoseconds = null) =>
        events.Any(item =>
            string.Equals(item.Kind, kind, StringComparison.Ordinal) &&
            (!sinceNanoseconds.HasValue || item.DetectionTimestampNanoseconds >= sinceNanoseconds));

    public static int Count(IEnumerable<PriceActionEvent> events, string? kind = null) =>
        events.Count(item => kind is null || string.Equals(item.Kind, kind, StringComparison.Ordinal));

    public static PriceActionEvent? First(IEnumerable<PriceActionEvent> events) =>
        events.OrderBy(item => item.DetectionTimestampNanoseconds).FirstOrDefault();

    public static PriceActionEvent? Last(IEnumerable<PriceActionEvent> events) =>
        events.OrderByDescending(item => item.DetectionTimestampNanoseconds).FirstOrDefault();

    public static bool Sequence(
        IEnumerable<PriceActionEvent> events,
        IReadOnlyList<string> orderedKinds,
        long? maximumSpanNanoseconds = null)
    {
        ArgumentNullException.ThrowIfNull(orderedKinds);
        if (maximumSpanNanoseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumSpanNanoseconds));
        }

        if (orderedKinds.Count == 0)
        {
            return true;
        }

        PriceActionEvent[] ordered = Ordered(events);
        int expected = 0;
        long firstTimestamp = 0;
        foreach (PriceActionEvent occurrence in ordered)
        {
            if (!string.Equals(occurrence.Kind, orderedKinds[expected], StringComparison.Ordinal))
            {
                continue;
            }

            if (expected == 0)
            {
                firstTimestamp = occurrence.DetectionTimestampNanoseconds;
            }

            expected++;
            if (expected == orderedKinds.Count)
            {
                return !maximumSpanNanoseconds.HasValue ||
                    occurrence.DetectionTimestampNanoseconds - firstTimestamp <= maximumSpanNanoseconds;
            }
        }

        return false;
    }

    public static bool Persists(
        IEnumerable<PriceActionEvent> events,
        string kind,
        long fromNanoseconds,
        long throughNanoseconds) =>
        events.Any(item =>
            string.Equals(item.Kind, kind, StringComparison.Ordinal) &&
            item.FormationTimestampNanoseconds <= fromNanoseconds &&
            item.DetectionTimestampNanoseconds <= throughNanoseconds &&
            item.State is ConfirmationState.Provisional or ConfirmationState.Confirmed);

    private static long AbsoluteDistance(PriceActionEvent first, PriceActionEvent second)
    {
        long left = first.DetectionTimestampNanoseconds;
        long right = second.DetectionTimestampNanoseconds;
        return left >= right ? left - right : right - left;
    }

    private static PriceActionEvent[] Ordered(IEnumerable<PriceActionEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        return events.OrderBy(item => item.DetectionTimestampNanoseconds).ToArray();
    }
}
