namespace MarketData.Core.PriceAction;

public static class GeometryOutputKeys
{
    public const string Line = "geometry.line";
    public const string Curve = "geometry.curve";
    public const string Projected = "geometry.projected";
    public const string VerticalDistance = "geometry.vertical_distance";
    public const string Slope = "geometry.slope";
    public const string FitError = "geometry.fit_error";
}

public sealed class LineGeneratorIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "geometry.line_from_points",
        "Line from points",
        "Creates a timestamp-normalized line through two price points.",
        IndicatorCategory.Geometry,
        new Version(1, 0),
        [
            new("first", IndicatorValueType.Point),
            new("second", IndicatorValueType.Point)
        ],
        [new(GeometryOutputKeys.Line, IndicatorValueType.Line)],
        [],
        0);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PricePoint first = update.Inputs["first"].Require<PricePoint>(IndicatorValueType.Point);
        PricePoint second = update.Inputs["second"].Require<PricePoint>(IndicatorValueType.Point);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [GeometryOutputKeys.Line] = new(
                    IndicatorValueType.Line, LineGeometry.Through(first, second))
            });
    }

    public void Reset()
    {
    }
}

public sealed class LineMetricsIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "geometry.line_metrics",
        "Line metrics",
        "Projects a price line and measures signed vertical distance.",
        IndicatorCategory.Geometry,
        new Version(1, 0),
        [
            new("line", IndicatorValueType.Line),
            new("point", IndicatorValueType.Point)
        ],
        [
            new(GeometryOutputKeys.Projected, IndicatorValueType.Number),
            new(GeometryOutputKeys.VerticalDistance, IndicatorValueType.Number),
            new(GeometryOutputKeys.Slope, IndicatorValueType.Number)
        ],
        [],
        0);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        PriceLine line = update.Inputs["line"].Require<PriceLine>(IndicatorValueType.Line);
        PricePoint point = update.Inputs["point"].Require<PricePoint>(IndicatorValueType.Point);
        decimal projected = line.Evaluate(point.TimestampNanoseconds);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [GeometryOutputKeys.Projected] = Number(projected),
                [GeometryOutputKeys.VerticalDistance] = Number(point.Price - projected),
                [GeometryOutputKeys.Slope] = Number(line.Slope)
            });
    }

    public void Reset()
    {
    }

    private static IndicatorValue Number(decimal value) =>
        new(IndicatorValueType.Number, value);
}

public sealed class LinearRegressionIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "geometry.linear_regression",
        "Linear regression",
        "Fits a timestamp-normalized line on a numeric series.",
        IndicatorCategory.Geometry,
        new Version(1, 0),
        [new("series", IndicatorValueType.Series)],
        [
            new(GeometryOutputKeys.Line, IndicatorValueType.Line),
            new(GeometryOutputKeys.FitError, IndicatorValueType.Number)
        ],
        [],
        2);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        LineFit fit = LineGeometry.LinearRegression(ReadNumericSeries(
            update.Inputs["series"]));
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [GeometryOutputKeys.Line] = new(IndicatorValueType.Line, fit.Line),
                [GeometryOutputKeys.FitError] = new(
                    IndicatorValueType.Number, fit.RootMeanSquareError)
            });
    }

    public void Reset()
    {
    }

    internal static PricePoint[] ReadNumericSeries(IndicatorValue value)
    {
        TimeSeries series = value.Require<TimeSeries>(IndicatorValueType.Series);
        if (series.ValueType != IndicatorValueType.Number ||
            series.TimestampsNanoseconds.Count != series.Values.Count)
        {
            throw new ArgumentException("Regression requires a consistent numeric series.");
        }

        return series.TimestampsNanoseconds
            .Zip(series.Values, (timestamp, item) => new PricePoint(
                timestamp,
                item is decimal number
                    ? number
                    : throw new ArgumentException("Regression values must be decimal numbers.")))
            .ToArray();
    }
}

public sealed class QuadraticCurveIndicator : IPriceActionIndicator
{
    public IndicatorDescriptor Descriptor { get; } = new(
        "geometry.quadratic_regression",
        "Quadratic regression",
        "Fits a quadratic curve on a numeric timestamped series.",
        IndicatorCategory.Geometry,
        new Version(1, 0),
        [new("series", IndicatorValueType.Series)],
        [
            new(GeometryOutputKeys.Curve, IndicatorValueType.Curve),
            new(GeometryOutputKeys.FitError, IndicatorValueType.Number)
        ],
        [],
        3);

    public void Initialize(IndicatorInitializationContext context) => Reset();

    public IReadOnlyList<IndicatorResult> CalculateHistory(
        IReadOnlyList<IndicatorUpdateContext> history) =>
        IndicatorHistory.Calculate(this, history, resetBeforeCalculation: false);

    public IndicatorResult Update(IndicatorUpdateContext update)
    {
        GeometryPoint[] points = LinearRegressionIndicator
            .ReadNumericSeries(update.Inputs["series"])
            .Select(point => new GeometryPoint(point.TimestampNanoseconds, point.Price))
            .ToArray();
        QuadraticFit fit = CurveGeometry.QuadraticRegression(points);
        return new IndicatorResult(
            update.TimestampNanoseconds,
            new Dictionary<string, IndicatorValue>
            {
                [GeometryOutputKeys.Curve] = new(IndicatorValueType.Curve, fit.Curve),
                [GeometryOutputKeys.FitError] = new(
                    IndicatorValueType.Number, fit.RootMeanSquareError)
            });
    }

    public void Reset()
    {
    }
}
