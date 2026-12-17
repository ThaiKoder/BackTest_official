using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using MarketData.Core.PriceAction;
using System;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PriceActionRuleTests
{
    [Fact]
    public void NestedComparisonsTrackTemporalAndPresetDependencies()
    {
        var sequence = CandleSequencePreview.Create(8);
        var library = new PatternPresetLibrary();
        var preset = library.Items.Single(p => p.Name == "ATR");
        var comparison = new PatternComparison(sequence.Candles.Single(c => c.BarsAgo == 2).Id,
            new(High, Offset: 5), ">=", new(Multiply, new(Preset, Reference: preset.Id, FromN: true, Offset: 3),
                new(Percent, Value: 150)));
        Assert.Equal(7, comparison.RequiredHistory(sequence));
        Assert.Contains("ATR(N − 3) × 150 %", comparison.Describe(library));
        var leaf = new PatternRule(Guid.NewGuid(), comparison, []);
        library.Conditions = PatternRule.Group([PatternRule.Group([leaf]) with { Negated = true }]);
        Assert.Throws<InvalidOperationException>(() => library.Remove(preset.Id));
        library.Conditions = library.Conditions.Remove(leaf.Id);
        Assert.Empty(library.Conditions.Children);
        library.Remove(preset.Id);
    }

    [AvaloniaFact]
    public void HistoricalFilterGroupsRoundTripAndProtectReferencedCandles()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        builder.Test_SetPreviousCandleCount(2);
        var window = new Window { Content = builder, Width = 980, Height = 620 };
        var chart = builder.GetLogicalDescendants().OfType<PriceActionCandleSequenceControl>().Single();
        void Click(Button b)
        {
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var g = chart.Test_Geometries.Single(c => c.BarsAgo == 1);
            var point = chart.TranslatePoint(new Point(g.CenterX, g.HighY), window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Right);
            window.MouseUp(point, MouseButton.Right);
            var menu = chart.ContextMenu!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "Ajouter une comparaison…"));
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.IsType<PatternRuleWindow>(Assert.Single(window.OwnedWindows));
            T[] Find<T>() => dialog.GetLogicalDescendants().OfType<T>().ToArray();
            void Press(string label) => Click(Find<Button>().First(b => Equals(b.Content, label)));
            Find<ComboBox>().Single(c => Equals(c.SelectedItem, ">")).SelectedItem = "≈";
            Find<NumericUpDown>()[1].Value = -1;
            Press("Valider la comparaison");
            Assert.Contains(Find<TextBlock>(), t => t.Text?.Contains("positive ou nulle") == true);
            Find<NumericUpDown>()[1].Value = 0.2m;
            Find<NumericUpDown>().Last().Value = 1;
            Press("Valider la comparaison");
            Press("+ Comparaison · N - 1");
            Press("Valider la comparaison");
            foreach (var check in Find<CheckBox>().Where(c => Equals(c.Content, "Inclure"))) check.IsChecked = true;
            Press("Grouper");
            Find<ComboBox>().Last().SelectedIndex = 1;
            var not = Find<CheckBox>().Where(c => Equals(c.Content, "NOT")).ElementAt(1);
            not.IsChecked = true;
            Click(not);
            Assert.Contains(Find<TextBlock>(), t => t.Text == "Prévisualisation · Faux");
            Press("Appliquer");
            var status = builder.FindControl<TextBlock>("PreviewStatus")!;
            Assert.Equal("Prévisualisation · Vrai · géométrie adaptée", status.Text);
            var solved = builder.Sequence.Candles.Single(c => c.BarsAgo == 1);
            Assert.True(solved.Close <= solved.Open);
            Assert.True(Math.Abs(solved.Close - builder.Sequence.Candles.Single(c => c.BarsAgo == 2).Open) > 0.2m);
            var id = builder.Sequence.Candles.Single(c => c.BarsAgo == 1).Id;
            builder.ApplySettings(builder.ConfiguredCandle(id) with { Direction = CandleDirectionConstraint.Bearish });
            Assert.Equal("Prévisualisation · Vrai", status.Text);
            Assert.Equal(2, builder.Sequence.Candles.Single(c => c.BarsAgo == 1).FilterReferences!.Count);
            builder.Test_SetPreviousCandleCount(1);
            Assert.Equal(2, builder.Sequence.PreviousCandleCount);
            Click(builder.FindControl<Button>("ConditionsButton")!);
            dialog = Assert.IsType<PatternRuleWindow>(Assert.Single(window.OwnedWindows));
            Assert.Equal("OR", Find<ComboBox>().Last().SelectedItem);
            Assert.True(Find<CheckBox>().Where(c => Equals(c.Content, "NOT")).ElementAt(1).IsChecked);
            Press("Modifier");
            Assert.Equal(0.2m, Find<NumericUpDown>()[1].Value);
            Press("Retour");
            Press("Supprimer");
            Press("Annuler");
            Assert.Equal(2, builder.Sequence.Candles.Single(c => c.BarsAgo == 1).FilterReferences!.Count);
            builder.ApplySettings(builder.ConfiguredCandle(id) with { Direction = CandleDirectionConstraint.Both });
            Assert.Contains("adaptée", status.Text);
            Click(builder.FindControl<Button>("ConditionsButton")!);
            dialog = Assert.IsType<PatternRuleWindow>(Assert.Single(window.OwnedWindows));
            Press("Supprimer");
            Press("Supprimer");
            Press("Appliquer");
            Assert.Contains("directions seules", status.Text);
            Assert.All(builder.Sequence.Candles, c => Assert.Empty(c.FilterReferences!));
            var restored = builder.Sequence.Candles.Single(c => c.Id == id);
            // Both keeps the last configured body orientation after Bearish.
            Assert.Equal((55m, 70m, 30m, 45m), (restored.Open, restored.High, restored.Low, restored.Close));
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }
}
