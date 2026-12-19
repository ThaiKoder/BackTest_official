using System.Text.Json.Serialization;

namespace MarketData.Core.PriceAction;

public enum CandleDirectionConstraint : byte
{
    Both,
    Bullish,
    Bearish
}

public enum CandleInteractionZone : byte
{
    High,
    Low,
    BodyTop,
    BodyBottom
}

public enum CandleCharacteristic : byte
{
    High,
    Low,
    Open,
    Close,
    BodyHigh,
    BodyLow
}

public sealed record CandlePreviewConfiguration(
    Guid Id,
    int BarsAgo,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    CandleDirectionConstraint Direction = CandleDirectionConstraint.Both,
    bool IsOhlcExplicitlyModified = false,
    IReadOnlyList<string>? FilterReferences = null)
{
    /// <summary>Temporal constraint (null: none). Not written when unset, so earlier files keep their content.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CandleTiming? Timing { get; init; }

    public bool IsValid =>
        Id != Guid.Empty &&
        BarsAgo >= 0 &&
        new PriceActionCandle(0, Open, High, Low, Close, 0).IsValid;

    public bool IsExplicitlyModified =>
        Direction != CandleDirectionConstraint.Both ||
        IsOhlcExplicitlyModified ||
        Timing is not null ||
        FilterReferences is { Count: > 0 };

    public string ReferenceLabel => BarsAgo == 0 ? "N" : $"N - {BarsAgo}";

    public CandleCharacteristic Resolve(CandleInteractionZone zone) => zone switch
    {
        CandleInteractionZone.High => CandleCharacteristic.High,
        CandleInteractionZone.Low => CandleCharacteristic.Low,
        CandleInteractionZone.BodyTop when Direction == CandleDirectionConstraint.Bullish =>
            CandleCharacteristic.Close,
        CandleInteractionZone.BodyTop when Direction == CandleDirectionConstraint.Bearish =>
            CandleCharacteristic.Open,
        CandleInteractionZone.BodyTop => CandleCharacteristic.BodyHigh,
        CandleInteractionZone.BodyBottom when Direction == CandleDirectionConstraint.Bullish =>
            CandleCharacteristic.Open,
        CandleInteractionZone.BodyBottom when Direction == CandleDirectionConstraint.Bearish =>
            CandleCharacteristic.Close,
        _ => CandleCharacteristic.BodyLow
    };

    public decimal Value(CandleCharacteristic characteristic) => characteristic switch
    {
        CandleCharacteristic.High => High,
        CandleCharacteristic.Low => Low,
        CandleCharacteristic.Open => Open,
        CandleCharacteristic.Close => Close,
        CandleCharacteristic.BodyHigh => Math.Max(Open, Close),
        CandleCharacteristic.BodyLow => Math.Min(Open, Close),
        _ => throw new ArgumentOutOfRangeException(nameof(characteristic))
    };
}

public sealed record CandleSequencePreview(
    Guid Id,
    int PreviousCandleCount,
    IReadOnlyList<CandlePreviewConfiguration> Candles)
{
    public const int DefaultPreviousCandleCount = 5;
    public const decimal InitialOpen = 45m;
    public const decimal InitialHigh = 70m;
    public const decimal InitialLow = 30m;
    public const decimal InitialClose = 55m;
    public const decimal DirectionStep = 12m;

    public bool IsValid =>
        Id != Guid.Empty &&
        PreviousCandleCount >= 0 &&
        Candles.Count == (long)PreviousCandleCount + 1 &&
        Candles.All(candle => candle.IsValid) &&
        Candles.Select(candle => candle.Id).Distinct().Count() == Candles.Count &&
        Candles.Select(candle => candle.BarsAgo).Order().SequenceEqual(
            BarsAgoRange(PreviousCandleCount));

    public static CandleSequencePreview Create(int previousCandleCount = DefaultPreviousCandleCount)
    {
        ValidateCount(previousCandleCount);
        return new CandleSequencePreview(
            Guid.NewGuid(),
            previousCandleCount,
            BarsAgoRange(previousCandleCount)
                .Select(CreateCandle)
                .OrderByDescending(candle => candle.BarsAgo)
                .ToArray());
    }

    public CandleSequencePreview Resize(int previousCandleCount)
    {
        ValidateCount(previousCandleCount);
        CandlePreviewConfiguration? referencedRemoval = Candles.FirstOrDefault(candle =>
            candle.BarsAgo > previousCandleCount &&
            candle.FilterReferences is { Count: > 0 });
        if (referencedRemoval is not null)
        {
            throw new InvalidOperationException(
                $"Cannot remove {referencedRemoval.ReferenceLabel} because it is referenced by a filter.");
        }
        var kept = Candles.Where(candle => candle.BarsAgo <= previousCandleCount).ToArray();
        CandlePreviewConfiguration? timingReference = Candles.FirstOrDefault(candle =>
            candle.BarsAgo > previousCandleCount &&
            kept.Any(other => other.Timing?.Relation?.CandleId == candle.Id));
        if (timingReference is not null)
        {
            throw new InvalidOperationException(
                $"Cannot remove {timingReference.ReferenceLabel} because a temporal constraint refers to it.");
        }
        var existing = Candles.ToDictionary(candle => candle.BarsAgo);
        CandlePreviewConfiguration[] resized = BarsAgoRange(previousCandleCount)
            .Select(barsAgo => existing.TryGetValue(barsAgo, out CandlePreviewConfiguration? candle)
                ? candle
                : CreateCandle(barsAgo))
            .OrderByDescending(candle => candle.BarsAgo)
            .ToArray();
        return (this with
        {
            PreviousCandleCount = previousCandleCount,
            Candles = resized
        }).Reflow();
    }

    public CandleSequencePreview UpdateCandle(CandlePreviewConfiguration updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        if (!updated.IsValid)
        {
            throw new ArgumentException("The preview candle must contain valid OHLC values.", nameof(updated));
        }
        if (Candles.All(candle => candle.Id != updated.Id) ||
            Candles.Any(candle => candle.Id != updated.Id && candle.BarsAgo == updated.BarsAgo))
        {
            throw new ArgumentException("The preview candle identity or BarsAgo is invalid.", nameof(updated));
        }

        CandlePreviewConfiguration[] candles = Candles
            .Select(candle => candle.Id == updated.Id ? EnforceDirection(updated) : candle)
            .ToArray();
        return (this with { Candles = candles }).Reflow();
    }

    private CandleSequencePreview Reflow()
    {
        CandlePreviewConfiguration[] chronological = Candles
            .OrderByDescending(candle => candle.BarsAgo)
            .ToArray();
        for (int index = 0; index < chronological.Length; index++)
        {
            CandlePreviewConfiguration candle = EnforceDirection(chronological[index]);
            if (index > 0 && !candle.IsOhlcExplicitlyModified)
            {
                decimal previousCenter = Center(chronological[index - 1]);
                decimal desiredCenter = candle.Direction switch
                {
                    CandleDirectionConstraint.Bullish => previousCenter + DirectionStep,
                    CandleDirectionConstraint.Bearish => previousCenter - DirectionStep,
                    _ => previousCenter
                };
                candle = Shift(candle, desiredCenter - Center(candle));
            }
            chronological[index] = candle;
        }
        return this with { Candles = chronological };
    }

    private static CandlePreviewConfiguration EnforceDirection(CandlePreviewConfiguration candle)
    {
        decimal body = Math.Max(1m, Math.Abs(candle.Close - candle.Open));
        decimal center = (candle.Open + candle.Close) / 2m;
        decimal open = candle.Open;
        decimal close = candle.Close;
        if (candle.Direction == CandleDirectionConstraint.Bullish && close <= open)
        {
            open = center - body / 2m;
            close = center + body / 2m;
        }
        else if (candle.Direction == CandleDirectionConstraint.Bearish && close >= open)
        {
            open = center + body / 2m;
            close = center - body / 2m;
        }
        decimal upperWick = Math.Max(0m, candle.High - Math.Max(candle.Open, candle.Close));
        decimal lowerWick = Math.Max(0m, Math.Min(candle.Open, candle.Close) - candle.Low);
        return candle with
        {
            Open = open,
            Close = close,
            High = Math.Max(open, close) + upperWick,
            Low = Math.Min(open, close) - lowerWick
        };
    }

    private static CandlePreviewConfiguration Shift(CandlePreviewConfiguration candle, decimal offset) =>
        candle with
        {
            Open = candle.Open + offset,
            High = candle.High + offset,
            Low = candle.Low + offset,
            Close = candle.Close + offset
        };

    private static decimal Center(CandlePreviewConfiguration candle) =>
        (candle.High + candle.Low) / 2m;

    private static CandlePreviewConfiguration CreateCandle(int barsAgo) => new(
        Guid.NewGuid(),
        barsAgo,
        InitialOpen,
        InitialHigh,
        InitialLow,
        InitialClose);

    private static void ValidateCount(int count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }
    }

    private static IEnumerable<int> BarsAgoRange(int previousCandleCount) =>
        Enumerable.Range(0, previousCandleCount).Append(previousCandleCount);
}

public readonly record struct CandlePreviewPriceScale(decimal Minimum, decimal Maximum)
{
    public const decimal InitialMinimum = 0m;
    public const decimal InitialMaximum = 100m;

    public decimal Range => Maximum - Minimum;

    public static CandlePreviewPriceScale FromCandles(
        IReadOnlyList<CandlePreviewConfiguration> candles)
    {
        ArgumentNullException.ThrowIfNull(candles);
        decimal minimum = candles.Count == 0 ? InitialMinimum : candles.Min(candle => candle.Low);
        decimal maximum = candles.Count == 0 ? InitialMaximum : candles.Max(candle => candle.High);
        minimum = Math.Min(InitialMinimum, minimum);
        maximum = Math.Max(InitialMaximum, maximum);
        if (maximum <= minimum)
        {
            maximum = minimum + 1m;
        }
        return new CandlePreviewPriceScale(minimum, maximum);
    }

    public double PriceToY(decimal price, double top, double height)
    {
        if (!double.IsFinite(top) || !double.IsFinite(height) || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }
        decimal normalized = (price - Minimum) / Math.Max(1m, Range);
        return top + height - (double)normalized * height;
    }
}

public sealed record CandleZoneSelection(
    Guid PresetId,
    Guid CandleId,
    int BarsAgo,
    string CandleReference,
    CandleInteractionZone SelectedZone,
    CandleCharacteristic SelectedCharacteristic,
    decimal PreviewValue,
    string MarketReference,
    IReadOnlyList<CandleCharacteristic> EquivalentCandidates);
