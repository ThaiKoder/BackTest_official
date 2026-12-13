using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using MarketData.Core.PriceAction;
using System;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PriceActionReferenceTests
{
    [AvaloniaFact]
    public void SwitchingStudioTabsKeepsGraphAndPatternNavigationIndependent()
    {
        var manager = new PriceActionManagerWindow(new PriceActionConfigurationStore());
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            var builder = manager.FindControl<PriceActionPatternBuilderCanvas>("PatternBuilderCanvas")!;
            var graph = manager.FindControl<PriceActionNodeCanvas>("VisualNodeCanvas")!;
            var tabs = manager.FindControl<TabControl>("StudioCenterTabs")!;
            void Select(string name)
            {
                tabs.SelectedItem = manager.FindControl<TabItem>(name)!;
                Dispatcher.UIThread.RunJobs();
                Assert.True(Assert.IsAssignableFrom<Control>(tabs.SelectedContent).IsEffectivelyVisible);
            }

            builder.Test_SetPreviousCandleCount(5);
            builder.Test_SetNavigation(1.5, new Vector(150, 100));
            Dispatcher.UIThread.RunJobs();
            var sequence = builder.Sequence;
            Select("VisualGraphTab");
            var zoom = graph.FindControl<TextBlock>("ZoomText")!;
            string? before = zoom.Text;
            graph.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "+"))
                .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(before, zoom.Text);
            string? after = zoom.Text;
            Select("PropertiesTab");
            Select("MathPresetsTab");
            Select("FiltersTab");
            Select("PatternBuilderTab");
            Assert.Same(sequence, builder.Sequence);
            Assert.Equal(1.5, builder.Test_Zoom);
            Assert.Equal(new Vector(150, 100), builder.Test_Offset);
            builder.Test_SetNavigation(1, default);
            Select("VisualGraphTab");
            Assert.Equal(after, zoom.Text);
        }
        finally { manager.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(60, 0)]
    [InlineData(61, 0)]
    [InlineData(62, 0)]
    [InlineData(63, 0)]
    [InlineData(64, 1)]
    [InlineData(65, 1)]
    [InlineData(66, 1)]
    [InlineData(67, 1)]
    [InlineData(68, 1)]
    [InlineData(69, 2)]
    [InlineData(70, 2)]
    [InlineData(71, 5)]
    public void ReferencePatternMatchesItsRulesAndChart(int section, int history)
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var window = new Window { Content = builder, Width = 1040, Height = 640 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            builder.Test_SetPreviousCandleCount(history);
            var library = new PatternPresetLibrary();
            var current = builder.Sequence.Candles.Last();
            if (section is 64 or 65 or 68 or 71)
            {
                var previous = builder.Sequence.Candles.Single(c => c.BarsAgo == (section == 71 ? 3 : 1));
                builder.ApplySettings(previous with { Direction = section == 65
                    ? CandleDirectionConstraint.Bullish : CandleDirectionConstraint.Bearish });
            }
            if (section is 63 or 64 or 65 or 68 or 71)
                current = builder.ConfiguredCandle(current.Id) with { Direction = section == 65
                    ? CandleDirectionConstraint.Bearish : CandleDirectionConstraint.Bullish };

            PatternTerm Metric(string name, int offset = 0) =>
                new(Preset, Reference: library.Items.Single(p => p.Name == name).Id, Offset: offset);
            PatternRule Compare(PatternTerm left, string op, PatternTerm right) =>
                new(Guid.NewGuid(), new(current.Id, left, op, right), []);
            PatternRule Ratio(string name, string op, int percent) =>
                Compare(Metric(name), op, new(Multiply, Metric("Range"), new(Percent, Value: percent)));

            var rules = PatternRule.Group(section switch
            {
                60 => [Ratio("Body", "<=", 5)],
                61 or 62 => [Ratio("Body", "<=", 30),
                    Compare(Metric(section == 61 ? "LowerWick" : "UpperWick"), ">=",
                        new(Multiply, Metric("Body"), new(Constant, Value: 2))),
                    Ratio(section == 61 ? "UpperWick" : "LowerWick", "<=", 10)],
                63 => [Ratio("Body", ">=", 90), Ratio("UpperWick", "<=", 5), Ratio("LowerWick", "<=", 5)],
                64 or 65 => [Compare(Metric("BodyHigh"), ">=", Metric("BodyHigh", 1)),
                    Compare(Metric("BodyLow"), "<=", Metric("BodyLow", 1)),
                    Compare(Metric("Body"), ">", Metric("Body", 1))],
                66 or 67 => [Compare(new(High), section == 66 ? "<" : ">", new(High, Offset: 1)),
                    Compare(new(Low), section == 66 ? ">" : "<", new(Low, Offset: 1))],
                68 => [Compare(new(Absolute, new(Subtract, new(Low), new(Low, Offset: 1))),
                    "<=", new(Constant, Value: 0.2m))],
                69 => [Compare(new(Low), ">", new(High, Offset: 2))],
                70 => [Compare(new(High), "<", new(Low, Offset: 2))],
                71 => [Compare(Metric("Body"), ">=", new(Multiply, Metric("Body", 3), new(Percent, Value: 150))),
                    PatternRule.Group([Compare(new(High), ">", new(High, Offset: 5)),
                        Compare(new(Low), ">", new(Low, Offset: 2))]) with { UseOr = true }],
                _ => throw new ArgumentOutOfRangeException(nameof(section))
            });
            builder.ApplySettings(current, rules);
            Dispatcher.UIThread.RunJobs();
            var status = builder.FindControl<TextBlock>("PreviewStatus")!.Text;
            Assert.StartsWith("Prévisualisation · Vrai", status);
            Assert.True(new PatternPreviewEvaluator(builder.Sequence, library).Evaluate(rules).Value);
            Assert.True(builder.Sequence.IsValid);
            var chart = builder.GetLogicalDescendants().OfType<PriceActionCandleSequenceControl>().Single();
            var geometry = chart.Test_Geometries;
            Assert.Equal(history + 1, geometry.Count);
            var first = builder.Sequence.Candles.First();
            Assert.True(first.High > first.Low);
            double scale = (geometry[0].LowY - geometry[0].HighY) / (double)(first.High - first.Low);
            Assert.True(scale > 0);
            double Y(decimal price) => geometry[0].HighY + scale * (double)(first.High - price);
            foreach (var candle in builder.Sequence.Candles)
            {
                var g = geometry.Single(item => item.BarsAgo == candle.BarsAgo);
                Assert.Equal(Y(candle.High), g.HighY, 5);
                Assert.Equal(Y(Math.Max(candle.Open, candle.Close)), g.BodyTopY, 5);
                Assert.Equal(Y(Math.Min(candle.Open, candle.Close)), g.BodyBottomY, 5);
                Assert.Equal(Y(candle.Low), g.LowY, 5);
            }
        }
        finally { window.Close(); }
    }
}
