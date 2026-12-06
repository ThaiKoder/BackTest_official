using MarketData.Core.PriceAction;

namespace DatasetToolTest.PriceAction;

public sealed class TemporalOperatorsTests
{
    [Fact]
    public void Logical_Operators_Combine_Collections()
    {
        Assert.True(LogicalOperators.All([true, true]));
        Assert.True(LogicalOperators.Any([false, true]));
        Assert.True(LogicalOperators.None([false, false]));
        Assert.True(LogicalOperators.AtLeast([true, false, true], 2));
        Assert.True(LogicalOperators.Exactly([true, false, true], 2));
    }

    [Fact]
    public void Temporal_Operators_Combine_Events_Across_Bars()
    {
        PriceActionEvent high = Event("high", 10);
        PriceActionEvent low = Event("low", 20);
        PriceActionEvent secondHigh = Event("high", 30);
        PriceActionEvent breakEvent = Event("break", 50);
        PriceActionEvent[] events = [breakEvent, secondHigh, high, low];

        Assert.True(TemporalOperators.Before(high, low));
        Assert.True(TemporalOperators.After(breakEvent, secondHigh));
        Assert.True(TemporalOperators.Within(secondHigh, breakEvent, 20));
        Assert.True(TemporalOperators.Consecutive([high, low, secondHigh], 10));
        Assert.True(TemporalOperators.Occurred(events, "break", 40));
        Assert.Equal(high, TemporalOperators.First(events));
        Assert.Equal(breakEvent, TemporalOperators.Last(events));
        Assert.True(TemporalOperators.Sequence(
            events, ["high", "low", "high", "break"], 40));
    }

    private static PriceActionEvent Event(string kind, long timestamp) => new(
        Guid.NewGuid(),
        kind,
        timestamp,
        timestamp,
        ConfirmationState.Confirmed,
        timestamp);
}
