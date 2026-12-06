using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MarketData.Core.PriceAction;

public enum PeriodPriceSelector : byte
{
    Open,
    High,
    Low,
    Close,
    Midpoint
}

public static class PriceLevelFactory
{
    public static PriceLevel FromPivot(PricePivot pivot) =>
        FromPoint(pivot.Point);

    public static PriceLevel FromPoint(PricePoint point) =>
        Create(point.Price, point.TimestampNanoseconds, "point");

    public static PriceLevel Manual(decimal price, long createdAtNanoseconds) =>
        Create(price, createdAtNanoseconds, "manual");

    public static PriceLevel FromPeriod(OhlcPeriod period, PeriodPriceSelector selector)
    {
        ArgumentNullException.ThrowIfNull(period);
        decimal price = selector switch
        {
            PeriodPriceSelector.Open => period.Open,
            PeriodPriceSelector.High => period.High,
            PeriodPriceSelector.Low => period.Low,
            PeriodPriceSelector.Close => period.Close,
            PeriodPriceSelector.Midpoint => period.Midpoint,
            _ => throw new ArgumentOutOfRangeException(nameof(selector))
        };
        return Create(price, period.StartTimestampNanoseconds, $"period:{selector}");
    }

    public static PriceLevel NearestInterval(
        decimal price,
        decimal interval,
        long createdAtNanoseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(interval);
        decimal rounded = Math.Round(
            price / interval,
            0,
            MidpointRounding.AwayFromZero) * interval;
        return Create(rounded, createdAtNanoseconds, $"interval:{interval}");
    }

    public static PriceLevel FromCluster(PriceCluster cluster) =>
        Create(cluster.Center, cluster.CreatedAtNanoseconds, "cluster");

    private static PriceLevel Create(decimal price, long timestamp, string source) => new(
        PriceObjectIdentity.Create("level", timestamp, source, price),
        price,
        timestamp);
}

public static class PriceZoneFactory
{
    public static PriceZone Between(
        decimal first,
        decimal second,
        long createdAtNanoseconds) =>
        Create(Math.Min(first, second), Math.Max(first, second), createdAtNanoseconds, "between");

    public static PriceZone Around(
        decimal center,
        decimal width,
        long createdAtNanoseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        decimal halfWidth = width / 2;
        return Create(center - halfWidth, center + halfWidth, createdAtNanoseconds, "around");
    }

    public static PriceZone FromMovement(PriceSegment movement) =>
        Create(
            Math.Min(movement.Start.Price, movement.End.Price),
            Math.Max(movement.Start.Price, movement.End.Price),
            movement.Start.TimestampNanoseconds,
            "movement");

    public static PriceZone FromCandle(PriceActionCandle candle, bool bodyOnly = false)
    {
        PriceInterval interval = bodyOnly
            ? PriceInterval.FromBody(candle)
            : PriceInterval.FromRange(candle);
        return Create(interval.Low, interval.High, candle.TimestampNanoseconds,
            bodyOnly ? "candle-body" : "candle-range");
    }

    public static PriceZone FromPeriod(OhlcPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        return Create(period.Low, period.High, period.StartTimestampNanoseconds, "period");
    }

    public static PriceZone FromCluster(PriceCluster cluster) =>
        Create(cluster.Lower, cluster.Upper, cluster.CreatedAtNanoseconds, "cluster");

    private static PriceZone Create(
        decimal lower,
        decimal upper,
        long timestamp,
        string source) => new(
            PriceObjectIdentity.Create("zone", timestamp, source, lower, upper),
            lower,
            upper,
            timestamp);
}

public enum PriceClusterCenterMethod : byte
{
    Mean,
    Median,
    WeightedMean,
    Mode
}

public sealed record WeightedPricePoint(PricePoint Point, decimal Weight = 1);

public sealed record PriceClusterOptions(
    decimal Tolerance,
    int MinimumPoints,
    decimal MaximumWidth,
    PriceClusterCenterMethod CenterMethod = PriceClusterCenterMethod.Median,
    long? MaximumAgeNanoseconds = null);

public sealed record PriceCluster(
    decimal Center,
    decimal Lower,
    decimal Upper,
    long CreatedAtNanoseconds,
    IReadOnlyList<WeightedPricePoint> Points);

public interface IPriceClusteringMethod
{
    IReadOnlyList<PriceCluster> Cluster(
        IEnumerable<WeightedPricePoint> points,
        long currentTimestampNanoseconds,
        PriceClusterOptions options);
}

public sealed class TolerancePriceClustering : IPriceClusteringMethod
{
    public IReadOnlyList<PriceCluster> Cluster(
        IEnumerable<WeightedPricePoint> points,
        long currentTimestampNanoseconds,
        PriceClusterOptions options)
    {
        ArgumentNullException.ThrowIfNull(points);
        Validate(options);
        WeightedPricePoint[] eligible = points
            .Where(item => item.Point.TimestampNanoseconds <= currentTimestampNanoseconds)
            .Where(item => !options.MaximumAgeNanoseconds.HasValue ||
                currentTimestampNanoseconds - item.Point.TimestampNanoseconds <=
                    options.MaximumAgeNanoseconds.Value)
            .OrderBy(item => item.Point.Price)
            .ThenBy(item => item.Point.TimestampNanoseconds)
            .ToArray();
        var result = new List<PriceCluster>();
        var current = new List<WeightedPricePoint>();
        foreach (WeightedPricePoint point in eligible)
        {
            if (point.Weight <= 0)
            {
                throw new ArgumentException("Cluster weights must be positive.", nameof(points));
            }

            if (current.Count == 0 || CanAdd(current, point, options))
            {
                current.Add(point);
                continue;
            }

            AddIfComplete(result, current, options);
            current = [point];
        }

        AddIfComplete(result, current, options);
        return result;
    }

    private static bool CanAdd(
        IReadOnlyList<WeightedPricePoint> current,
        WeightedPricePoint candidate,
        PriceClusterOptions options)
    {
        decimal center = Center(current, options.CenterMethod);
        decimal lower = Math.Min(current[0].Point.Price, candidate.Point.Price);
        decimal upper = Math.Max(current[^1].Point.Price, candidate.Point.Price);
        return Math.Abs(candidate.Point.Price - center) <= options.Tolerance &&
            upper - lower <= options.MaximumWidth;
    }

    private static void AddIfComplete(
        ICollection<PriceCluster> result,
        IReadOnlyList<WeightedPricePoint> points,
        PriceClusterOptions options)
    {
        if (points.Count < options.MinimumPoints)
        {
            return;
        }

        result.Add(new PriceCluster(
            Center(points, options.CenterMethod),
            points.Min(item => item.Point.Price),
            points.Max(item => item.Point.Price),
            points.Max(item => item.Point.TimestampNanoseconds),
            points.ToArray()));
    }

    private static decimal Center(
        IReadOnlyList<WeightedPricePoint> points,
        PriceClusterCenterMethod method) => method switch
    {
        PriceClusterCenterMethod.Mean => points.Average(item => item.Point.Price),
        PriceClusterCenterMethod.Median => MathematicalOperators.Median(
            points.Select(item => item.Point.Price)),
        PriceClusterCenterMethod.WeightedMean =>
            points.Sum(item => item.Point.Price * item.Weight) /
            points.Sum(item => item.Weight),
        PriceClusterCenterMethod.Mode => points
            .GroupBy(item => item.Point.Price)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .First().Key,
        _ => throw new ArgumentOutOfRangeException(nameof(method))
    };

    private static void Validate(PriceClusterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.Tolerance);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MinimumPoints);
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaximumWidth);
        if (options.MaximumAgeNanoseconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options.MaximumAgeNanoseconds));
        }
    }
}

public sealed record LevelInteractionSummary(
    int TouchCount,
    int CrossCount,
    int RejectionCount,
    long? LastTouchTimestampNanoseconds,
    decimal? ReactionMagnitude);

public sealed record LevelMetrics(
    decimal Price,
    long AgeNanoseconds,
    decimal Distance,
    decimal SignedDistance,
    int? TouchCount,
    int? CrossCount,
    int? RejectionCount,
    long? TimeSinceTouchNanoseconds,
    decimal? ReactionMagnitude);

public sealed record ZoneMetrics(
    decimal Upper,
    decimal Lower,
    decimal Width,
    decimal Midpoint,
    decimal? Position,
    decimal Distance,
    int? TouchCount);

public static class LevelZoneAnalysis
{
    public static LevelMetrics Describe(
        PriceLevel level,
        decimal currentPrice,
        long currentTimestampNanoseconds,
        LevelInteractionSummary? interactions = null)
    {
        ArgumentNullException.ThrowIfNull(level);
        if (currentTimestampNanoseconds < level.CreatedAtNanoseconds)
        {
            throw new ArgumentOutOfRangeException(nameof(currentTimestampNanoseconds));
        }

        if (interactions is not null &&
            (interactions.TouchCount < 0 ||
             interactions.CrossCount < 0 ||
             interactions.RejectionCount < 0 ||
             interactions.LastTouchTimestampNanoseconds > currentTimestampNanoseconds))
        {
            throw new ArgumentException("Level interaction summary is inconsistent.", nameof(interactions));
        }

        decimal signedDistance = currentPrice - level.Price;
        return new LevelMetrics(
            level.Price,
            currentTimestampNanoseconds - level.CreatedAtNanoseconds,
            Math.Abs(signedDistance),
            signedDistance,
            interactions?.TouchCount,
            interactions?.CrossCount,
            interactions?.RejectionCount,
            interactions?.LastTouchTimestampNanoseconds is long lastTouch
                ? currentTimestampNanoseconds - lastTouch
                : null,
            interactions?.ReactionMagnitude);
    }

    public static ZoneMetrics Describe(
        PriceZone zone,
        decimal currentPrice,
        int? touchCount = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!zone.IsValid)
        {
            throw new ArgumentException("The price zone is invalid.", nameof(zone));
        }


        if (touchCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(touchCount));
        }

        decimal width = zone.Upper - zone.Lower;
        decimal distance = currentPrice < zone.Lower
            ? zone.Lower - currentPrice
            : currentPrice > zone.Upper
                ? currentPrice - zone.Upper
                : 0;
        return new ZoneMetrics(
            zone.Upper,
            zone.Lower,
            width,
            (zone.Upper + zone.Lower) / 2,
            width == 0 ? null : (currentPrice - zone.Lower) / width,
            distance,
            touchCount);
    }
}

internal static class PriceObjectIdentity
{
    internal static Guid Create(
        string kind,
        long timestamp,
        string source,
        params decimal[] prices)
    {
        string input = string.Join(
            "|",
            kind,
            timestamp.ToString(CultureInfo.InvariantCulture),
            source,
            string.Join(",", prices.Select(price =>
                price.ToString(CultureInfo.InvariantCulture))));
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return new Guid(hash.AsSpan(0, 16));
    }
}
