namespace MarketData.Core.PriceAction;

public readonly record struct GeometryPoint(decimal X, decimal Y);

public sealed record LineFit(
    PriceLine Line,
    decimal RootMeanSquareError,
    int PointCount);

public sealed record QuadraticFit(
    PriceCurve Curve,
    decimal RootMeanSquareError,
    int PointCount);

public sealed record LineRelationMetrics(
    bool IsParallel,
    decimal SlopeDifference,
    decimal DistanceAtStart,
    decimal DistanceAtEnd,
    decimal Convergence,
    decimal Divergence,
    GeometryPoint? Intersection);

public static class LineGeometry
{
    public static PriceLine Through(GeometryPoint first, GeometryPoint second)
    {
        decimal deltaX = second.X - first.X;
        if (deltaX == 0)
        {
            throw new ArgumentException("A non-vertical price line requires two distinct X values.");
        }

        decimal slope = (second.Y - first.Y) / deltaX;
        return new PriceLine(slope, first.Y, first.X, 1);
    }

    public static PriceLine Through(PricePoint first, PricePoint second)
    {
        long delta = second.TimestampNanoseconds - first.TimestampNanoseconds;
        if (delta == 0)
        {
            throw new ArgumentException("Price points must have distinct timestamps.");
        }

        decimal scale = MarketDataFormat.NanosecondsPerSecond;
        decimal slope = (second.Price - first.Price) / (delta / scale);
        return new PriceLine(slope, first.Price, first.TimestampNanoseconds, scale);
    }

    public static LineFit LinearRegression(IEnumerable<GeometryPoint> points)
    {
        GeometryPoint[] values = RequirePoints(points, 2);
        decimal meanX = values.Average(point => point.X);
        decimal meanY = values.Average(point => point.Y);
        decimal variance = values.Sum(point => (point.X - meanX) * (point.X - meanX));
        if (variance == 0)
        {
            throw new ArgumentException("Linear regression requires distinct X values.", nameof(points));
        }

        decimal covariance = values.Sum(point =>
            (point.X - meanX) * (point.Y - meanY));
        var line = new PriceLine(covariance / variance, meanY, meanX, 1);
        return new LineFit(line, RootMeanSquareError(line, values), values.Length);
    }

    public static LineFit LinearRegression(IEnumerable<PricePoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        PricePoint[] values = points.OrderBy(point => point.TimestampNanoseconds).ToArray();
        if (values.Length < 2)
        {
            throw new ArgumentException("At least two price points are required.", nameof(points));
        }

        long origin = values[0].TimestampNanoseconds;
        decimal scale = MarketDataFormat.NanosecondsPerSecond;
        GeometryPoint[] normalized = values
            .Select(point => new GeometryPoint(
                (point.TimestampNanoseconds - origin) / scale,
                point.Price))
            .ToArray();
        LineFit fit = LinearRegression(normalized);
        var line = new PriceLine(
            fit.Line.Slope,
            fit.Line.Intercept,
            origin + (fit.Line.OriginX * scale),
            scale);
        return new LineFit(line, fit.RootMeanSquareError, fit.PointCount);
    }

    public static decimal Project(PriceLine line, decimal x) => line.Evaluate(x);

    public static decimal VerticalDistance(PriceLine line, GeometryPoint point) =>
        point.Y - line.Evaluate(point.X);

    public static decimal RootMeanSquareError(
        PriceLine line,
        IEnumerable<GeometryPoint> points)
    {
        GeometryPoint[] values = RequirePoints(points, 1);
        decimal meanSquare = values.Average(point =>
        {
            decimal error = VerticalDistance(line, point);
            return error * error;
        });
        return (decimal)Math.Sqrt((double)meanSquare);
    }

    public static int ContactCount(
        PriceLine line,
        IEnumerable<GeometryPoint> points,
        decimal tolerance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        return points.Count(point => Math.Abs(VerticalDistance(line, point)) <= tolerance);
    }

    public static int ViolationCount(
        PriceLine line,
        IEnumerable<GeometryPoint> points,
        decimal tolerance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tolerance);
        return points.Count(point => Math.Abs(VerticalDistance(line, point)) > tolerance);
    }

    internal static GeometryPoint[] RequirePoints(
        IEnumerable<GeometryPoint> points,
        int minimum)
    {
        ArgumentNullException.ThrowIfNull(points);
        GeometryPoint[] values = points.ToArray();
        return values.Length < minimum
            ? throw new ArgumentException($"At least {minimum} points are required.", nameof(points))
            : values;
    }
}

public static class LineRelations
{
    public static LineRelationMetrics Describe(
        PriceLine first,
        PriceLine second,
        decimal startX,
        decimal endX,
        decimal slopeTolerance)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slopeTolerance);
        if (endX < startX)
        {
            throw new ArgumentException("Line relation end must not precede start.", nameof(endX));
        }

        decimal firstSlope = ActualSlope(first);
        decimal secondSlope = ActualSlope(second);
        decimal slopeDifference = Math.Abs(firstSlope - secondSlope);
        decimal startDistance = Math.Abs(first.Evaluate(startX) - second.Evaluate(startX));
        decimal endDistance = Math.Abs(first.Evaluate(endX) - second.Evaluate(endX));
        return new LineRelationMetrics(
            slopeDifference <= slopeTolerance,
            slopeDifference,
            startDistance,
            endDistance,
            Math.Max(0, startDistance - endDistance),
            Math.Max(0, endDistance - startDistance),
            Intersection(first, second));
    }

    public static GeometryPoint? Intersection(PriceLine first, PriceLine second)
    {
        decimal firstSlope = ActualSlope(first);
        decimal secondSlope = ActualSlope(second);
        if (firstSlope == secondSlope)
        {
            return null;
        }

        decimal firstIntercept = first.Intercept - (firstSlope * first.OriginX);
        decimal secondIntercept = second.Intercept - (secondSlope * second.OriginX);
        decimal x = (secondIntercept - firstIntercept) / (firstSlope - secondSlope);
        return new GeometryPoint(x, first.Evaluate(x));
    }

    public static decimal LineDistance(PriceLine first, PriceLine second, decimal x) =>
        Math.Abs(first.Evaluate(x) - second.Evaluate(x));

    public static decimal ChannelWidth(
        PriceLine upper,
        PriceLine lower,
        decimal x)
    {
        decimal width = upper.Evaluate(x) - lower.Evaluate(x);
        return width >= 0
            ? width
            : throw new InvalidOperationException("The upper channel line is below the lower line.");
    }

    public static bool BoundsRemainOrdered(
        PriceLine upper,
        PriceLine lower,
        decimal startX,
        decimal endX) =>
        upper.Evaluate(startX) >= lower.Evaluate(startX) &&
        upper.Evaluate(endX) >= lower.Evaluate(endX);

    private static decimal ActualSlope(PriceLine line)
    {
        if (line.XScale == 0)
        {
            throw new InvalidOperationException("A line X scale cannot be zero.");
        }

        return line.Slope / line.XScale;
    }
}

public static class CurveGeometry
{
    public static QuadraticFit QuadraticRegression(IEnumerable<GeometryPoint> points)
    {
        GeometryPoint[] values = LineGeometry.RequirePoints(points, 3);
        decimal domainStart = values.Min(point => point.X);
        decimal domainEnd = values.Max(point => point.X);
        if (domainEnd == domainStart)
        {
            throw new ArgumentException("Quadratic regression requires distinct X values.", nameof(points));
        }

        GeometryPoint[] normalized = values
            .Select(point => new GeometryPoint(
                (point.X - domainStart) / (domainEnd - domainStart),
                point.Y))
            .ToArray();
        decimal s0 = normalized.Length;
        decimal s1 = normalized.Sum(point => point.X);
        decimal s2 = normalized.Sum(point => point.X * point.X);
        decimal s3 = normalized.Sum(point => point.X * point.X * point.X);
        decimal s4 = normalized.Sum(point => point.X * point.X * point.X * point.X);
        decimal t0 = normalized.Sum(point => point.Y);
        decimal t1 = normalized.Sum(point => point.X * point.Y);
        decimal t2 = normalized.Sum(point => point.X * point.X * point.Y);
        decimal[] coefficients = Solve3x3(
        [
            [s4, s3, s2, t2],
            [s3, s2, s1, t1],
            [s2, s1, s0, t0]
        ]);
        var curve = new PriceCurve(coefficients, domainStart, domainEnd);
        return new QuadraticFit(curve, RootMeanSquareError(curve, values), values.Length);
    }

    public static decimal Evaluate(PriceCurve curve, decimal x)
    {
        ValidateCurve(curve);

        decimal normalized = (x - curve.DomainStart) / (curve.DomainEnd - curve.DomainStart);
        return (curve.Coefficients[0] * normalized * normalized) +
            (curve.Coefficients[1] * normalized) + curve.Coefficients[2];
    }

    public static decimal Curvature(PriceCurve curve)
    {
        ValidateCurve(curve);
        return 2 * curve.Coefficients[0];
    }

    public static bool IsConvex(PriceCurve curve, decimal tolerance = 0) =>
        Curvature(curve) > Math.Abs(tolerance);

    public static bool IsConcave(PriceCurve curve, decimal tolerance = 0) =>
        Curvature(curve) < -Math.Abs(tolerance);

    public static decimal? VertexX(PriceCurve curve)
    {
        ValidateCurve(curve);
        decimal a = curve.Coefficients[0];
        if (a == 0)
        {
            return null;
        }

        decimal normalized = -curve.Coefficients[1] / (2 * a);
        return curve.DomainStart + (normalized * (curve.DomainEnd - curve.DomainStart));
    }

    public static decimal RootMeanSquareError(
        PriceCurve curve,
        IEnumerable<GeometryPoint> points)
    {
        GeometryPoint[] values = LineGeometry.RequirePoints(points, 1);
        decimal meanSquare = values.Average(point =>
        {
            decimal error = point.Y - Evaluate(curve, point.X);
            return error * error;
        });
        return (decimal)Math.Sqrt((double)meanSquare);
    }

    private static decimal[] Solve3x3(decimal[][] matrix)
    {
        for (int pivot = 0; pivot < 3; pivot++)
        {
            int best = Enumerable.Range(pivot, 3 - pivot)
                .OrderByDescending(row => Math.Abs(matrix[row][pivot]))
                .First();
            if (matrix[best][pivot] == 0)
            {
                throw new ArgumentException("Quadratic regression matrix is singular.");
            }

            (matrix[pivot], matrix[best]) = (matrix[best], matrix[pivot]);
            decimal divisor = matrix[pivot][pivot];
            for (int column = pivot; column < 4; column++)
            {
                matrix[pivot][column] /= divisor;
            }

            for (int row = 0; row < 3; row++)
            {
                if (row == pivot)
                {
                    continue;
                }

                decimal factor = matrix[row][pivot];
                for (int column = pivot; column < 4; column++)
                {
                    matrix[row][column] -= factor * matrix[pivot][column];
                }
            }
        }

        return [matrix[0][3], matrix[1][3], matrix[2][3]];
    }

    private static void ValidateCurve(PriceCurve curve)
    {
        ArgumentNullException.ThrowIfNull(curve);
        if (curve.Coefficients.Count != 3 || curve.DomainEnd == curve.DomainStart)
        {
            throw new ArgumentException(
                "A quadratic curve requires three coefficients and a non-zero domain.",
                nameof(curve));
        }
    }
}
