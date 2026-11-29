using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Views;

[Collection(CandleChartTestCollection.Name)]
public sealed class TimeframeConversionWindowTests
{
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
    public void Dialog_Offers_All_Supported_Timeframes_And_MultiSelection()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 10);
        var window = new TimeframeConversionWindow(data.DirectoryPath);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            CheckBox[] choices = window.GetVisualDescendants().OfType<CheckBox>().ToArray();
            Assert.Equal(9, choices.Length);
            Assert.Equal(4, choices.Count(choice => choice.IsChecked == true));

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
