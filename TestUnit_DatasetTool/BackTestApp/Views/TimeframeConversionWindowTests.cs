using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Views;
using DatasetTool;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Views;

[Collection(CandleChartTestCollection.Name)]
public sealed class TimeframeConversionWindowTests
{
    [AvaloniaFact]
    public async Task Json_Import_Button_Converts_The_Selected_File_Without_Modifying_It()
    {
        using var data = new TemporaryBinaryDataset();
        string sourceDirectory = data.PathFor("outside-folder");
        Directory.CreateDirectory(sourceDirectory);
        string source = Path.Combine(sourceDirectory, "glbx-mdp3-20240101.ohlcv-1s.json");
        const string original = "{\"hd\":{\"ts_event\":\"2024-01-01T00:00:00Z\"},\"open\":100,\"high\":110,\"low\":90,\"close\":105,\"volume\":10}";
        File.WriteAllText(source, original);
        var window = new JsonImportWindow(data.PathFor("datasets"), sourceDirectory);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Button import = Assert.Single(
                window.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "ImportButton");
            import.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, import));
            for (int attempt = 0;
                 attempt < 100 && LocalDatasetCatalog.List(data.PathFor("datasets")).Count == 0;
                 attempt++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }

            LocalDatasetInfo imported = Assert.Single(
                LocalDatasetCatalog.List(data.PathFor("datasets")));
            Assert.Equal("outside-folder", imported.Manifest.Name);
            Assert.Equal("1s", imported.Manifest.BaseIntervalSlug);
            Assert.Equal(original, File.ReadAllText(source));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Convert_Button_Generates_All_Checked_Timeframes()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 10);
        var window = new TimeframeConversionWindow(data.DirectoryPath);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Button convert = Assert.Single(
                window.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "ConvertButton");

            convert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, convert));
            string outputRoot = data.PathFor("timeframes");
            for (int attempt = 0;
                 attempt < 100 && !File.Exists(Path.Combine(outputRoot, "1h", "_index.bin"));
                 attempt++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.True(File.Exists(Path.Combine(outputRoot, "3m", "_index.bin")));
            Assert.True(File.Exists(Path.Combine(outputRoot, "5m", "_index.bin")));
            Assert.True(File.Exists(Path.Combine(outputRoot, "15m", "_index.bin")));
            Assert.True(File.Exists(Path.Combine(outputRoot, "1h", "_index.bin")));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Dialog_Builds_Default_Timeframes_Dynamically()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 10);
        var window = new TimeframeConversionWindow(data.DirectoryPath);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            CheckBox[] choices = window.GetVisualDescendants()
                .OfType<CheckBox>()
                .Where(choice => choice.Name?.StartsWith("ConvertTimeframe_") == true)
                .ToArray();
            Assert.Equal(4, choices.Length);
            Assert.All(choices, choice => Assert.True(choice.IsChecked));

            Button convert = Assert.Single(
                window.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "ConvertButton");
            Assert.True(convert.IsEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Dialog_Adds_And_Converts_An_Arbitrary_Minute_Timeframe()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 20);
        var window = new TimeframeConversionWindow(data.DirectoryPath);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            NumericUpDown input = Assert.Single(
                window.GetVisualDescendants().OfType<NumericUpDown>(),
                control => control.Name == "MinutesInput");
            Button add = Assert.Single(
                window.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "AddTimeframeButton");
            input.Value = 7;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, add));
            Dispatcher.UIThread.RunJobs();

            CheckBox custom = Assert.Single(
                window.GetVisualDescendants().OfType<CheckBox>(),
                choice => choice.Name == "ConvertTimeframe_7");
            Assert.True(custom.IsChecked);

            Button convert = Assert.Single(
                window.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "ConvertButton");
            convert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, convert));
            string indexPath = data.PathFor("timeframes/7m/_index.bin");
            for (int attempt = 0; attempt < 100 && !File.Exists(indexPath); attempt++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.True(File.Exists(indexPath));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Dialog_Deletes_Selected_Cache_But_Protects_The_Active_Timeframe()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 20);
        BinaryTimeframeConverter.Convert(
            data.DirectoryPath,
            data.PathFor("timeframes"),
            [7, 13]);
        var window = new TimeframeConversionWindow(data.DirectoryPath, "7m");

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            CheckBox active = Assert.Single(
                window.GetVisualDescendants().OfType<CheckBox>(),
                choice => choice.Name == "CacheTimeframe_7");
            CheckBox removable = Assert.Single(
                window.GetVisualDescendants().OfType<CheckBox>(),
                choice => choice.Name == "CacheTimeframe_13");
            Assert.False(active.IsEnabled);
            Assert.True(removable.IsEnabled);
            removable.IsChecked = true;

            Button delete = Assert.Single(
                window.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "DeleteCachesButton");
            delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, delete));
            Assert.Equal("Confirm deletion", delete.Content);
            Assert.True(Directory.Exists(data.PathFor("timeframes/13m")));

            delete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, delete));
            Dispatcher.UIThread.RunJobs();

            Assert.True(Directory.Exists(data.PathFor("timeframes/7m")));
            Assert.False(Directory.Exists(data.PathFor("timeframes/13m")));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Dialog_Disables_Conversion_When_Source_Index_Is_Missing()
    {
        using var data = new TemporaryBinaryDataset();
        var window = new TimeframeConversionWindow(data.DirectoryPath);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Button convert = Assert.Single(
                window.GetVisualDescendants().OfType<Button>(),
                button => button.Name == "ConvertButton");
            Assert.False(convert.IsEnabled);
        }
        finally
        {
            window.Close();
        }
    }
}
