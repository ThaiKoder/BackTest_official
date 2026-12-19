using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core.PriceAction;
using System.Text.Json.Nodes;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PriceActionPatternStorageTests
{
    private static PatternDocument Example()
    {
        var sequence = CandleSequencePreview.Create(3);
        var history = sequence.Candles[1];
        sequence = sequence.UpdateCandle(history with
        {
            Direction = CandleDirectionConstraint.Bearish, High = 81, IsOhlcExplicitlyModified = true
        });
        var library = new PatternPresetLibrary();
        var body = library.Items.Single(p => p.Name == "Body");
        library.Save(body with { Name = "Corps" });
        var custom = new PatternPreset(Guid.NewGuid(), "Demi-corps",
            new(Multiply, new(Preset, Reference: body.Id), new(Percent, Value: 50)));
        library.Save(custom);
        var comparison = new PatternComparison(history.Id, new(Preset, Reference: custom.Id),
            "≈", new(Close, FromN: true, Offset: 3), 0.125m);
        var leaf = new PatternRule(Guid.NewGuid(), comparison, []);
        var root = PatternRule.Group([PatternRule.Group([leaf]) with { UseOr = true, Negated = true }]);
        return new PatternDocument(1, "Exemple", PatternDocument.Link(sequence, root),
            library.Items.ToArray(), root, 1.25, 30, 60);
    }

    [Fact]
    public void RestartPreservesLinkedGraphPresetIdentityAndConfiguredPrices()
    {
        using var data = new TemporaryBinaryDataset();
        var original = Example();
        original.Save(new PatternDefinitionStore(data.DirectoryPath));
        Assert.False(File.Exists(Path.Combine(data.DirectoryPath, "price-action-workspaces.json")));
        var storage = new PatternDefinitionStore(data.DirectoryPath);
        var loaded = PatternDocument.Load(Assert.Single(storage.LoadAll()));
        Assert.Equal(original.Sequence.Id, loaded.Sequence.Id);
        Assert.Equal(original.Sequence.Candles.Select(c => c.Id), loaded.Sequence.Candles.Select(c => c.Id));
        Assert.Equal(original.Sequence.Candles[1].High, loaded.Sequence.Candles[1].High);
        Assert.Equal(CandleDirectionConstraint.Bearish, loaded.Sequence.Candles[1].Direction);
        Assert.Equal((1.25, 30d, 60d), (loaded.Zoom, loaded.OffsetX, loaded.OffsetY));
        Assert.Equal(original.Presets, loaded.Presets);
        Assert.Equal(original.Conditions.Comparisons(), loaded.Conditions.Comparisons());
        Assert.True(loaded.Conditions.Children[0].Negated && loaded.Conditions.Children[0].UseOr);
        var restored = loaded.Validate();
        var body = restored.Items.Single(p => p.Name == "Corps");
        Assert.True(restored.IsDefault(body.Id));
        restored.Restore(body.Id);
        Assert.Equal(5m, new PatternPreviewEvaluator(loaded.Sequence, restored)
            .Number(restored.Items.Single(p => p.Name == "Demi-corps").Expression, 0).Value);
        var copy = loaded.Duplicate("Copie");
        copy.Save(storage);
        Assert.NotEqual(loaded.Sequence.Id, copy.Sequence.Id);
        Assert.NotEqual(loaded.Conditions.Id, copy.Conditions.Id);
        Assert.Equal(copy.Sequence.Candles[1].Id, copy.Conditions.Comparisons().Single().CandleId);
        Assert.Equal(copy.Conditions.Leaves().Single().Id.ToString("D"),
            Assert.Single(copy.Sequence.Candles[1].FilterReferences!));
        Assert.Equal(2, storage.LoadAll().Count);
        Assert.Throws<InvalidDataException>(() => (copy with { Name = "exemple" }).Save(storage));
    }

    [Fact]
    public void ExistingPatternFileKeepsItsDefinitionsAndCategoriesWithoutLegacyActivation()
    {
        using var data = new TemporaryBinaryDataset();
        var original = Example();
        var storage = new PatternDefinitionStore(data.DirectoryPath);
        original.Save(storage);
        var id = original.Sequence.Id;
        var path = Path.Combine(data.DirectoryPath, "Patterns", "price-action-workspaces.json");
        var file = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        file["startupWorkspaceId"] = id;
        file["activeWorkspaceIds"] = new JsonArray(JsonValue.Create(id));
        file["patternCategories"] = new JsonObject { ["Test"] = new JsonArray(JsonValue.Create(id)) };
        File.WriteAllText(path, file.ToJsonString());

        var reopened = new PatternDefinitionStore(data.DirectoryPath);
        // Legacy activation fields activate nothing; a pattern without drawing is still usable as an indicator.
        Assert.Equal(id, reopened.LoadIndicator(id).Sequence.Id);
        var saved = PatternDocument.Load(Assert.Single(reopened.LoadAll()));
        (saved with { Name = "Renommé" }).Save(reopened);
        Assert.Equal(id, Assert.Single(reopened.LoadAll()).Id);
        Assert.Equal(id, Assert.Single(reopened.LoadPatternCategories()["Test"]));
        var updated = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.False(updated.ContainsKey("startupWorkspaceId"));
        Assert.False(updated.ContainsKey("activeWorkspaceIds"));
        Assert.True(reopened.Delete(id));
        Assert.Empty(reopened.LoadPatternCategories()["Test"]);
    }

    [Fact]
    public void DefinitionAndExecutionContractsExcludeLegacyIndicators()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.DeclaredOnly |
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance;
        string[] excluded = ["PriceActionWorkspacePersistence", "SavedPriceActionWorkspace",
            "IGraphIndicator", "ChartIndicatorCatalog", "IndicatorRegistry", "IPriceActionIndicator"];
        void Check(Type type)
        {
            Assert.DoesNotContain(type.Name, excluded);
            if (type.HasElementType) Check(type.GetElementType()!);
            Assert.NotEqual("BacktestApp.Indicators", type.Namespace);
            foreach (var argument in type.GetGenericArguments()) Check(argument);
        }
        foreach (var type in new[] { typeof(PatternDefinitionStore), typeof(PatternDocument),
                     typeof(PatternRectangleSession), typeof(PatternRectangleRuntime), typeof(PatternLibraryWindow),
                     typeof(PatternInstance), typeof(PatternChartIndicators), typeof(PatternIndicatorPicker) })
        {
            foreach (var field in type.GetFields(flags)) Check(field.FieldType);
            foreach (var method in type.GetMethods(flags).Cast<System.Reflection.MethodBase>().Concat(type.GetConstructors(flags)))
            {
                if (method is System.Reflection.MethodInfo info) Check(info.ReturnType);
                foreach (var parameter in method.GetParameters()) Check(parameter.ParameterType);
            }
        }
    }

    [Fact]
    public void InvalidDocumentsAreRejectedAndNeverSilentlyReplaced()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PatternDefinitionStore(data.DirectoryPath);
        var original = Example();
        original.Save(storage);
        var entry = Assert.Single(storage.LoadAll());
        var json = JsonNode.Parse(entry.Json)!.AsObject();
        json["version"] = 97;
        storage.Save(entry.Id, entry.Name, "", json.ToJsonString());
        Assert.Throws<InvalidDataException>(() => original.Save(storage));
        Assert.Equal(json.ToJsonString(), storage.LoadAll().Single().Json);
        var leaf = original.Conditions.Leaves().Single();
        var bad = leaf with { Comparison = leaf.Comparison! with { CandleId = Guid.NewGuid() } };
        Assert.Throws<InvalidDataException>(() =>
            (original with { Conditions = original.Conditions.Replace(bad) }).Validate());
        Assert.Throws<InvalidDataException>(() =>
            (original with { Conditions = PatternRule.Group([]) }).Validate());
        var missing = original.Presets.Where(p => p.Name != "Corps").ToArray();
        Assert.Throws<InvalidOperationException>(() => (original with { Presets = missing }).Validate());
    }

    [AvaloniaFact]
    public void ReopeningRestoresTheReferenceBeforeSolvingAndRejectsBrokenReferences()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PatternDefinitionStore(data.DirectoryPath);
        var builder = new PriceActionPatternBuilderCanvas { PatternStorage = storage };
        var window = new Window { Width = 900, Height = 600, Content = builder };
        void Click(Button b)
        {
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        void Load()
        {
            Click(builder.FindControl<Button>("PatternsButton")!);
            Click(Assert.Single(window.OwnedWindows).GetLogicalDescendants().OfType<Button>()
                .Single(b => Equals(b.Content, "Charger")));
        }
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var candle = Assert.Single(builder.Sequence.Candles);
            var rule = new PatternRule(Guid.NewGuid(),
                new(candle.Id, new(High), "==", new(Constant, Value: 90)), []);
            builder.ApplySettings(candle, PatternRule.Group([rule]));
            Assert.Equal(90m, builder.Sequence.Candles.Single().High);
            builder.FindControl<TextBox>("PatternName")!.Text = "Prix";
            Click(builder.FindControl<Button>("SavePatternButton")!);
            Load();
            Assert.Empty(window.OwnedWindows);
            Assert.Equal(70m, builder.ConfiguredCandle(candle.Id).High);
            Assert.Equal(90m, builder.Sequence.Candles.Single().High);
            var entry = Assert.Single(storage.LoadAll());
            storage.Save(entry.Id, entry.Name, "", entry.Json.Replace(rule.Id.ToString(), Guid.Empty.ToString()));
            var previous = builder.Sequence;
            Load();
            Assert.Single(window.OwnedWindows);
            Assert.Same(previous, builder.Sequence);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CategoriesSurviveRenameReloadAndCopyWithoutChangingPatternDefinitions()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PatternDefinitionStore(data.DirectoryPath);
        var current = Example() with { Name = "A" };
        current.Save(storage);
        var single = PatternDocument.New(current.Presets) with { Name = "B" };
        single.Save(storage);
        var before = storage.LoadAll().ToArray();
        var dialog = new PatternLibraryWindow(storage, () => current, () => false);
        T[] Find<T>() => dialog.GetLogicalDescendants().OfType<T>().ToArray();
        void Press(string label)
        {
            Find<Button>().Single(b => Equals(b.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var list = Find<ListBox>().Single();
            var filter = Find<ComboBox>().Single(c => Equals(c.SelectedItem, "Toutes les catégories"));
            var name = Find<TextBox>().Single(t => t.Watermark == "Nom de catégorie");
            name.Text = "  Retournement  ";
            Press("Créer une catégorie");
            Press("Classer la sélection");
            filter.SelectedItem = "Retournement";
            Assert.Contains("A   ·   4 bougies", Assert.IsType<PatternLibraryEntry>(Assert.Single(list.Items)).ToString());
            name.Text = "Reprise";
            Press("Renommer la catégorie filtrée");
            Assert.Equal(before, storage.LoadAll());
            Assert.Throws<InvalidOperationException>(() => storage.SavePatternCategory("reprise"));
            Assert.Throws<InvalidOperationException>(() => storage.SavePatternCategory(" "));
            Assert.Throws<InvalidOperationException>(() => storage.SavePatternCategory("Sans catégorie"));
            Press("Dupliquer");
            Assert.Equal(2, list.ItemCount);
            Press("Supprimer");
            Press("Confirmer");
            var reopened = new PatternDefinitionStore(data.DirectoryPath);
            Assert.Equal(current.Sequence.Id, Assert.Single(reopened.LoadPatternCategories()["Reprise"]));
            filter.SelectedItem = "Toutes les catégories";
            Find<CheckBox>().Single().IsChecked = true;
            Assert.Contains("B   ·   1 bougie", Assert.IsType<PatternLibraryEntry>(list.Items[0]).ToString());
            filter.SelectedItem = "Sans catégorie";
            Assert.Contains("B   ·   1 bougie", Assert.IsType<PatternLibraryEntry>(Assert.Single(list.Items)).ToString());
        }
        finally { dialog.Close(); }
    }

    [AvaloniaFact]
    public void ALoadedPattern_ChangedThenSaved_UpdatesTheSameDefinition()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PatternDefinitionStore(data.DirectoryPath);
        (PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = "Essai" }).Save(storage);
        var entry = Assert.Single(storage.LoadAll());
        var builder = new PriceActionPatternBuilderCanvas { PatternStorage = storage };
        var window = new Window { Width = 900, Height = 600, Content = builder };
        try
        {
            window.Show();
            builder.OpenDefinition(PatternDocument.Load(entry));
            builder.Test_SetPreviousCandleCount(2);
            builder.FindControl<Button>("SavePatternButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = Assert.Single(storage.LoadAll());
            Assert.Equal(entry.Id, saved.Id);
            Assert.Equal(2, PatternDocument.Load(saved).Sequence.PreviousCandleCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ToolbarSavesRenamesSwitchesDuplicatesAndDeletesInOneCanvas()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PatternDefinitionStore(data.DirectoryPath);
        var builder = new PriceActionPatternBuilderCanvas { PatternStorage = storage };
        var window = new Window { Width = 900, Height = 600, Content = builder };
        static void Click(Button b)
        {
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        void Toolbar(string name) => Click(builder.FindControl<Button>(name)!);
        PatternLibraryWindow Dialog() => Assert.IsType<PatternLibraryWindow>(Assert.Single(window.OwnedWindows));
        void Press(string label) => Click(Dialog().GetLogicalDescendants().OfType<Button>()
            .Single(b => Equals(b.Content, label)));
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var name = builder.FindControl<TextBox>("PatternName")!;
            builder.Test_SetPreviousCandleCount(2);
            var active = builder.Sequence.Id;
            name.Text = "Essai";
            builder.Test_SetNavigation(1.5, new Vector(150, 100));
            Toolbar("SavePatternButton");
            Assert.Equal(active, Assert.Single(storage.LoadAll()).Id);
            name.Text = "Renommé";
            Toolbar("SavePatternButton");
            Assert.Equal("Renommé", Assert.Single(storage.LoadAll()).Name);
            builder.Test_SetPreviousCandleCount(3);
            Toolbar("UndoPatternButton");
            Assert.Equal(2, builder.Sequence.PreviousCandleCount);
            Toolbar("RedoPatternButton");
            Assert.Equal(3, builder.Sequence.PreviousCandleCount);
            Toolbar("PatternsButton");
            Press("Nouveau");
            Press("Annuler");
            Press("Fermer");
            Assert.Equal(3, builder.Sequence.PreviousCandleCount);
            Toolbar("PatternsButton");
            Press("Nouveau");
            Press("Confirmer");
            Assert.Single(builder.Sequence.Candles);
            Assert.NotEqual(active, builder.Sequence.Id);
            Toolbar("PatternsButton");
            Press("Charger");
            Assert.Equal(active, builder.Sequence.Id);
            Assert.Equal("Renommé", name.Text);
            Assert.Equal(2, builder.Sequence.PreviousCandleCount);
            Assert.Equal(1.5, builder.Test_Zoom);
            Assert.Equal(new Vector(150, 100), builder.Test_Offset);
            Assert.False(builder.FindControl<Button>("UndoPatternButton")!.IsEnabled);
            Toolbar("PatternsButton");
            Press("Dupliquer");
            Assert.Equal(2, storage.LoadAll().Count);
            Press("Charger");
            Assert.NotEqual(active, builder.Sequence.Id);
            Toolbar("PatternsButton");
            Press("Supprimer");
            Press("Confirmer");
            Press("Fermer");
            Assert.Equal(active, Assert.Single(storage.LoadAll()).Id);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }
}
