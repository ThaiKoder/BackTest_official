using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BacktestApp.Controls;

internal enum RectangleAnchors { Left, Right, Top, Bottom, TopLeftBottomRight, TopRightBottomLeft }

internal sealed record RectangleLevel(Guid CandleId, CandleCharacteristic Characteristic)
{
    internal decimal Resolve(CandleSequencePreview sequence)
    {
        var candle = sequence.Candles.SingleOrDefault(c => c.Id == CandleId);
        if (candle == null || !Enum.IsDefined(Characteristic))
            throw new InvalidDataException("Bougie ou caractéristique du rectangle introuvable.");
        return candle.Value(Characteristic);
    }
}

// X is a signed bar offset from N, independent of the candle supplying Y.
internal sealed record PatternRectangle(Guid Id, RectangleAnchors Anchors, int Left, int Right,
    RectangleLevel Top, RectangleLevel Bottom)
{
    internal void Validate(CandleSequencePreview sequence)
    {
        if (Id == Guid.Empty || !Enum.IsDefined(Anchors) || Top == null || Bottom == null)
            throw new InvalidDataException("Définition du rectangle incomplète.");
        if (Left >= Right)
            throw new InvalidDataException("La borne gauche doit précéder la droite.");
        Top.Resolve(sequence);
        Bottom.Resolve(sequence);
    }

    internal (decimal Top, decimal Bottom) Resolve(CandleSequencePreview sequence)
    {
        Validate(sequence);
        decimal top = Top.Resolve(sequence);
        decimal bottom = Bottom.Resolve(sequence);
        if (top <= bottom)
            throw new InvalidDataException("Le niveau supérieur doit dépasser le niveau inférieur.");
        return (top, bottom);
    }

    internal PatternRectangle Duplicate(IReadOnlyDictionary<Guid, Guid> ids) => this with
    {
        Id = Guid.NewGuid(),
        Top = Top with { CandleId = ids[Top.CandleId] },
        Bottom = Bottom with { CandleId = ids[Bottom.CandleId] }
    };
}
