using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using DatasetTool;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace BacktestApp.Views;

public partial class TimeframeConversionWindow : Window
{
    private readonly string _sourceDirectory;
    private readonly string _outputRootDirectory;
    private CancellationTokenSource? _conversionCancellation;
    private bool _isConverting;

    public TimeframeConversionWindow()
        : this(Path.Combine("data", "bin"))
    {
    }

    internal TimeframeConversionWindow(string sourceDirectory)
    {
        InitializeComponent();

        _sourceDirectory = Path.GetFullPath(sourceDirectory);
        _outputRootDirectory = Path.Combine(_sourceDirectory, "timeframes");
        SourcePathText.Text = _sourceDirectory;

        if (!Directory.Exists(_sourceDirectory) ||
            !File.Exists(Path.Combine(_sourceDirectory, "_index.bin")))
        {
            ConvertButton.IsEnabled = false;
            StatusText.Text = "The 1-minute dataset or its _index.bin file is missing.";
            StatusText.Foreground = FindBrush("Color.Negative", Brushes.IndianRed);
        }
    }

    private async void Convert_Click(object? sender, RoutedEventArgs e)
    {
        int[] selected = GetSelectedTimeframes();
        if (selected.Length == 0)
        {
            StatusText.Text = "Select at least one timeframe.";
            StatusText.Foreground = FindBrush("Color.Warning", Brushes.Orange);
            return;
        }

        SetConversionState(isConverting: true);
        _conversionCancellation = new CancellationTokenSource();
        var progress = new Progress<TimeframeConversionProgress>(update =>
        {
            ConversionProgressBar.Value = update.Percent;
            StatusText.Text = $"{update.Percent}% - {update.CurrentFile}";
        });

        try
        {
            IReadOnlyList<TimeframeConversionResult> results =
                await BinaryTimeframeConverter.ConvertAsync(
                    _sourceDirectory,
                    _outputRootDirectory,
                    selected,
                    progress,
                    _conversionCancellation.Token);

            ConversionProgressBar.Value = 100;
            string summary = string.Join(
                ", ",
                results.Select(result =>
                    $"{result.Timeframe.Slug}: {result.CandleCount:N0} candles"));
            StatusText.Text = $"Conversion complete - {summary}.";
            StatusText.Foreground = FindBrush("Color.Positive", Brushes.LightGreen);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Conversion cancelled. Existing caches were preserved.";
            StatusText.Foreground = FindBrush("Color.Warning", Brushes.Orange);
        }
        catch (Exception exception)
        {
            StatusText.Text = $"Conversion failed: {exception.Message}";
            StatusText.Foreground = FindBrush("Color.Negative", Brushes.IndianRed);
        }
        finally
        {
            _conversionCancellation.Dispose();
            _conversionCancellation = null;
            SetConversionState(isConverting: false);
        }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (_isConverting)
        {
            _conversionCancellation?.Cancel();
            StatusText.Text = "Cancelling after the current read block...";
            return;
        }

        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_isConverting)
        {
            e.Cancel = true;
            _conversionCancellation?.Cancel();
            StatusText.Text = "Cancelling after the current read block...";
        }

        base.OnClosing(e);
    }

    private int[] GetSelectedTimeframes()
    {
        var selected = new List<int>(9);
        AddIfChecked(Minutes3CheckBox, 3, selected);
        AddIfChecked(Minutes5CheckBox, 5, selected);
        AddIfChecked(Minutes10CheckBox, 10, selected);
        AddIfChecked(Minutes15CheckBox, 15, selected);
        AddIfChecked(Minutes30CheckBox, 30, selected);
        AddIfChecked(Hour1CheckBox, 60, selected);
        AddIfChecked(Hour2CheckBox, 120, selected);
        AddIfChecked(Hour4CheckBox, 240, selected);
        AddIfChecked(Day1CheckBox, 1_440, selected);
        return selected.ToArray();
    }

    private void SetConversionState(bool isConverting)
    {
        _isConverting = isConverting;
        ConvertButton.IsEnabled = !isConverting;
        CancelButton.Content = isConverting ? "Cancel" : "Close";
        ConversionProgressBar.Value = isConverting ? 0 : ConversionProgressBar.Value;
        StatusText.Foreground = FindBrush("Color.Text.Secondary", Brushes.LightGray);
    }

    private IBrush FindBrush(string key, IBrush fallback)
        => (IBrush?)this.FindResource(key) ?? fallback;

    private static void AddIfChecked(CheckBox checkBox, int minutes, ICollection<int> selected)
    {
        if (checkBox.IsChecked == true)
            selected.Add(minutes);
    }
}
