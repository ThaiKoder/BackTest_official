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
    public RectangleOptions Options { get; init; } = new();

    internal (double? Left, double? Right) Horizontal(RectanglePreviewAxis axis)
    {
        axis.Validate();
        double? left = Options.UsesLeft ? LeftTime?.PreviewPosition(axis) ?? Left : null;
        double? right = Options.UsesRight ? RightTime?.PreviewPosition(axis) ?? Right : null;
        double span = Options.Width is WidthMode.MinutesLeft or WidthMode.MinutesRight
            ? (double)Options.Span / axis.MinutesPerBar : Options.Span;
        if (Options.Width is WidthMode.BarsLeft or WidthMode.MinutesLeft) left = right - span;
        if (Options.Width is WidthMode.BarsRight or WidthMode.MinutesRight) right = left + span;
        if (left >= right) throw new InvalidDataException("La borne gauche doit précéder la droite.");
        return (left, right);
    }

    internal (double? Left, double? Right) ExtendedHorizontal(RectanglePreviewAxis axis, double? left, double? right)
    {
        double? Extend(double? x, RectangleExtension e, int direction)
        {
            double? result = e.Mode switch
            {
                ExtensionMode.None => x,
                ExtensionMode.Open or ExtensionMode.Until => null,
                ExtensionMode.Bars => x + direction * (double)e.Amount,
                ExtensionMode.Minutes => x + direction * (double)e.Amount / axis.MinutesPerBar,
                ExtensionMode.Relative => new RectangleTime(null, (int)e.Amount).PreviewPosition(axis),
                ExtensionMode.Date => new RectangleTime(e.Date, null).PreviewPosition(axis),
                _ => throw new InvalidDataException("Prolongement temporel inconnu.")
            };
            if (e.Mode != ExtensionMode.None && (result - x) * direction <= 0)
                throw new InvalidDataException("La date de prolongement doit dépasser la borne initiale.");
            return result;
        }
        return (Extend(left, Options.Left, -1), Extend(right, Options.Right, 1));
    }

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
        if (Id == Guid.Empty || !Enum.IsDefined(Anchors) || Options == null || Top == null || Bottom == null)
            throw new InvalidDataException("Définition du rectangle incomplète.");
        LeftTime?.Validate(Left);
        RightTime?.Validate(Right);
        if (Options.Width == WidthMode.Bounds && ((LeftTime == null && RightTime == null && Left >= Right) ||
            LeftTime?.AbsoluteUtc >= RightTime?.AbsoluteUtc ||
            LeftTime?.MinutesFromN >= RightTime?.MinutesFromN))
            throw new InvalidDataException("La borne gauche doit précéder la droite.");
        if (Options.UsesTop && Options.Top == null) Top.Resolve(sequence);
        if (Options.UsesBottom && Options.Bottom == null) Bottom.Resolve(sequence);
    }

    internal (decimal Top, decimal Bottom) Resolve(CandleSequencePreview sequence)
    {
        Validate(sequence);
        decimal top = Top.Resolve(sequence);
        if (Options.IsLine) return (top, top);
        decimal bottom = Bottom.Resolve(sequence);
        if (top <= bottom)
            throw new InvalidDataException("Le niveau supérieur doit dépasser le niveau inférieur.");
        return (top, bottom);
    }

    internal PatternRectangle Duplicate(IReadOnlyDictionary<Guid, Guid> ids) => this with
    {
        Id = Guid.NewGuid(),
        Top = Options.UsesTop && Options.Top == null ? Top with { CandleId = ids[Top.CandleId] } : Top,
        Bottom = Options.UsesBottom && Options.Bottom == null ? Bottom with { CandleId = ids[Bottom.CandleId] } : Bottom
    };
}
