using System;
using System.Collections.Generic;
using System.IO;

namespace BacktestApp.Controls;

// Chronological ranks of every valid detection of one pattern in the current
// closed series. It is independent from graphic objects: the display limit only
// selects which tail of this log is drawn, so detections stay available for
// calculations and future strategies.
internal sealed class PatternOccurrenceLog
{
    private readonly List<int> _ranks = [];

    internal int Count => _ranks.Count;
    internal IReadOnlyList<int> Ranks => _ranks;

    internal static int? Validate(int? maximum) => maximum is <= 0
        ? throw new InvalidDataException("Le nombre d'occurrences affichées doit être strictement positif.")
        : maximum;

    internal void Add(int rank)
    {
        if (_ranks.Count != 0 && rank <= _ranks[^1])
            throw new InvalidOperationException("Occurrences reçues dans le désordre.");
        _ranks.Add(rank);
    }

    // Drops detections that belong to a corrected or replayed-back suffix.
    internal void Rewind(int count)
    {
        while (_ranks.Count != 0 && _ranks[^1] >= count) _ranks.RemoveAt(_ranks.Count - 1);
    }

    internal void Clear() => _ranks.Clear();

    // First rank whose graphic objects must be shown; 0 means no restriction.
    internal int FirstDisplayed(int? maximum) =>
        Validate(maximum) is int limit && _ranks.Count > limit ? _ranks[^limit] : 0;
}
