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

// Only the synthetic preview has equally spaced timestamps. Never infer market
// timestamps for future bars from this scale.
internal sealed record RectanglePreviewAxis(DateTimeOffset Origin, int MinutesPerBar)
{
    internal static readonly RectanglePreviewAxis Default =
        new(new DateTimeOffset(2000, 1, 1, 12, 0, 0, TimeSpan.Zero), 15);

    internal void Validate()
    {
        if (MinutesPerBar <= 0 || Origin.Offset != TimeSpan.Zero)
            throw new InvalidDataException("Axe invalide. Indiquez N en UTC et un pas positif en minutes.");
    }
}

internal sealed record RectangleTime(DateTimeOffset? AbsoluteUtc, int? MinutesFromN)
{
    internal void Validate(int bar)
    {
        if (bar != 0 || AbsoluteUtc.HasValue == MinutesFromN.HasValue ||
            (AbsoluteUtc.HasValue && AbsoluteUtc.Value.Offset != TimeSpan.Zero))
            throw new InvalidDataException("Ancrage temporel ambigu ou invalide.");
    }

    internal double PreviewPosition(RectanglePreviewAxis axis)
    {
        if (AbsoluteUtc is { } date) return (date - axis.Origin).TotalMinutes / axis.MinutesPerBar;
        try { _ = axis.Origin.AddMinutes(MinutesFromN!.Value); }
        catch (ArgumentOutOfRangeException) { throw new InvalidDataException("Date relative hors limites."); }
        return (double)MinutesFromN.Value / axis.MinutesPerBar;
    }
}

// A missing time means the signed bar offset stored by v2, including N (zero).
internal sealed record PatternRectangle(Guid Id, RectangleAnchors Anchors, int Left, int Right,
    RectangleLevel Top, RectangleLevel Bottom)
{
    public RectangleTime? LeftTime { get; init; }
    public RectangleTime? RightTime { get; init; }

    internal (double Left, double Right) PreviewBounds(RectanglePreviewAxis axis)
    {
        axis.Validate();
        double left = LeftTime?.PreviewPosition(axis) ?? Left;
        double right = RightTime?.PreviewPosition(axis) ?? Right;
        if (left >= right)
            throw new InvalidDataException("La borne gauche doit précéder la droite sur l’axe simulé.");
        return (left, right);
    }

    internal void Validate(CandleSequencePreview sequence)
    {
        if (Id == Guid.Empty || !Enum.IsDefined(Anchors) || Top == null || Bottom == null)
            throw new InvalidDataException("Définition du rectangle incomplète.");
        LeftTime?.Validate(Left);
        RightTime?.Validate(Right);
        if ((LeftTime == null && RightTime == null && Left >= Right) ||
            LeftTime?.AbsoluteUtc >= RightTime?.AbsoluteUtc ||
            LeftTime?.MinutesFromN >= RightTime?.MinutesFromN)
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
