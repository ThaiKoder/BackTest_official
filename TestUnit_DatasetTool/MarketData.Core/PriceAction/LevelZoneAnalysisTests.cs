using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class LevelZoneAnalysisTests
{
    [Fact]
    public void LevelFactory_Creates_Deterministic_Levels_From_Supported_Sources()
    {
        var pivot = new PricePivot(
            Guid.NewGuid(),
            new PricePoint(10, 100),
            PriceDirection.Up,
            ConfirmationState.Confirmed,
            11);
        var period = new OhlcPeriod(20, 30, 95, 110, 90, 105, 1, 1, true);

        PriceLevel first = PriceLevelFactory.FromPivot(pivot);
        PriceLevel repeated = PriceLevelFactory.FromPivot(pivot);

        Assert.Equal(first, repeated);
        Assert.Equal(100, first.Price);
        Assert.Equal(110, PriceLevelFactory.FromPeriod(
            period, PeriodPriceSelector.High).Price);
        Assert.Equal(100, PriceLevelFactory.NearestInterval(102, 5, 10).Price);
        Assert.Equal(105, PriceLevelFactory.NearestInterval(103, 5, 10).Price);
    }

    [Fact]
    public void ZoneFactory_Creates_Zones_From_Prices_Movements_Candles_And_Periods()
    {
        PriceZone between = PriceZoneFactory.Between(110, 100, 1);
        PriceZone around = PriceZoneFactory.Around(100, 10, 1);
        PriceZone movement = PriceZoneFactory.FromMovement(new PriceSegment(
            new PricePoint(1, 90), new PricePoint(2, 120)));
        PriceZone body = PriceZoneFactory.FromCandle(
            new PriceActionCandle(3, 100, 120, 80, 110, 1), bodyOnly: true);
        PriceZone period = PriceZoneFactory.FromPeriod(
            new OhlcPeriod(4, 5, 100, 130, 70, 110, 1, 1, true));

        Assert.Equal((100m, 110m), (between.Lower, between.Upper));
        Assert.Equal((95m, 105m), (around.Lower, around.Upper));
        Assert.Equal((90m, 120m), (movement.Lower, movement.Upper));
        Assert.Equal((100m, 110m), (body.Lower, body.Upper));
        Assert.Equal((70m, 130m), (period.Lower, period.Upper));
    }

    [Fact]
    public void Clustering_Respects_Tolerance_And_Maximum_Width_Without_Chaining()
    {
        var clustering = new TolerancePriceClustering();
        WeightedPricePoint[] points =
        [
            Point(1, 100),
            Point(2, 100.9m),
            Point(3, 101.8m),
            Point(4, 110),
            Point(5, 110.2m)
        ];

        IReadOnlyList<PriceCluster> clusters = clustering.Cluster(
            points,
            currentTimestampNanoseconds: 10,
            new PriceClusterOptions(
                Tolerance: 2,
                MinimumPoints: 2,
                MaximumWidth: 1,
                CenterMethod: PriceClusterCenterMethod.Median));

        Assert.Equal(2, clusters.Count);
        Assert.Equal((100m, 100.9m), (clusters[0].Lower, clusters[0].Upper));
        Assert.Equal(100.45m, clusters[0].Center);
        Assert.Equal((110m, 110.2m), (clusters[1].Lower, clusters[1].Upper));
        Assert.All(clusters, cluster => Assert.True(cluster.Upper - cluster.Lower <= 1));
    }

    [Fact]
    public void Clustering_Supports_Age_Weighted_Mean_And_Mode()
    {
        WeightedPricePoint[] points =
        [
            Point(1, 100, 1),
            Point(8, 102, 3),
            Point(9, 102, 1)
        ];
        var clustering = new TolerancePriceClustering();
        var weightedOptions = new PriceClusterOptions(
            5, 2, 5, PriceClusterCenterMethod.WeightedMean,
            MaximumAgeNanoseconds: 5);
        var modeOptions = weightedOptions with
        {
            CenterMethod = PriceClusterCenterMethod.Mode,
            MaximumAgeNanoseconds = null
        };

        PriceCluster weighted = Assert.Single(clustering.Cluster(points, 10, weightedOptions));
        PriceCluster mode = Assert.Single(clustering.Cluster(points, 10, modeOptions));

        Assert.Equal(102, weighted.Center);
        Assert.Equal(102, mode.Center);
        Assert.Equal([8L, 9L], weighted.Points.Select(item => item.Point.TimestampNanoseconds));
    }

    [Fact]
    public void Cluster_Can_Be_Reused_As_A_Level_Or_Zone()
    {
        var cluster = new PriceCluster(
            100,
            99,
            101,
            10,
            [Point(1, 99), Point(10, 101)]);

        PriceLevel level = PriceLevelFactory.FromCluster(cluster);
        PriceZone zone = PriceZoneFactory.FromCluster(cluster);

        Assert.Equal(100, level.Price);
        Assert.Equal((99m, 101m), (zone.Lower, zone.Upper));
        Assert.Equal(10, level.CreatedAtNanoseconds);
        Assert.Equal(10, zone.CreatedAtNanoseconds);
    }

    [Fact]
    public void Analysis_Calculates_Level_And_Zone_Spatial_Metrics()
    {
        PriceLevel level = PriceLevelFactory.Manual(100, 10);
        var summary = new LevelInteractionSummary(2, 1, 1, 15, 5);
        LevelMetrics levelMetrics = LevelZoneAnalysis.Describe(level, 110, 20, summary);
        PriceZone zone = PriceZoneFactory.Between(90, 110, 10);
        ZoneMetrics inside = LevelZoneAnalysis.Describe(zone, 100, touchCount: 3);
        ZoneMetrics outside = LevelZoneAnalysis.Describe(zone, 120);

        Assert.Equal(10, levelMetrics.AgeNanoseconds);
        Assert.Equal(10, levelMetrics.Distance);
        Assert.Equal(10, levelMetrics.SignedDistance);
        Assert.Equal(2, levelMetrics.TouchCount);
        Assert.Equal(5, levelMetrics.TimeSinceTouchNanoseconds);
        Assert.Equal(20, inside.Width);
        Assert.Equal(100, inside.Midpoint);
        Assert.Equal(0.5m, inside.Position);
        Assert.Equal(0, inside.Distance);
        Assert.Equal(3, inside.TouchCount);
        Assert.Equal(10, outside.Distance);
    }

    [Fact]
    public void Graph_Indicators_Generate_And_Measure_Levels_And_Zones()
    {
        var levelGenerator = new LevelGeneratorIndicator();
        levelGenerator.Initialize(Initialization());
        IndicatorResult levelResult = levelGenerator.Update(Update(
            10,
            new Dictionary<string, IndicatorValue>
            {
                ["point"] = new(IndicatorValueType.Point, new PricePoint(5, 100m))
            }));
        PriceLevel level = levelResult.Outputs[LevelZoneOutputKeys.Level]
            .Require<PriceLevel>(IndicatorValueType.Level);
        var metrics = new LevelMetricsIndicator();
        metrics.Initialize(Initialization());
        IndicatorResult measured = metrics.Update(Update(
            10,
            new Dictionary<string, IndicatorValue>
            {
                ["level"] = new(IndicatorValueType.Level, level),
                ["price"] = new(IndicatorValueType.Number, 105m)
            }));

        Assert.Equal(5m, measured.Outputs[LevelZoneOutputKeys.LevelDistance]
            .Require<decimal>(IndicatorValueType.Number));
        Assert.False(measured.Outputs[LevelZoneOutputKeys.LevelTouchCount].IsValid);
        Assert.Contains("interaction history",
            measured.Outputs[LevelZoneOutputKeys.LevelTouchCount].Error,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Default_Catalog_Registers_Level_And_Zone_Components()
    {
        IndicatorRegistry registry = PriceActionIndicatorCatalog.CreateDefault();

        Assert.IsType<LevelGeneratorIndicator>(registry.Create("level.from_point"));
        Assert.IsType<ZoneGeneratorIndicator>(registry.Create("zone.from_points"));
        Assert.IsType<LevelMetricsIndicator>(registry.Create("level.metrics"));
        Assert.IsType<ZoneMetricsIndicator>(registry.Create("zone.metrics"));
    }

    private static WeightedPricePoint Point(long timestamp, decimal price, decimal weight = 1) =>
        new(new PricePoint(timestamp, price), weight);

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
