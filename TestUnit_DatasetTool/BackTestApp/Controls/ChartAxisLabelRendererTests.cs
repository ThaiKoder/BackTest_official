using Avalonia.Headless.XUnit;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class ChartAxisLabelRendererTests
{
    [AvaloniaFact]
    public void Every_Label_Variant_Uses_The_Same_NonZero_Corner_Radius()
    {
        var renderer = new ChartAxisLabelRenderer();
        ChartAxisLabelStyle[] styles =
        [
            renderer.GetStyle(ChartAxisLabelVariant.Standard),
            renderer.GetStyle(ChartAxisLabelVariant.Accent),
            renderer.GetStyle(ChartAxisLabelVariant.Neutral),
            renderer.GetStyle(ChartAxisLabelVariant.Warning),
            renderer.GetStyle(ChartAxisLabelVariant.Positive)
        ];

        Assert.All(styles, style => Assert.True(style.CornerRadius > 0));
        Assert.Single(styles.Select(style => style.CornerRadius).Distinct());
        Assert.Equal(ChartPalette.Text, styles[0].Background);
        Assert.Equal(ChartPalette.Accent, styles[1].Background);
        Assert.Equal(ChartPalette.SimulatedOrderYellow, styles[3].Background);
        Assert.Equal(ChartPalette.SimulatedOrderGreen, styles[4].Background);
        Assert.All(styles, style =>
        {
            Assert.True(style.Foreground == Avalonia.Media.Colors.Black ||
                        style.Foreground == Avalonia.Media.Colors.White);
            Assert.True(ChartAxisLabelRenderer.GetContrastRatio(
                style.Background,
                style.Foreground) >= 4.5);
        });
    }
}
