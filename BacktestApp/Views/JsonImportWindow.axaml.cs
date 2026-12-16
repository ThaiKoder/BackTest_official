using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BacktestApp.Windowing;
using DatasetTool;
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace BacktestApp.Views;

public partial class JsonImportWindow : PopupWindow
{
    internal const string OfficialMbp10SourceDirectory =
        @"D:\main\Documents\Dev\Data\ftp\ftp";

    private readonly string _datasetsRootDirectory;
    private CancellationTokenSource? _cancellation;
    private bool _isImporting;
    private bool _closeAfterImport;
    private MarketDataSourceKind? _sourceKind;
    private Mbp10SourceAnalysis? _mbp10Analysis;
    private TradesSourceAnalysis? _tradesAnalysis;

    public JsonImportWindow() : this(
        Path.Combine("data", "datasets"),
        Directory.Exists(OfficialMbp10SourceDirectory)
            ? OfficialMbp10SourceDirectory
            : null)
    { }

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
            Title = "Select an OHLCV, MBO, MBP-10, or trades JSON folder",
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
        _sourceKind = null;
        _mbp10Analysis = null;
        _tradesAnalysis = null;
        if (LocalMarketDataImporter.TryDetectSource(
                path,
                out MarketDataSourceKind kind,
                out CandleIntervalSpec interval))
        {
            _sourceKind = kind;
            SetInterval(interval);
            if (kind == MarketDataSourceKind.Mbp10Json)
            {
                try
                {
                    _mbp10Analysis = Mbp10DatasetImporter.AnalyzeSource(path);
                    if (string.Equals(
                            Path.GetFullPath(path),
                            Path.GetFullPath(OfficialMbp10SourceDirectory),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        DatasetNameTextBox.Text = "NQ MBP-10 officiel";
                    }
                }
                catch (Exception exception) when (
                    exception is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    StatusText.Text = $"MBP-10 source analysis failed: {exception.Message}";
                }
            }
            else if (kind == MarketDataSourceKind.TradesJson)
            {
                try
                {
                    _tradesAnalysis = TradesDatasetImporter.AnalyzeSource(path);
                }
                catch (Exception exception) when (
                    exception is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    StatusText.Text = $"Trades source analysis failed: {exception.Message}";
                }
            }
        }

        bool detected = _sourceKind.HasValue;
        ImportButton.IsEnabled = CanImportSelectedSource();
        IntervalValueInput.IsEnabled = detected && _sourceKind == MarketDataSourceKind.OhlcvJson;
        IntervalUnitSelector.IsEnabled = IntervalValueInput.IsEnabled;
        StatusText.Text = _sourceKind switch
        {
            MarketDataSourceKind.MboJson =>
                "MBO JSON detected. Every event will be preserved; trades will also create 1-second chart candles.",
            MarketDataSourceKind.Mbp10Json =>
                _mbp10Analysis is null
                    ? StatusText.Text
                    : $"MBP-10 detected: {_mbp10Analysis.ImportableFilePaths.Count} complete file(s) " +
                      $"of {_mbp10Analysis.ExpectedFileCount} ready. " +
                      $"{_mbp10Analysis.IncompleteFileNames.Count} incomplete and " +
                      $"{_mbp10Analysis.MissingFileNames.Count} missing file(s) will be ignored. " +
                      "All ten levels will be preserved and trades will create 1-second candles.",
            MarketDataSourceKind.TradesJson =>
                _tradesAnalysis is null
                    ? StatusText.Text
                    : $"Trades detected: {_tradesAnalysis.ImportableFilePaths.Count} complete file(s) " +
                      $"of {_tradesAnalysis.ExpectedFileCount} ready. " +
                      $"{_tradesAnalysis.IncompleteFileNames.Count} incomplete and " +
                      $"{_tradesAnalysis.MissingFileNames.Count} missing file(s) will be ignored. " +
                      "Every trade will be preserved and will create 1-second candles." +
                      (_tradesAnalysis.Warnings.Count > 0
                          ? " " + string.Join(" ", _tradesAnalysis.Warnings)
                          : string.Empty),
            MarketDataSourceKind.OhlcvJson =>
                "OHLCV JSON detected. Verify the interval, then import.",
            _ when Directory.Exists(path) =>
                "No supported OHLCV, MBO, MBP-10, or trades JSON source was detected, or formats are mixed.",
            _ => "The selected folder does not exist."
        };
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
                throw new DirectoryNotFoundException("Select an existing market data folder.");
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("Enter a dataset name.");
            if (!_sourceKind.HasValue)
                throw new InvalidDataException(
                    "Select a supported OHLCV, MBO, MBP-10, or trades JSON folder.");

            int value = decimal.ToInt32(IntervalValueInput.Value ?? 1);
            int multiplier = int.Parse(((ComboBoxItem)IntervalUnitSelector.SelectedItem!).Tag!.ToString()!);
            CandleIntervalSpec interval = CandleIntervalSpec.Create(checked(value * multiplier));

            SetImportState(true);
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
            CancellationToken importToken = _cancellation.Token;
            StatusText.Text = _sourceKind switch
            {
                MarketDataSourceKind.MboJson =>
                    $"Preserving MBO events and creating 1-second candles from {Path.GetFileName(path)}...",
                MarketDataSourceKind.Mbp10Json =>
                    $"Preserving MBP-10 depth and creating 1-second candles from {Path.GetFileName(path)}...",
                MarketDataSourceKind.TradesJson =>
                    $"Preserving trades and creating 1-second candles from {Path.GetFileName(path)}...",
                _ => $"Converting the {Path.GetFileName(path)} folder to {interval.Slug} binary data..."
            };
            string progressLabel = _sourceKind == MarketDataSourceKind.TradesJson ? "Trades" : "MBP-10";
            IProgress<MarketDataImportProgress>? progress =
                _sourceKind is MarketDataSourceKind.Mbp10Json or MarketDataSourceKind.TradesJson
                    ? new Progress<MarketDataImportProgress>(value =>
                    {
                        ImportProgressBar.IsIndeterminate = false;
                        ImportProgressBar.Value = value.Percent;
                        StatusText.Text =
                            $"{progressLabel} {value.Percent}% · file {value.FileNumber}/{value.FileCount} · " +
                            $"{Path.GetFileName(value.FileName)}";
                    })
                    : null;
            JsonDatasetImportResult result = await RunAsyncInBackground(_ =>
                LocalMarketDataImporter.ImportDirectoryAsync(
                    path,
                    _datasetsRootDirectory,
                    name,
                    interval,
                    importToken,
                    progress));
            StatusText.Text = result.Manifest.SourceSchema switch
            {
                "mbo" => $"Imported {result.Manifest.MboEventCount:N0} MBO events and " +
                         $"{result.Manifest.CandleCount:N0} one-second candles. " +
                         (result.Manifest.IsPartial
                             ? $"Source partial: {result.Manifest.ImportWarnings?.FirstOrDefault() ?? "completeness could not be verified"}"
                             : "The dataset is ready to select."),
                "mbp-10" => $"Imported {result.Manifest.Mbp10EventCount:N0} MBP-10 events and " +
                            $"{result.Manifest.CandleCount:N0} one-second candles" +
                            (result.Manifest.IsPartial ? " from the complete source records (partial source)." : ".") +
                            " The dataset is ready to select.",
                "trades" => $"Imported {result.Manifest.TradesEventCount:N0} trades and " +
                            $"{result.Manifest.CandleCount:N0} one-second candles" +
                            (result.Manifest.IsPartial ? " from the complete source records (partial source)." : ".") +
                            " The dataset is ready to select.",
                _ => $"Imported {result.Manifest.CandleCount:N0} candles from " +
                     $"{result.Manifest.SourceFileCount:N0} files. The dataset is ready to select."
            };
            StatusText.Foreground = result.Manifest.IsPartial
                ? FindBrush("Color.Warning", Brushes.Orange)
                : FindBrush("Color.Positive", Brushes.LightGreen);
            ImportProgressBar.IsIndeterminate = false;
            ImportProgressBar.Value = 100;
            ImportButton.IsEnabled = false;
        }
        catch (OperationCanceledException)
        {
            if (!IsLifetimeEnded)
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
            if (_closeAfterImport && !IsLifetimeEnded)
                Close();
        }
    }

    private void SetImportState(bool importing)
    {
        _isImporting = importing;
        BrowseButton.IsEnabled = !importing;
        DatasetNameTextBox.IsEnabled = !importing;
        bool canEditInterval = !importing && _sourceKind == MarketDataSourceKind.OhlcvJson;
        IntervalValueInput.IsEnabled = canEditInterval;
        IntervalUnitSelector.IsEnabled = canEditInterval;
        ImportButton.IsEnabled = !importing && CanImportSelectedSource();
        CancelButton.Content = importing ? "Cancel" : "Close";
        ImportProgressBar.IsIndeterminate = importing;
    }

    private bool CanImportSelectedSource()
        => _sourceKind.HasValue &&
           _sourceKind switch
           {
               MarketDataSourceKind.Mbp10Json => _mbp10Analysis?.ImportableFilePaths.Count > 0,
               MarketDataSourceKind.TradesJson => _tradesAnalysis?.ImportableFilePaths.Count > 0,
               _ => true
           };

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (_isImporting)
            _cancellation?.Cancel();
        else
            Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // The importer deletes its partial output when cancelled: let it finish
        // cleaning up, then close automatically.
        if (_isImporting)
        {
            e.Cancel = true;
            _closeAfterImport = true;
            _cancellation?.Cancel();
        }
        base.OnClosing(e);
    }

    private IBrush FindBrush(string key, IBrush fallback)
        => (IBrush?)this.FindResource(key) ?? fallback;
}
