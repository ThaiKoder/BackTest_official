using System;

namespace BacktestApp.Controls;

/// <summary>
/// Defines the last market timestamp that may be exposed while replaying
/// historical data. The loaded buffer remains unchanged.
/// </summary>
internal sealed class ChartReplayState
{
    private long? _visibleThroughTimestampNs;

    public bool IsActive => _visibleThroughTimestampNs.HasValue;
    public long? VisibleThroughTimestampNs => _visibleThroughTimestampNs;

    public void Activate(long visibleThroughTimestampNs)
    {
        _visibleThroughTimestampNs = visibleThroughTimestampNs;
    }

    public void Clear()
    {
        _visibleThroughTimestampNs = null;
    }

    public bool Includes(long timestampNs)
    {
        return !_visibleThroughTimestampNs.HasValue ||
               timestampNs <= _visibleThroughTimestampNs.Value;
    }

    public int FindLastIncludedIndex(int count, Func<int, long> timestampAt)
    {
        ArgumentNullException.ThrowIfNull(timestampAt);
        if (count <= 0)
            return -1;
        if (!_visibleThroughTimestampNs.HasValue)
            return count - 1;

        int low = 0;
        int high = count;
        long cutoff = _visibleThroughTimestampNs.Value;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (timestampAt(middle) <= cutoff)
                low = middle + 1;
            else
                high = middle;
        }

        return low - 1;
    }
}
