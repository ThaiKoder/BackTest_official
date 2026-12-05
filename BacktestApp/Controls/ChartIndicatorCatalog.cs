using Avalonia.Media;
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
        Graph("fvg", "FVG", () => new FvgIndicator("FVG")),
        Graph("ict-liquidity", "ICT Liquidity", () => new LiquidityLevelsIndicator()),
        Graph("session-asian", "Asian session", () => Session(
            "Asian", 1, 0, 5, 0, ChartPalette.Accent, 24, 155)),
        Graph("session-london", "London session", () => Session(
            "London", 7, 0, 10, 0, ChartPalette.Positive, 23, 150)),
        Graph("session-ny-am", "New York AM session", () => Session(
            "NY AM", 13, 30, 16, 0, ChartPalette.Accent, 22, 145)),
        Graph("session-london-ny", "London - New York AM", () => Session(
            "Between London - NY AM", 10, 0, 13, 30,
            ChartPalette.Negative, 18, 125)),
        Graph("session-overnight", "Overnight session", () => Session(
            "Traverse la nuit", 22, 0, 3, 0, ChartPalette.Text, 18, 120)),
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

    private static SessionHighLowIndicator Session(
        string name,
        int startHour,
        int startMinute,
        int endHour,
        int endMinute,
        Color color,
        byte fillAlpha,
        byte borderAlpha) => new(
            name,
            new TimeSpan(startHour, startMinute, 0),
            new TimeSpan(endHour, endMinute, 0),
            new SolidColorBrush(ChartPalette.WithAlpha(fillAlpha, color)),
            new Pen(
                new SolidColorBrush(ChartPalette.WithAlpha(borderAlpha, color)),
                1.2));
}
