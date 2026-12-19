using BacktestApp.Indicators;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

internal enum ChartIndicatorPlacement
{
    Chart,
    Panel
}

internal sealed record ChartIndicatorDefinition(
    string Key,
    string Name,
    ChartIndicatorPlacement Placement,
    Func<IGraphIndicator>? CreateGraphIndicator = null);

internal static class ChartIndicatorCatalog
{
    internal static IReadOnlyList<ChartIndicatorDefinition> Definitions { get; } =
    [
        Graph("footprint", "Footprint", () => new FootprintIndicator()),
        Graph("fvg", "FVG", () => new FvgIndicator("FVG")),
        Graph("ict-liquidity", "ICT Liquidity", () => new LiquidityLevelsIndicator()),
        Graph("silver-bullet", "Silver Bullet IFVG", () =>
            new SilverBulletIfvgTargetIndicator()),
        new("cvd", "Cumulative Volume Delta", ChartIndicatorPlacement.Panel)
    ];

    internal static ChartIndicatorDefinition? Find(string key) =>
        Definitions.FirstOrDefault(definition => string.Equals(
            definition.Key,
            key,
            StringComparison.OrdinalIgnoreCase));

    private static ChartIndicatorDefinition Graph(
        string key,
        string name,
        Func<IGraphIndicator> create) =>
        new(key, name, ChartIndicatorPlacement.Chart, create);
}
