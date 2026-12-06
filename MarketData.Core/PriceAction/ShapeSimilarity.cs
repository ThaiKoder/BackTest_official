namespace MarketData.Core.PriceAction;

public static class ShapeSimilarity
{
    public static IReadOnlyList<decimal> NormalizePrices(IEnumerable<decimal> prices) =>
        MathematicalOperators.Normalize(prices);

    public static IReadOnlyList<GeometryPoint> NormalizeTime(
        IEnumerable<GeometryPoint> points)
    {
        GeometryPoint[] ordered = LineGeometry.RequirePoints(points, 2)
            .OrderBy(point => point.X)
            .ToArray();
        decimal start = ordered[0].X;
        decimal duration = ordered[^1].X - start;
        bool hasDuplicate = ordered
            .Zip(ordered.Skip(1), (left, right) => right.X <= left.X)
            .Any(value => value);
        if (duration == 0 || hasDuplicate)
        {
            throw new ArgumentException(
                "Time normalization requires strictly increasing distinct X values.",
                nameof(points));
        }

        return ordered
            .Select(point => new GeometryPoint((point.X - start) / duration, point.Y))
            .ToArray();
    }

    public static IReadOnlyList<GeometryPoint> Resample(
        IEnumerable<GeometryPoint> points,
        int sampleCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleCount, 2);
        GeometryPoint[] normalized = NormalizeTime(points).ToArray();
        var result = new GeometryPoint[sampleCount];
        int sourceIndex = 0;
        for (int index = 0; index < sampleCount; index++)
        {
            decimal x = index / (decimal)(sampleCount - 1);
            while (sourceIndex < normalized.Length - 2 &&
                normalized[sourceIndex + 1].X < x)
            {
                sourceIndex++;
            }

            GeometryPoint left = normalized[sourceIndex];
            GeometryPoint right = normalized[Math.Min(sourceIndex + 1, normalized.Length - 1)];
            decimal width = right.X - left.X;
            decimal ratio = width == 0 ? 0 : (x - left.X) / width;
            result[index] = new GeometryPoint(x, left.Y + ((right.Y - left.Y) * ratio));
        }

        return result;
    }

    public static decimal NormalizedEuclideanDistance(
        IEnumerable<decimal> first,
        IEnumerable<decimal> second)
    {
        decimal[] left = first.ToArray();
        decimal[] right = second.ToArray();
        if (left.Length == 0 || left.Length != right.Length)
        {
            throw new ArgumentException("Shape sequences must have the same non-zero length.");
        }

        decimal sum = left.Zip(right, (a, b) => (a - b) * (a - b)).Sum();
        return (decimal)Math.Sqrt((double)(sum / left.Length));
    }

    public static decimal SequenceSimilarity(
        IEnumerable<GeometryPoint> first,
        IEnumerable<GeometryPoint> second,
        int sampleCount = 32)
    {
        decimal[] left = NormalizePrices(Resample(first, sampleCount).Select(point => point.Y)).ToArray();
        decimal[] right = NormalizePrices(Resample(second, sampleCount).Select(point => point.Y)).ToArray();
        return Math.Clamp(1 - NormalizedEuclideanDistance(left, right), 0, 1);
    }

    public static decimal TemporalSymmetry(
        IEnumerable<GeometryPoint> points,
        int sampleCount = 33)
    {
        decimal[] values = NormalizePrices(
            Resample(points, sampleCount).Select(point => point.Y)).ToArray();
        return MirrorSimilarity(values, reflectVertically: false);
    }

    public static decimal VerticalSymmetry(
        IEnumerable<GeometryPoint> points,
        int sampleCount = 33)
    {
        decimal[] values = NormalizePrices(
            Resample(points, sampleCount).Select(point => point.Y)).ToArray();
        return MirrorSimilarity(values, reflectVertically: true);
    }

    private static decimal MirrorSimilarity(
        IReadOnlyList<decimal> values,
        bool reflectVertically)
    {
        decimal axis = (values.Min() + values.Max()) / 2;
        decimal sum = 0;
        for (int index = 0; index < values.Count; index++)
        {
            decimal mirror = values[values.Count - 1 - index];
            decimal expected = reflectVertically ? (2 * axis) - mirror : mirror;
            decimal difference = values[index] - expected;
            sum += difference * difference;
        }

        decimal distance = (decimal)Math.Sqrt((double)(sum / values.Count));
        return Math.Clamp(1 - distance, 0, 1);
    }
}
