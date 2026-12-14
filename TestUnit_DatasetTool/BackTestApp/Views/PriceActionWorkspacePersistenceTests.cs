using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using System.Text.Json.Nodes;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class PriceActionWorkspacePersistenceTests
{
    [Fact]
    public void Document_RoundTrip_PreservesVisualLayout_AndMigratesSchemaOne()
    {
        PriceActionConfigurationStore store = CreateStore();
        PriceActionWorkspaceConfiguration node = Assert.Single(store.Items);
        store.UpdateVisual(node.Id, new PriceActionNodeVisual(321, 654, 280, true, 7));
        IReadOnlyList<PriceActionCatalogEntry> catalog =
            PriceActionWorkspaceCatalog.CreateDefault();

        string json = PriceActionWorkspaceDocumentSerializer.Export(store, catalog);
        var restored = new PriceActionConfigurationStore();
        PriceActionWorkspaceDocument document = PriceActionWorkspaceDocumentSerializer.Import(
            json, restored, catalog);

        Assert.Equal(3, document.SchemaVersion);
        Assert.Equal(new PriceActionNodeVisual(321, 654, 280, true, 7),
            Assert.Single(restored.Items).Visual);

        foreach (int schemaVersion in new[] { 1, 2 })
        {
            JsonObject legacy = JsonNode.Parse(json)!.AsObject();
            legacy["schemaVersion"] = schemaVersion;
            legacy["nodes"]!.AsArray()[0]!.AsObject().Remove("visual");
            string legacyJson = legacy.ToJsonString();
            var migrated = new PriceActionConfigurationStore();
            PriceActionWorkspaceDocumentSerializer.Import(legacyJson, migrated, catalog);

            Assert.NotNull(Assert.Single(migrated.Items).Visual);
        }
    }

    [Fact]
    public void Library_Persists_Updates_Selects_And_Deletes_Workspaces()
    {
        using var data = new TemporaryBinaryDataset();
        string directory = Path.Combine(data.DirectoryPath, "price-action-library");
        PriceActionConfigurationStore store = CreateStore();
        IReadOnlyList<PriceActionCatalogEntry> catalog =
            PriceActionWorkspaceCatalog.CreateDefault();
        string json = PriceActionWorkspaceDocumentSerializer.Export(
            store,
            catalog,
            "My structure",
            "HH configuration");

        var persistence = new PriceActionWorkspacePersistence(directory);
        SavedPriceActionWorkspace saved = persistence.Save(
            store.DocumentId,
            store.DocumentName,
            store.DocumentDescription,
            json);
        var reloaded = new PriceActionWorkspacePersistence(directory);

        Assert.Equal(saved, Assert.Single(reloaded.LoadAll()));
        Assert.Equal(saved.Id, reloaded.LoadStartup()!.Id);
        string libraryPath = Path.Combine(directory, "price-action-workspaces.json");
        JsonObject legacyLibrary = JsonNode.Parse(File.ReadAllText(libraryPath))!.AsObject();
        legacyLibrary.Remove("activeWorkspaceIds");
        File.WriteAllText(libraryPath, legacyLibrary.ToJsonString());
        Assert.Equal(saved.Id, Assert.Single(reloaded.LoadActive()).Id);

        string updatedJson = PriceActionWorkspaceDocumentSerializer.Export(
            store,
            catalog,
            "My updated structure",
            "Updated");
        reloaded.Save(
            store.DocumentId,
            store.DocumentName,
            store.DocumentDescription,
            updatedJson);

        SavedPriceActionWorkspace updated = Assert.Single(reloaded.LoadAll());
        Assert.Equal("My updated structure", updated.Name);
        Assert.Equal(updatedJson, updated.Json);
        Assert.True(reloaded.Delete(updated.Id));
        Assert.Empty(reloaded.LoadAll());
        Assert.Null(reloaded.LoadStartup());
    }

    [AvaloniaFact]
    public void Saved_Workspace_Loads_At_Startup_And_Can_Be_Deleted_From_Indicators()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 30);
        string directory = Path.Combine(data.DirectoryPath, "price-action-library");
        PriceActionConfigurationStore source = CreateStore();
        string json = PriceActionWorkspaceDocumentSerializer.Export(
            source,
            PriceActionWorkspaceCatalog.CreateDefault(),
            "Startup HH",
            "Loaded automatically");
        var persistence = new PriceActionWorkspacePersistence(directory);
        SavedPriceActionWorkspace saved = persistence.Save(
            source.DocumentId,
            source.DocumentName,
            source.DocumentDescription,
            json);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath, null, directory);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Single(window.Test_PriceActionConfigurations.Items);
            Assert.Equal("Startup HH", window.Test_PriceActionConfigurations.DocumentName);
            Assert.Equal(1, window.FindControl<ActiveIndicatorListControl>(
                "ChartActiveIndicators")!.Test_ItemCount);
            Assert.Equal(saved.Id, Assert.Single(
                window.Test_SavedPriceActionWorkspaces).Id);

            window.Test_OpenPriceActionManager();
            Dispatcher.UIThread.RunJobs();
            window.Test_PriceActionManager!.FindControl<TextBox>(
                "WorkspaceNameBox")!.Text = "Renamed startup indicator";
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(
                "Renamed startup indicator",
                window.FindControl<ActiveIndicatorListControl>(
                    "ChartActiveIndicators")!.Test_ItemNames);

            window.Test_DeleteSavedPriceActionWorkspace(saved.Id);
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(window.Test_SavedPriceActionWorkspaces);
            Assert.Empty(window.Test_PriceActionConfigurations.Items);
            Assert.Equal(0, window.FindControl<ActiveIndicatorListControl>(
                "ChartActiveIndicators")!.Test_ItemCount);
            Assert.Null(persistence.LoadStartup());
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Studio_Save_Is_Durable_And_Reset_Clears_Only_The_Startup_Configuration()
    {
        using var data = new TemporaryBinaryDataset();
        string directory = Path.Combine(data.DirectoryPath, "price-action-library");
        var persistence = new PriceActionWorkspacePersistence(directory);
        PriceActionConfigurationStore store = CreateStore();
        var manager = new PriceActionManagerWindow(store, persistence: persistence);

        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            manager.FindControl<TextBox>("WorkspaceNameBox")!.Text = "Saved HH";
            manager.FindControl<Button>("SaveWorkspaceButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Saved HH", Assert.Single(persistence.LoadAll()).Name);
            Assert.NotNull(persistence.LoadStartup());
            Assert.NotNull(store.SavedDocumentJson);

            Guid firstId = Assert.Single(persistence.LoadAll()).Id;
            manager.FindControl<TextBox>("WorkspaceNameBox")!.Text = "Second combination";
            manager.FindControl<Button>("SaveWorkspaceAsNewButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            SavedPriceActionWorkspace[] saved = persistence.LoadAll().ToArray();
            Assert.Equal(2, saved.Length);
            Assert.Contains(saved, item => item.Id == firstId && item.Name == "Saved HH");
            SavedPriceActionWorkspace second = Assert.Single(saved, item =>
                item.Name == "Second combination");
            Assert.NotEqual(firstId, second.Id);
            Assert.Equal(second.Id, persistence.LoadStartup()!.Id);

            manager.FindControl<Button>("ResetWorkspaceButton")!.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(store.Items);
            Assert.Null(store.SavedDocumentJson);
            Assert.Null(persistence.LoadStartup());
            Assert.Equal(2, persistence.LoadAll().Count);
        }
        finally
        {
            manager.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void RetiredComponentDoesNotBlockOtherGraphsOrRewriteSavedDocuments(bool retiredAtStartup)
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 30);
        string directory = Path.Combine(data.DirectoryPath, "price-action-library");
        var persistence = new PriceActionWorkspacePersistence(directory);
        var valid = SaveWorkspace(persistence, CreateStore(), "Active");
        var original = SaveWorkspace(persistence, CreateStore(), "Legacy");
        var legacy = persistence.Save(original.Id, original.Name, original.Description,
            original.Json.Replace("regime.compression.standard.v1", "pattern.retired.v1"));
        if (!retiredAtStartup) persistence.SelectStartup(valid.Id);
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;
        try
        {
            window = new MainWindow(data.DirectoryPath, null, directory);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(valid.Id, Assert.Single(window.Test_SelectedPriceActionWorkspaceIds));
            Assert.Equal("Active", Assert.Single(window.FindControl<ActiveIndicatorListControl>(
                "ChartActiveIndicators")!.Test_ItemNames));
            Assert.Equal(legacy, persistence.LoadAll().Single(item => item.Id == legacy.Id));
            persistence.SetActive(legacy.Id, false);
            Assert.Throws<System.Text.Json.JsonException>(() =>
                window.Test_SetSavedPriceActionWorkspaceSelected(legacy.Id, true));
            Assert.Equal(valid.Id, Assert.Single(persistence.LoadActive()).Id);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    [AvaloniaFact]
    public void Multiple_Saved_Workspaces_Can_Be_Selected_And_Restored_Together()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 30);
        string directory = Path.Combine(data.DirectoryPath, "price-action-library");
        var persistence = new PriceActionWorkspacePersistence(directory);
        SavedPriceActionWorkspace first = SaveWorkspace(
            persistence,
            CreateStore(),
            "First combination");
        SavedPriceActionWorkspace second = SaveWorkspace(
            persistence,
            CreateStore(),
            "Second combination");
        CandleChartControl.Test_SetDefaultDataDirectory(data.DirectoryPath);
        MainWindow? window = null;

        try
        {
            window = new MainWindow(data.DirectoryPath, null, directory);
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, window.Test_SelectedPriceActionWorkspaceIds.Count);
            Assert.Equal(
                ["First combination", "Second combination"],
                window.FindControl<ActiveIndicatorListControl>(
                    "ChartActiveIndicators")!.Test_ItemNames.Order().ToArray());

            window.Test_SetSavedPriceActionWorkspaceSelected(first.Id, false);
            Dispatcher.UIThread.RunJobs();

            Assert.DoesNotContain(first.Id, window.Test_SelectedPriceActionWorkspaceIds);
            Assert.Contains(second.Id, window.Test_SelectedPriceActionWorkspaceIds);
            Assert.Equal(
                ["Second combination"],
                window.FindControl<ActiveIndicatorListControl>(
                    "ChartActiveIndicators")!.Test_ItemNames);
            Assert.Equal(second.Id, Assert.Single(persistence.LoadActive()).Id);
        }
        finally
        {
            window?.Close();
            CandleChartControl.Test_SetDefaultDataDirectory(null);
        }
    }

    private static SavedPriceActionWorkspace SaveWorkspace(
        PriceActionWorkspacePersistence persistence,
        PriceActionConfigurationStore store,
        string name)
    {
        string json = PriceActionWorkspaceDocumentSerializer.Export(
            store,
            PriceActionWorkspaceCatalog.CreateDefault(),
            name,
            string.Empty);
        return persistence.Save(
            store.DocumentId,
            store.DocumentName,
            store.DocumentDescription,
            json);
    }

    private static PriceActionConfigurationStore CreateStore()
    {
        PriceActionCatalogEntry entry = PriceActionWorkspaceCatalog.CreateDefault()
            .Single(item => item.Id == "regime.compression.standard.v1");
        var store = new PriceActionConfigurationStore();
        store.Add(
            entry,
            entry.Parameters.ToDictionary(
                parameter => parameter.Key,
                parameter => parameter.DefaultValue,
                StringComparer.Ordinal),
            entry.DefaultDisplay);
        return store;
    }
}
