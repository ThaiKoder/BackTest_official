using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using System;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PatternPresetLibraryTests
{
    [Fact]
    public void DefaultsAreEditableDefinitionsWithSharedReferencesAndParameterizedHistory()
    {
        var library = new PatternPresetLibrary();
        var defaults = library.Items.ToDictionary(p => p.Name);
        Assert.Equal(23, defaults.Count);
        foreach (var template in Enum.GetNames<CommonMathematicalPreset>())
        {
            var preset = defaults[template];
            library.Save(preset);
            Assert.NotEmpty(library.Describe(preset));
        }
        var body = defaults["Body"];
        Assert.Equal("abs((Close(entrée) − Open(entrée)))", library.Describe(body));
        Assert.Contains("Close(entrée − 1)", library.Describe(defaults["TrueRange"]));
        var atr = defaults["ATR"];
        Assert.Equal(Parameter, atr.Expression.Right!.Kind);
        Assert.Throws<InvalidOperationException>(() => library.Save(atr with
        {
            Expression = atr.Expression with { Right = new(Constant, Value: 1.5m) }
        }));
        library.Save(body with { Name = "Corps", Expression = new(High) });
        Assert.Contains("Corps(entrée)", library.Describe(defaults["BodyPercentage"]));
        Assert.Throws<InvalidOperationException>(() => library.Remove(body.Id));
        Assert.Throws<InvalidOperationException>(() => library.Save(body with
        {
            Expression = new(Preset, Reference: defaults["RelativeBodySize"].Id)
        }));
        Assert.Throws<InvalidOperationException>(() => library.Save(body with { Name = " range " }));
        Assert.Throws<InvalidOperationException>(() => library.Save(body with
        {
            Expression = new(Preset, Reference: Guid.NewGuid())
        }));
        Assert.Equal(High, library.Items.Single(p => p.Id == body.Id).Expression.Kind);
        library.Restore(body.Id);
        Assert.Equal(body.Expression, library.Items.Single(p => p.Id == body.Id).Expression);
        library.Remove(atr.Id);
        Assert.Equal(atr, Assert.Single(library.MissingDefaults));
        library.Restore(atr.Id);
        Assert.Contains(atr, library.Items);
    }

    [AvaloniaFact]
    public void ToolbarOpensIndependentLibraryAndEditsTemporalReferencesWithoutChangingCandles()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var initial = builder.Sequence;
        var owner = new Window { Content = builder, Width = 900, Height = 600 };
        static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        PatternPresetWindow OpenLibrary()
        {
            Click(builder.FindControl<Button>("PatternPresetsButton")!);
            return Assert.IsType<PatternPresetWindow>(Assert.Single(owner.OwnedWindows));
        }
        try
        {
            owner.Show();
            Dispatcher.UIThread.RunJobs();
            var dialog = OpenLibrary();
            T[] Controls<T>() => dialog.GetLogicalDescendants().OfType<T>().ToArray();
            void Press(string label) => Click(Controls<Button>().Single(b => Equals(b.Content, label)));
            ListBox List() => Assert.Single(Controls<ListBox>());
            PatternPreset Selected() => Assert.IsType<PatternPreset>(List().SelectedItem);
            Assert.Equal(23, List().ItemCount);
            Press("Nouveau");
            Controls<TextBox>().First().Text = "Écart";
            Controls<ComboBox>().First().SelectedItem = Subtract;
            var kinds = Controls<ComboBox>().Where(c => c.SelectedItem is PatternTermKind).ToArray();
            Assert.Equal(3, kinds.Length);
            kinds[1].SelectedItem = Preset;
            var target = Controls<ComboBox>().Single(c => c.ItemsSource is PatternPreset[]);
            target.SelectedItem = target.Items.OfType<PatternPreset>().Single(p => p.Name == "Body");
            Controls<ComboBox>().Last(c => c.SelectedItem is string).SelectedIndex = 1;
            Controls<NumericUpDown>().Last().Value = 1.5m;
            Press("Enregistrer");
            Assert.Contains(Controls<TextBlock>(), t => t.Text?.Contains("décalage doit") == true);
            Controls<NumericUpDown>().Last().Value = 3;
            Press("Enregistrer");
            var saved = Selected();
            Assert.Equal("Écart", saved.Name);
            Assert.Equal(Preset, saved.Expression.Left!.Kind);
            Assert.False(saved.Expression.Left.FromN);
            Assert.True(saved.Expression.Right!.FromN);
            Assert.Equal(3, saved.Expression.Right.Offset);
            Press("Dupliquer");
            Press("Enregistrer");
            Assert.NotEqual(saved.Id, Selected().Id);
            Assert.Equal(saved.Expression, Selected().Expression);
            Press("Supprimer");
            Press("Confirmer");
            Assert.Equal(24, List().ItemCount);
            Press("Fermer");
            dialog = OpenLibrary();
            List().SelectedItem = saved;
            Press("Modifier");
            Controls<TextBox>().First().Text = "Test";
            Press("Annuler");
            Assert.Equal(saved, Selected());
            Assert.Same(initial, builder.Sequence);
            Assert.Equal(23, new PatternPresetLibrary().Items.Count());
        }
        finally
        {
            foreach (var child in owner.OwnedWindows.ToArray()) child.Close();
            owner.Close();
        }
    }
}
