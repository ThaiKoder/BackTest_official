using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class MathematicalOperatorsTests
{
    [Fact]
    public void Aggregate_Operators_Return_Known_Results()
    {
        decimal[] values = [1, 2, 3, 4];

        Assert.Equal(1, MathematicalOperators.Minimum(values));
        Assert.Equal(4, MathematicalOperators.Maximum(values));
        Assert.Equal(2.5m, MathematicalOperators.Mean(values));
        Assert.Equal(2.5m, MathematicalOperators.Median(values));
        Assert.Equal(10, MathematicalOperators.Sum(values));
        Assert.Equal(1.25m, MathematicalOperators.Variance(values));
        Assert.Equal(1.75m, MathematicalOperators.Percentile(values, 25));
        Assert.Equal([0m, 1m / 3m, 2m / 3m, 1m],
            MathematicalOperators.Normalize(values));
    }

    [Fact]
    public void Division_And_Derived_Ratios_Report_Undefined_Zero_Denominators()
    {
        Assert.Null(MathematicalOperators.Divide(10, 0));
        Assert.Null(MathematicalOperators.Ratio(10, 0));
        Assert.Null(MathematicalOperators.Percentage(10, 0));
        Assert.Null(MathematicalOperators.ZScore(5, [5, 5, 5]));
    }

    [Fact]
    public void Empty_Aggregates_And_Invalid_Bounds_Are_Rejected()
    {
        Assert.Throws<ArgumentException>(() => MathematicalOperators.Mean([]));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MathematicalOperators.Percentile([1], 101));
        Assert.Throws<ArgumentException>(() => MathematicalOperators.Clamp(1, 2, 0));
    }

    [Fact]
    public void Comparison_Operators_Respect_Tolerance_And_Ordering()
    {
        Assert.True(ComparisonOperators.ApproximatelyEqual(10, 10.25m, 0.25m));
        Assert.False(ComparisonOperators.ApproximatelyEqual(10, 10.26m, 0.25m));
        Assert.True(ComparisonOperators.Between(10, 10, 20));
        Assert.True(ComparisonOperators.Outside(9, 10, 20));
        Assert.True(ComparisonOperators.Increasing([1, 2, 3]));
        Assert.True(ComparisonOperators.Decreasing([3, 2, 2], strict: false));
        Assert.True(ComparisonOperators.Stable([10, 10.2m, 9.9m], 0.3m));
    }
}
