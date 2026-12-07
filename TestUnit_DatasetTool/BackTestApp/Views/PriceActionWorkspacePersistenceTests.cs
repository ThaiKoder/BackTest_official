using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class PriceActionWorkspacePersistenceTests
{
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

    private static PriceActionConfigurationStore CreateStore()
    {
        PriceActionCatalogEntry entry = PriceActionWorkspaceCatalog.CreateDefault()
            .Single(item => item.Id == "candle.doji.standard.v1");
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
