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
    public async Task Import_Button_Detects_Mbp10_Preserves_Depth_And_Creates_A_Selectable_Dataset()
    {
        using var data = new TemporaryBinaryDataset();
        string sourceDirectory = data.PathFor("mbp-folder");
        Directory.CreateDirectory(sourceDirectory);
        string emptyLevel =
            "{\"bid_px\":null,\"ask_px\":null,\"bid_sz\":0,\"ask_sz\":0,\"bid_ct\":0,\"ask_ct\":0}";
        string levels = string.Join(',', Enumerable.Repeat(emptyLevel, 10));
        File.WriteAllText(
            Path.Combine(sourceDirectory, "glbx-mdp3-20261029.mbp-10.json"),
            "{\"ts_recv\":\"2026-10-29T00:00:01Z\",\"hd\":{" +
            "\"ts_event\":\"2026-10-29T00:00:01Z\",\"rtype\":10,\"publisher_id\":1," +
            "\"instrument_id\":261401},\"action\":\"T\",\"side\":\"N\",\"depth\":0," +
            "\"price\":\"29675.000000000\",\"size\":2,\"flags\":0,\"ts_in_delta\":0," +
            $"\"sequence\":1,\"levels\":[{levels}],\"symbol\":\"NQZ6\"}}");
        var window = new JsonImportWindow(data.PathFor("datasets"), sourceDirectory);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.FindControl<NumericUpDown>("IntervalValueInput")!.IsEnabled);
            Button import = window.FindControl<Button>("ImportButton")!;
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
            Assert.Equal("mbp-10", imported.Manifest.SourceSchema);
            Assert.Equal("1s", imported.Manifest.BaseIntervalSlug);
            string mbpPath = Assert.Single(imported.Mbp10BinaryFilePaths);
            using var reader = new Mbp10BinaryReader(mbpPath);
            Assert.Equal(10, reader.Read(0).Levels.Count);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Import_Button_Detects_Mbo_Preserves_Events_And_Creates_A_Selectable_Dataset()
    {
        using var data = new TemporaryBinaryDataset();
        string sourceDirectory = data.PathFor("mbo-folder");
        Directory.CreateDirectory(sourceDirectory);
        string source = Path.Combine(sourceDirectory, "xnas-itch-20220610.mbo.json");
        File.WriteAllText(
            source,
            "{\"ts_recv\":\"1654864201100858345\",\"hd\":{" +
            "\"ts_event\":\"1654864201100846675\",\"rtype\":160,\"publisher_id\":2," +
            "\"instrument_id\":10888},\"action\":\"T\",\"side\":\"A\"," +
            "\"price\":\"265760000000\",\"size\":14,\"channel_id\":0," +
            "\"order_id\":\"0\",\"flags\":0,\"ts_in_delta\":11670," +
            "\"sequence\":11404021,\"symbol\":\"MSFT\"}");
        File.WriteAllText(
            Path.Combine(sourceDirectory, "metadata.json"),
            "{\"query\":{\"schema\":\"mbo\",\"limit\":1}}");
        var window = new JsonImportWindow(data.PathFor("datasets"), sourceDirectory);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.FindControl<NumericUpDown>("IntervalValueInput")!.IsEnabled);
            Button import = window.FindControl<Button>("ImportButton")!;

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
            Assert.Equal("mbo", imported.Manifest.SourceSchema);
            Assert.True(imported.Manifest.IsPartial);
            Assert.Equal("1s", imported.Manifest.BaseIntervalSlug);
            string mboPath = Assert.Single(imported.MboBinaryFilePaths);
            using var reader = new MboBinaryReader(mboPath);
            Assert.Equal(1, reader.Count);
            Assert.Equal("MSFT", reader.Read(0).Symbol);
            Assert.Contains(
                "partial",
                window.FindControl<TextBlock>("StatusText")!.Text!,
                StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            window.Close();
        }
    }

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
