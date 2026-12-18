using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core.PriceAction;

namespace DatasetToolTest.BackTestApp.Views;

/// <summary>Gallery of saved patterns: thumbnails coloured by direction, search, menu commands and states.</summary>
public sealed class PatternLibraryGalleryTests
{
    private static PatternDocument Pattern(string name, params CandleDirectionConstraint[] directions)
    {
        var sequence = CandleSequencePreview.Create(directions.Length - 1);
        // Candles are listed oldest first; directions are given from the oldest to N.
        foreach (var (candle, direction) in sequence.Candles.OrderByDescending(c => c.BarsAgo).Zip(directions).ToArray())
            if (direction != CandleDirectionConstraint.Both)
                sequence = sequence.UpdateCandle(candle with { Direction = direction });
        return PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = name, Sequence = sequence };
    }

    private static T[] Find<T>(Control root) => root.GetLogicalDescendants().OfType<T>().ToArray();

    [AvaloniaFact]
    public void ThumbnailsDrawTheSavedCandlesInBlueGreenOrRedByDirection()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PatternDefinitionStore(data.DirectoryPath);
        var engulfing = Pattern("Avalement", CandleDirectionConstraint.Bearish, CandleDirectionConstraint.Both, CandleDirectionConstraint.Bullish);
        engulfing.Save(storage);
        var dialog = new PatternLibraryWindow(storage, () => engulfing, () => false);
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var entry = Assert.Single(dialog.VisibleEntries);
            Assert.True(entry.IsCurrent);
            Assert.Equal(3, entry.CandleCount);
            // Same candles as saved, green and red ones reshaped like the mathematical presets.
            Assert.Equal(PatternIllustrationBuilder.Proportioned(engulfing.Sequence).Candles, entry.Thumbnail.Candles);
            Assert.Equal(engulfing.Sequence.Candles.Select(c => (c.High, c.Low)), entry.Thumbnail.Candles.Select(c => (c.High, c.Low)));
            Assert.All(entry.Thumbnail.Candles.Where(c => c.Direction != CandleDirectionConstraint.Both),
                c => Assert.InRange(Math.Abs(c.Close - c.Open) / (c.High - c.Low), 0.24m, 0.25m));
            var colours = entry.Thumbnail.Candles.OrderByDescending(c => c.BarsAgo)
                .Select(c => PatternAnnotationRenderer.DirectionColor(c.Direction)).ToArray();
            Assert.Equal([ChartPalette.Negative, ChartPalette.CandleBoth, ChartPalette.Positive], colours);
            // Each body still follows its direction.
            var byAge = entry.Thumbnail.Candles.ToDictionary(c => c.BarsAgo);
            Assert.True(byAge[2].Close < byAge[2].Open);
            Assert.True(byAge[0].Close > byAge[0].Open);

            var legend = PatternLibraryWindow.Legend(entry.Thumbnail.Candles);
            var words = legend.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Equal(["N-2 baissière", "N-1 indifférente", "N haussière"], words);

            var tile = dialog.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains(GalleryTile.Class));
            Assert.Contains(dialog.GetVisualDescendants().OfType<PatternIllustrationControl>(), c => ReferenceEquals(c.Illustration, entry.Thumbnail));
            var texts = tile.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Equal(["Avalement", "3 bougies · Sans catégorie", "En cours d'édition"], texts);
        }
        finally { dialog.Close(); }
    }

    [AvaloniaFact]
    public void SearchMenuAndKeyboardKeepEveryLibraryCommand()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PatternDefinitionStore(data.DirectoryPath);
        var hammer = Pattern("Marteau", CandleDirectionConstraint.Bullish);
        var inside = Pattern("Inside bar", CandleDirectionConstraint.Both, CandleDirectionConstraint.Bearish);
        hammer.Save(storage);
        inside.Save(storage);
        storage.SavePatternCategory("Retournement");
        var broken = Guid.NewGuid();
        storage.Save(broken, "Illisible", "", "{}");
        PatternDocument? loaded = null;
        var dialog = new PatternLibraryWindow(storage, () => hammer, () => false);
        dialog.Closed += (_, _) => loaded = dialog.SelectedEntry is { Problem: null } e ? PatternDocument.Load(e.Definition) : null;
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var gallery = Find<ListBox>(dialog).Single(l => l.Name == "PatternGallery");
            Assert.Equal(3, dialog.VisibleEntries.Count);
            Assert.Equal("Marteau", dialog.SelectedEntry!.Definition.Name);

            // An unreadable definition stays listed, dimmed, with its reason.
            var unreadable = dialog.VisibleEntries.Single(e => e.Definition.Id == broken);
            Assert.StartsWith("Indisponible · ", unreadable.Problem);
            var dimmed = dialog.GetVisualDescendants().OfType<Border>()
                .Single(b => b.Classes.Contains(GalleryTile.Class) && b.Tag is string);
            Assert.Equal(0.5, dimmed.Opacity);

            dialog.Search = "inside";
            Assert.Equal("Inside bar", Assert.Single(dialog.VisibleEntries).Definition.Name);
            dialog.Search = "zzz";
            Assert.Empty(dialog.VisibleEntries);
            Assert.Contains(Find<TextBlock>(dialog), t => t.IsVisible && t.Text == "Aucun pattern ne correspond à la recherche.");
            dialog.Search = "";

            // The tile menu selects its pattern and classifies it like « Classer la sélection ».
            Dispatcher.UIThread.RunJobs();
            var tile = dialog.GetVisualDescendants().OfType<Border>()
                .Single(b => b.Classes.Contains(GalleryTile.Class) && b.DataContext is PatternLibraryEntry { Definition.Name: "Inside bar" });
            var classify = tile.ContextMenu!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "Classer dans"));
            var target = classify.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "Retournement"));
            target.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(inside.Sequence.Id, Assert.Single(storage.LoadPatternCategories()["Retournement"]));
            dialog.Search = "retour";
            Assert.Equal("Inside bar", Assert.Single(dialog.VisibleEntries).Definition.Name);
            dialog.Search = "";

            // Enter loads the selected pattern, as the « Charger » button.
            gallery.SelectedItem = dialog.VisibleEntries.Single(e => e.Definition.Name == "Inside bar");
            gallery.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(inside.Sequence.Id, loaded?.Sequence.Id);
        }
        finally { dialog.Close(); }
    }
}
