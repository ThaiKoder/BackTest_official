using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using DatasetTool;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace BacktestApp.Views;

public partial class TimeframeManagerControl : UserControl
{
    private string _sourceDirectory = string.Empty;
    private string _outputRootDirectory = string.Empty;
    private string _activeTimeframeSlug = "1m";
    private CandleIntervalSpec _sourceInterval = CandleIntervalSpec.Create(60);
    private readonly Dictionary<int, CheckBox> _conversionChoices = new();
    private readonly Dictionary<int, CheckBox> _cacheChoices = new();
    private CancellationTokenSource? _conversionCancellation;
    private bool _isConverting;
    private bool _deleteConfirmationPending;

    public TimeframeManagerControl()
    {
        InitializeComponent();
    }

    internal event EventHandler? CachesChanged;
    internal event EventHandler? CloseRequested;
    internal event EventHandler? BusyStateChanged;

    internal bool IsConverting => _isConverting;

    internal void Configure(
        string sourceDirectory,
        string activeTimeframeSlug = "1m",
        CandleIntervalSpec? sourceInterval = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        if (_isConverting)
            return;

        _sourceDirectory = Path.GetFullPath(sourceDirectory);
        _outputRootDirectory = Path.Combine(_sourceDirectory, "timeframes");
        _activeTimeframeSlug = activeTimeframeSlug;
        _sourceInterval = sourceInterval ?? CandleIntervalSpec.Create(60);

        _conversionChoices.Clear();
        SelectedTimeframesPanel.Children.Clear();
        ConversionProgressBar.Value = 0;
        SourcePathText.Text = _sourceDirectory;
        SourceDescriptionText.Text =
            $"Create intervals from the {_sourceInterval.DisplayName} source, or remove generated caches.";

        int minimumMinutes = Math.Max(1, (_sourceInterval.Seconds / 60) + 1);
        MinutesInput.Minimum = minimumMinutes;
        MinutesInput.Value = Math.Max(minimumMinutes, 3);

        foreach (int minutes in new[] { 1, 3, 5, 15, 60 })
        {
            if (minutes * 60 > _sourceInterval.Seconds &&
                minutes * 60 % _sourceInterval.Seconds == 0)
            {
                AddTimeframeChoice(minutes);
            }
        }

        bool sourceAvailable = Directory.Exists(_sourceDirectory) &&
                               File.Exists(Path.Combine(_sourceDirectory, "_index.bin"));
        ConvertButton.IsEnabled = sourceAvailable;
        AddTimeframeButton.IsEnabled = sourceAvailable;
        MinutesInput.IsEnabled = sourceAvailable;
        StatusText.Text = sourceAvailable
            ? "Add one or more timeframes to convert."
            : $"The {_sourceInterval.DisplayName} dataset or its _index.bin file is missing.";
        StatusText.Foreground = FindBrush(
            sourceAvailable ? "Color.Text.Secondary" : "Color.Negative",
            sourceAvailable ? Brushes.Gray : Brushes.IndianRed);
        RefreshLocalCaches();
    }

    private void AddTimeframe_Click(object? sender, RoutedEventArgs e)
    {
        if (!MinutesInput.Value.HasValue)
            return;

        try
        {
            AddTimeframeChoice(decimal.ToInt32(MinutesInput.Value.Value));
            StatusText.Text = "Timeframe added. Add another or convert all checked intervals.";
            StatusText.Foreground = FindBrush("Color.Text.Secondary", Brushes.Gray);
        }
        catch (Exception exception) when (
            exception is ArgumentOutOfRangeException or OverflowException)
        {
            StatusText.Text = exception.Message;
            StatusText.Foreground = FindBrush("Color.Warning", Brushes.Gray);
        }
    }

    private void AddTimeframeChoice(int minutes)
    {
        TimeframeSpec timeframe = TimeframeSpec.Create(minutes);
        if (timeframe.Minutes * 60 <= _sourceInterval.Seconds ||
            timeframe.Minutes * 60 % _sourceInterval.Seconds != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(minutes),
                $"The target must be greater than and divisible by the {_sourceInterval.DisplayName} source interval.");
        }
        if (_conversionChoices.TryGetValue(minutes, out CheckBox? existing))
        {
            existing.IsChecked = true;
            return;
        }

        var checkBox = new CheckBox
        {
            Name = $"ConvertTimeframe_{minutes}",
            Content = timeframe.DisplayName,
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(checkBox, $"Convert {timeframe.DisplayName}");

        var removeButton = new Button
        {
            Content = "×",
            Tag = minutes,
            Width = 26,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(5, 0, 0, 0)
        };
        AutomationProperties.SetName(removeButton, $"Remove {timeframe.DisplayName}");
        removeButton.Click += RemoveTimeframeChoice_Click;

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(checkBox);
        content.Children.Add(removeButton);

        var chip = new Border
        {
            Tag = minutes,
            Background = FindBrush("Color.Surface.Elevated", Brushes.DimGray),
            CornerRadius = FindCornerRadius("Radius.Control", new CornerRadius(5)),
            Padding = new Thickness(7, 2),
            Margin = new Thickness(0, 0, 6, 6),
            Child = content
        };

        _conversionChoices.Add(minutes, checkBox);
        SelectedTimeframesPanel.Children.Add(chip);
    }

    private void RemoveTimeframeChoice_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int minutes })
            return;

        Border? chip = SelectedTimeframesPanel.Children
            .OfType<Border>()
            .FirstOrDefault(border => Equals(border.Tag, minutes));
        if (chip is not null)
            SelectedTimeframesPanel.Children.Remove(chip);
        _conversionChoices.Remove(minutes);
    }

    private async void Convert_Click(object? sender, RoutedEventArgs e)
    {
        int[] selected = _conversionChoices
            .Where(choice => choice.Value.IsChecked == true)
            .Select(choice => choice.Key)
            .OrderBy(minutes => minutes)
            .ToArray();
        if (selected.Length == 0)
        {
            StatusText.Text = "Add and check at least one timeframe.";
            StatusText.Foreground = FindBrush("Color.Warning", Brushes.Gray);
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
                await BinaryTimeframeConverter.ConvertFromSourceAsync(
                    _sourceDirectory,
                    _outputRootDirectory,
                    _sourceInterval,
                    selected,
                    progress,
                    _conversionCancellation.Token);

            ConversionProgressBar.Value = 100;
            string summary = string.Join(
                ", ",
                results.Select(result =>
                    $"{result.Timeframe.Slug}: {result.CandleCount:N0} candles"));
            StatusText.Text = $"Conversion complete - {summary}.";
            StatusText.Foreground = FindBrush("Color.Positive", Brushes.Green);
            RefreshLocalCaches();
            CachesChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Conversion cancelled. Existing caches were preserved.";
            StatusText.Foreground = FindBrush("Color.Warning", Brushes.Gray);
        }
        catch (Exception exception)
        {
            StatusText.Text = $"Conversion failed: {exception.Message}";
            StatusText.Foreground = FindBrush("Color.Negative", Brushes.Red);
        }
        finally
        {
            _conversionCancellation.Dispose();
            _conversionCancellation = null;
            SetConversionState(isConverting: false);
        }
    }

    private void DeleteCaches_Click(object? sender, RoutedEventArgs e)
    {
        int[] selected = _cacheChoices
            .Where(choice => choice.Value.IsEnabled && choice.Value.IsChecked == true)
            .Select(choice => choice.Key)
            .OrderBy(minutes => minutes)
            .ToArray();
        if (selected.Length == 0)
        {
            ResetDeleteConfirmation();
            StatusText.Text = "Select at least one local cache to delete.";
            StatusText.Foreground = FindBrush("Color.Warning", Brushes.Gray);
            return;
        }

        if (!_deleteConfirmationPending)
        {
            _deleteConfirmationPending = true;
            DeleteCachesButton.Content = "Confirm deletion";
            StatusText.Text = $"Click Confirm deletion to remove {selected.Length} local cache(s). The source dataset is never deleted.";
            StatusText.Foreground = FindBrush("Color.Negative", Brushes.Red);
            return;
        }

        try
        {
            int deleted = 0;
            foreach (int minutes in selected)
            {
                if (TimeframeCacheManager.Delete(_sourceDirectory, minutes))
                    deleted++;
            }

            ResetDeleteConfirmation();
            RefreshLocalCaches();
            StatusText.Text = $"Deleted {deleted} local cache(s).";
            StatusText.Foreground = FindBrush("Color.Positive", Brushes.Green);
            CachesChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            ResetDeleteConfirmation();
            StatusText.Text = $"Deletion failed: {exception.Message}";
            StatusText.Foreground = FindBrush("Color.Negative", Brushes.Red);
        }
    }

    private void RefreshLocalCaches()
    {
        LocalCachesPanel.Children.Clear();
        _cacheChoices.Clear();
        ResetDeleteConfirmation();

        IReadOnlyList<TimeframeCacheInfo> caches =
            TimeframeCacheManager.List(_sourceDirectory);
        if (caches.Count == 0)
        {
            LocalCachesPanel.Children.Add(new TextBlock
            {
                Text = "No local timeframe cache.",
                FontSize = 10,
                Foreground = FindBrush("Color.Text.Muted", Brushes.Gray)
            });
            DeleteCachesButton.IsEnabled = false;
            return;
        }

        DeleteCachesButton.IsEnabled = true;
        foreach (TimeframeCacheInfo cache in caches)
        {
            bool isActive = string.Equals(
                cache.Timeframe.Slug,
                _activeTimeframeSlug,
                StringComparison.OrdinalIgnoreCase);
            var checkBox = new CheckBox
            {
                Name = $"CacheTimeframe_{cache.Timeframe.Minutes}",
                Content = cache.Timeframe.DisplayName,
                IsEnabled = !isActive,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(checkBox, $"Delete {cache.Timeframe.DisplayName}");
            _cacheChoices.Add(cache.Timeframe.Minutes, checkBox);

            var details = new TextBlock
            {
                Text = isActive
                    ? "Currently in use"
                    : $"{cache.CandleFileCount:N0} files · {FormatSize(cache.SizeBytes)}",
                FontSize = 9,
                Foreground = FindBrush("Color.Text.Muted", Brushes.Gray),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Grid.SetColumn(checkBox, 0);
            Grid.SetColumn(details, 1);
            row.Children.Add(checkBox);
            row.Children.Add(details);
            LocalCachesPanel.Children.Add(row);
        }
    }

    private void SetConversionState(bool isConverting)
    {
        _isConverting = isConverting;
        ConvertButton.IsEnabled = !isConverting;
        AddTimeframeButton.IsEnabled = !isConverting;
        MinutesInput.IsEnabled = !isConverting;
        DeleteCachesButton.IsEnabled = !isConverting && _cacheChoices.Count > 0;
        foreach (CheckBox choice in _conversionChoices.Values)
            choice.IsEnabled = !isConverting;
        CancelButton.Content = isConverting ? "Cancel" : "Close";
        ConversionProgressBar.Value = isConverting ? 0 : ConversionProgressBar.Value;
        StatusText.Foreground = FindBrush("Color.Text.Secondary", Brushes.Gray);
        BusyStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ResetDeleteConfirmation()
    {
        _deleteConfirmationPending = false;
        DeleteCachesButton.Content = "Delete selected";
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (!TryCloseOrCancel())
            return;

        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    internal bool TryCloseOrCancel()
    {
        if (!_isConverting)
            return true;

        _conversionCancellation?.Cancel();
        StatusText.Text = "Cancelling after the current read block...";
        return false;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _conversionCancellation?.Cancel();
        base.OnDetachedFromVisualTree(e);
    }

    private IBrush FindBrush(string key, IBrush fallback)
        => (IBrush?)this.FindResource(key) ?? fallback;

    private CornerRadius FindCornerRadius(string key, CornerRadius fallback)
        => this.FindResource(key) is CornerRadius value ? value : fallback;

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:0.#} {units[unit]}";
    }
}
