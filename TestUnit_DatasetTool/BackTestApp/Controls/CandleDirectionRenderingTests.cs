using Avalonia.Media;
using BacktestApp.Controls;
using MarketData.Core.PriceAction;

namespace DatasetToolTest.BackTestApp.Controls;

/// <summary>Bullish, Bearish and Both share one drawing; only the colour identifies the type.</summary>
public sealed class CandleDirectionRenderingTests
{
    private static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            double c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    [Fact]
    public void BothHasItsOwnColourOfComparableWeight()
    {
        var both = PatternAnnotationRenderer.DirectionColor(CandleDirectionConstraint.Both);
        Assert.Equal(ChartPalette.CandleBoth, both);
        Assert.Equal(ChartPalette.Positive, PatternAnnotationRenderer.DirectionColor(CandleDirectionConstraint.Bullish));
        Assert.Equal(ChartPalette.Negative, PatternAnnotationRenderer.DirectionColor(CandleDirectionConstraint.Bearish));
        // Same visual weight as the green and red candles, and distinct from the annotation points.
        foreach (var other in new[] { ChartPalette.Positive, ChartPalette.Negative })
            Assert.InRange(Luminance(both) / Luminance(other), 0.75, 1.35);
        Assert.NotEqual(ChartPalette.AnnotationAccent, both);
        Assert.True(PatternAnnotationRenderer.PointRing >= 1.5);
    }

    [Fact]
    public void TheThreeTypesShareTheSameGeometry()
    {
        var sequence = CandleSequencePreview.Create(0);
        var candle = sequence.Candles[0];
        var layout = new PatternChartLayout(new Avalonia.Rect(0, 0, 200, 120), 0, 0, 100, PatternAnnotationStyle.Chart);
        var bodies = new[] { CandleDirectionConstraint.Both, CandleDirectionConstraint.Bullish, CandleDirectionConstraint.Bearish }
            .Select(direction => PatternAnnotationRenderer.Body(layout, candle with { Direction = direction }))
            .ToArray();
        Assert.All(bodies, body => Assert.Equal(bodies[0], body));
    }
}
