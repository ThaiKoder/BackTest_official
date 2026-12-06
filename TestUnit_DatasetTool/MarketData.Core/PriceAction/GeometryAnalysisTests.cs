using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class GeometryAnalysisTests
{
    private const long Second = 1_000_000_000;

    [Fact]
    public void LineThrough_PricePoints_Normalizes_Large_Absolute_Timestamps()
    {
        const long start = 1_800_000_000_000_000_000;
        PriceLine line = LineGeometry.Through(
            new PricePoint(start, 100),
            new PricePoint(start + Second, 102));

        Assert.Equal(2, line.Slope);
        Assert.Equal(start, line.OriginX);
        Assert.Equal(Second, line.XScale);
        Assert.Equal(101, line.Evaluate(start + (Second / 2)));
    }

    [Fact]
    public void LinearRegression_Returns_Slope_Error_Contacts_And_Violations()
    {
        GeometryPoint[] points =
        [new(0, 1), new(1, 3), new(2, 5), new(3, 7.2m)];

        LineFit fit = LineGeometry.LinearRegression(points.Take(3));

        Assert.Equal(2, fit.Line.Slope);
        Assert.Equal(0, fit.RootMeanSquareError);
        Assert.Equal(3, LineGeometry.ContactCount(fit.Line, points, 0.1m));
        Assert.Equal(1, LineGeometry.ViolationCount(fit.Line, points, 0.1m));
        Assert.Equal(0.2m, LineGeometry.VerticalDistance(fit.Line, points[^1]));
    }

    [Fact]
    public void LineRelations_Detect_Parallelism_Convergence_And_Intersection()
    {
        PriceLine rising = LineGeometry.Through(new GeometryPoint(0, 0), new GeometryPoint(10, 10));
        PriceLine falling = LineGeometry.Through(new GeometryPoint(0, 10), new GeometryPoint(10, 0));
        PriceLine parallel = LineGeometry.Through(new GeometryPoint(0, 2), new GeometryPoint(10, 12));

        LineRelationMetrics convergence = LineRelations.Describe(
            rising, falling, 0, 5, slopeTolerance: 0.01m);
        LineRelationMetrics parallelism = LineRelations.Describe(
            rising, parallel, 0, 10, slopeTolerance: 0.01m);

        Assert.False(convergence.IsParallel);
        Assert.Equal(10, convergence.Convergence);
        Assert.Equal(0, convergence.Divergence);
        Assert.Equal(new GeometryPoint(5, 5), convergence.Intersection);
        Assert.True(parallelism.IsParallel);
        Assert.Null(parallelism.Intersection);
        Assert.Equal(2, LineRelations.LineDistance(rising, parallel, 7));
    }

    [Fact]
    public void Channel_Requires_Upper_Bound_To_Remain_Above_Lower_Bound()
    {
        PriceLine upper = LineGeometry.Through(new GeometryPoint(0, 10), new GeometryPoint(10, 5));
        PriceLine lower = LineGeometry.Through(new GeometryPoint(0, 0), new GeometryPoint(10, 6));

        Assert.False(LineRelations.BoundsRemainOrdered(upper, lower, 0, 10));
        Assert.Equal(10, LineRelations.ChannelWidth(upper, lower, 0));
        Assert.Throws<InvalidOperationException>(
            () => LineRelations.ChannelWidth(upper, lower, 10));
    }

    [Fact]
    public void QuadraticRegression_Reports_Curvature_Vertex_And_Fit_Error()
    {
        GeometryPoint[] points =
        [new(0, 1), new(1, 0), new(2, 1), new(3, 4)];

        QuadraticFit fit = CurveGeometry.QuadraticRegression(points);

        Assert.True(CurveGeometry.IsConvex(fit.Curve));
        Assert.False(CurveGeometry.IsConcave(fit.Curve));
        Assert.InRange(CurveGeometry.VertexX(fit.Curve)!.Value,
            0.999999999999999m, 1.000000000000001m);
        Assert.InRange(fit.RootMeanSquareError, 0, 0.0000001m);
        Assert.InRange(CurveGeometry.Evaluate(fit.Curve, 2),
            0.999999999999999m, 1.000000000000001m);
    }

    [Fact]
    public void ShapeSimilarity_Normalizes_Time_Price_And_Sampling()
    {
        GeometryPoint[] first =
        [new(0, 10), new(1, 20), new(2, 10)];
        GeometryPoint[] scaled =
        [new(100, 100), new(150, 200), new(200, 100)];
        GeometryPoint[] different =
        [new(0, 10), new(1, 15), new(2, 20)];

        Assert.Equal(1, ShapeSimilarity.SequenceSimilarity(first, scaled));
        Assert.True(ShapeSimilarity.SequenceSimilarity(first, different) < 1);
        Assert.Equal(1, ShapeSimilarity.TemporalSymmetry(first));
        Assert.Equal(5, ShapeSimilarity.Resample(first, 5).Count);
    }

    [Fact]
    public void VerticalSymmetry_Reflects_Prices_Around_Their_Midline()
    {
        GeometryPoint[] diagonal =
        [new(0, 0), new(1, 0.5m), new(2, 1)];

        Assert.Equal(1, ShapeSimilarity.VerticalSymmetry(diagonal));
        Assert.True(ShapeSimilarity.TemporalSymmetry(diagonal) < 1);
    }

    [Fact]
    public void GeometryIndicators_Publish_Lines_Projections_And_Curves()
    {
        var lineGenerator = new LineGeneratorIndicator();
        lineGenerator.Initialize(Initialization());
        IndicatorResult lineResult = lineGenerator.Update(Update(
            2 * Second,
            new Dictionary<string, IndicatorValue>
            {
                ["first"] = new(IndicatorValueType.Point, new PricePoint(0, 100)),
                ["second"] = new(IndicatorValueType.Point, new PricePoint(Second, 102))
            }));
        PriceLine line = lineResult.Outputs[GeometryOutputKeys.Line]
            .Require<PriceLine>(IndicatorValueType.Line);
        var metrics = new LineMetricsIndicator();
        metrics.Initialize(Initialization());
        IndicatorResult projected = metrics.Update(Update(
            2 * Second,
            new Dictionary<string, IndicatorValue>
            {
                ["line"] = new(IndicatorValueType.Line, line),
                ["point"] = new(IndicatorValueType.Point, new PricePoint(2 * Second, 105))
            }));

        Assert.Equal(104m, projected.Outputs[GeometryOutputKeys.Projected]
            .Require<decimal>(IndicatorValueType.Number));
        Assert.Equal(1m, projected.Outputs[GeometryOutputKeys.VerticalDistance]
            .Require<decimal>(IndicatorValueType.Number));

        var curveIndicator = new QuadraticCurveIndicator();
        curveIndicator.Initialize(Initialization());
        IndicatorResult curveResult = curveIndicator.Update(Update(
            3,
            new Dictionary<string, IndicatorValue>
            {
                ["series"] = new(
                    IndicatorValueType.Series,
                    new TimeSeries(
                        IndicatorValueType.Number,
                        [0, 1, 2, 3],
                        [1m, 0m, 1m, 4m]))
            }));
        Assert.True(curveResult.Outputs[GeometryOutputKeys.Curve].IsValid);
        Assert.InRange(curveResult.Outputs[GeometryOutputKeys.FitError]
            .Require<decimal>(IndicatorValueType.Number), 0, 0.0000001m);

        var regression = new LinearRegressionIndicator();
        regression.Initialize(Initialization());
        IndicatorResult regressionResult = regression.Update(Update(
            3 * Second,
            new Dictionary<string, IndicatorValue>
            {
                ["series"] = new(
                    IndicatorValueType.Series,
                    new TimeSeries(
                        IndicatorValueType.Number,
                        [0, Second, 2 * Second],
                        [100m, 102m, 104m]))
            }));
        PriceLine fittedLine = regressionResult.Outputs[GeometryOutputKeys.Line]
            .Require<PriceLine>(IndicatorValueType.Line);
        Assert.Equal(106, fittedLine.Evaluate(3 * Second));
        Assert.Equal(0m, regressionResult.Outputs[GeometryOutputKeys.FitError]
            .Require<decimal>(IndicatorValueType.Number));
    }

    [Fact]
    public void Default_Catalog_Registers_Geometry_Components()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<LineGeneratorIndicator>(registry.Create("geometry.line_from_points"));
        Assert.IsType<LineMetricsIndicator>(registry.Create("geometry.line_metrics"));
        Assert.IsType<LinearRegressionIndicator>(registry.Create("geometry.linear_regression"));
        Assert.IsType<QuadraticCurveIndicator>(registry.Create("geometry.quadratic_regression"));
    }

    private static IndicatorInitializationContext Initialization() => new(
        "NQZ26",
        0.25m,
        TimeSpan.FromMinutes(1),
        new Dictionary<string, object?>());

    private static IndicatorUpdateContext Update(
        long timestamp,
        IReadOnlyDictionary<string, IndicatorValue> inputs) => new(
            timestamp,
            timestamp,
            null,
            inputs);
}
