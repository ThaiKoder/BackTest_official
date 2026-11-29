using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DatasetTool;
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace BacktestApp.Views;

public partial class JsonImportWindow : Window
{
    private readonly string _datasetsRootDirectory;
    private CancellationTokenSource? _cancellation;
    private bool _isImporting;

    public JsonImportWindow() : this(Path.Combine("data", "datasets")) { }

    internal JsonImportWindow(string datasetsRootDirectory, string? selectedPath = null)
    {
        _datasetsRootDirectory = Path.GetFullPath(datasetsRootDirectory);
        InitializeComponent();
        if (!string.IsNullOrWhiteSpace(selectedPath))
            SelectDirectory(selectedPath);
    }

    private async void Browse_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select the OHLCV JSON folder",
            AllowMultiple = false
        });
        string? path = folders.SingleOrDefault()?.TryGetLocalPath();
        if (path is not null)
            SelectDirectory(path);
    }

    private void SelectDirectory(string path)
    {
        SourcePathTextBox.Text = Path.GetFullPath(path);
        if (string.IsNullOrWhiteSpace(DatasetNameTextBox.Text))
            DatasetNameTextBox.Text = new DirectoryInfo(path).Name;
        ImportButton.IsEnabled = Directory.Exists(path);
        if (JsonDatasetImporter.TryDetectDirectoryInterval(path, out CandleIntervalSpec interval))
            SetInterval(interval);
        StatusText.Text = ImportButton.IsEnabled
            ? "The interval was detected from the candle filenames. Verify it, then import."
            : "The selected folder does not exist.";
    }

    private void SetInterval(CandleIntervalSpec interval)
    {
        if (interval.Seconds % 3_600 == 0)
        {
            IntervalUnitSelector.SelectedIndex = 2;
            IntervalValueInput.Value = interval.Seconds / 3_600;
        }
        else if (interval.Seconds % 60 == 0)
        {
            IntervalUnitSelector.SelectedIndex = 1;
            IntervalValueInput.Value = interval.Seconds / 60;
        }
        else
        {
            IntervalUnitSelector.SelectedIndex = 0;
            IntervalValueInput.Value = interval.Seconds;
        }
    }

    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string path = SourcePathTextBox.Text ?? string.Empty;
            string name = DatasetNameTextBox.Text?.Trim() ?? string.Empty;
            if (!Directory.Exists(path))
                throw new DirectoryNotFoundException("Select an existing JSON source folder.");
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("Enter a dataset name.");

            int value = decimal.ToInt32(IntervalValueInput.Value ?? 1);
            int multiplier = int.Parse(((ComboBoxItem)IntervalUnitSelector.SelectedItem!).Tag!.ToString()!);
            CandleIntervalSpec interval = CandleIntervalSpec.Create(checked(value * multiplier));

            SetImportState(true);
            _cancellation = new CancellationTokenSource();
            StatusText.Text = $"Converting the {Path.GetFileName(path)} folder to {interval.Slug} binary data...";
            JsonDatasetImportResult result = await JsonDatasetImporter.ImportDirectoryAsync(
                path, _datasetsRootDirectory, name, interval, _cancellation.Token);
            StatusText.Text = $"Imported {result.Manifest.CandleCount:N0} candles from {result.Manifest.SourceFileCount:N0} files. The dataset is ready to select.";
            StatusText.Foreground = FindBrush("Color.Positive", Brushes.LightGreen);
            ImportProgressBar.IsIndeterminate = false;
            ImportProgressBar.Value = 100;
            ImportButton.IsEnabled = false;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Import cancelled. No partial dataset was kept.";
        }
        catch (Exception exception)
        {
            StatusText.Text = $"Import failed: {exception.Message}";
            StatusText.Foreground = FindBrush("Color.Negative", Brushes.IndianRed);
        }
        finally
        {
            _cancellation?.Dispose();
            _cancellation = null;
            SetImportState(false);
        }
    }

    private void SetImportState(bool importing)
    {
        _isImporting = importing;
        BrowseButton.IsEnabled = !importing;
        DatasetNameTextBox.IsEnabled = !importing;
        IntervalValueInput.IsEnabled = !importing;
        IntervalUnitSelector.IsEnabled = !importing;
        ImportButton.IsEnabled = !importing && Directory.Exists(SourcePathTextBox.Text);
        CancelButton.Content = importing ? "Cancel" : "Close";
        ImportProgressBar.IsIndeterminate = importing;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (_isImporting)
            _cancellation?.Cancel();
        else
            Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_isImporting)
        {
            e.Cancel = true;
            _cancellation?.Cancel();
        }
        base.OnClosing(e);
    }

    private IBrush FindBrush(string key, IBrush fallback)
        => (IBrush?)this.FindResource(key) ?? fallback;
}
