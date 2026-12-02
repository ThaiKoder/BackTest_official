using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using BacktestApp.Controls;
using DatasetTool;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace BacktestApp.Views
{
    public partial class MainWindow : Window
    {
        private CandleChartControl? _chart;
        private readonly string _defaultDataDirectory;
        private readonly string _datasetsRootDirectory;
        private string _activeBaseDirectory;
        private CandleIntervalSpec _activeBaseInterval = CandleIntervalSpec.Create(60);
        private bool _isRefreshingDatasets;
        private bool _isRefreshingTimeframes;
        private bool _deleteDatasetConfirmationPending;
        private bool _isReplayPlaying;
        private string _activeTimeframeSlug = "1m";
        private string _replayTimeframeSlug = "1m";

        private static readonly string[] ReplaySpeeds =
        [
            "x0.01", "x0.02", "x0.05", "x0.1", "x0.2", "x0.5", "x1",
            "x2", "x5", "x10", "x20", "x50", "x100"
        ];

        internal CandleChartControl? AttachedChart => _chart;

        public MainWindow()
            : this(Path.Combine("data", "bin"))
        {
        }


        internal MainWindow(string oneMinuteDataDirectory, string? datasetsRootDirectory = null)
        {
            _defaultDataDirectory = Path.GetFullPath(oneMinuteDataDirectory);
            _activeBaseDirectory = _defaultDataDirectory;
            _datasetsRootDirectory = Path.GetFullPath(
                datasetsRootDirectory ??
                Path.Combine(Path.GetDirectoryName(_defaultDataDirectory)!, "datasets"));
            InitializeComponent();
            InlineTimeframeManager.CachesChanged += TimeframeManager_CachesChanged;
            InlineTimeframeManager.CloseRequested += (_, _) => SettingsPanel.IsVisible = false;
            InlineTimeframeManager.BusyStateChanged += TimeframeManager_BusyStateChanged;
            ReplaySpeedSelector.ItemsSource = ReplaySpeeds;
            ReplaySpeedSelector.SelectedItem = "x1";
            RefreshDatasetChoices();
            RefreshTimeframeChoices();
            ConfigureTimeframeManager();
            ConfigureChartReplay();
        }


        private void Chart_Attached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (_chart is not null)
                _chart.RewindModeChanged -= Chart_RewindModeChanged;
            _chart = (CandleChartControl)sender!;
            _chart.RewindModeChanged += Chart_RewindModeChanged;
            RefreshRewindButtonState();
            ConfigureChartReplay();
            DebugMessage.Write($"Attached: Name = {_chart.Name}");
        }


        private void Chart_Detached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (sender is CandleChartControl chart && ReferenceEquals(_chart, chart))
            {
                chart.RewindModeChanged -= Chart_RewindModeChanged;
                _chart = null;
            }
            DebugMessage.Write("Chart detached");
        }


        public void ClickDebugPrevious(object? sender, RoutedEventArgs args)
        {
            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            _chart.LoadPrevious();
        }


        public void ClickDebugNext(object? sender, RoutedEventArgs args)
        {
            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            _chart.LoadNext();
        }


        public void ClickReplayPrevious(object? sender, RoutedEventArgs args)
        {
            _chart?.StepReplay(-1);
        }


        public void ClickReplayNext(object? sender, RoutedEventArgs args)
        {
            _chart?.StepReplay(1);
        }


        public void ToggleRewind(object? sender, RoutedEventArgs args)
        {
            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            _chart.IsRewindMode = !_chart.IsRewindMode;
        }


        public void TogglePlay(object? sender, RoutedEventArgs args)
        {
            _isReplayPlaying = !_isReplayPlaying;
            PlayIcon.IsVisible = !_isReplayPlaying;
            PauseIcon.IsVisible = _isReplayPlaying;

            if (_isReplayPlaying)
                PlayButton.Classes.Add("active");
            else
                PlayButton.Classes.Remove("active");

            string action = _isReplayPlaying ? "Pause replay" : "Play replay";
            ToolTip.SetTip(PlayButton, action);
            AutomationProperties.SetName(PlayButton, action);
        }


        private void ResetChartView_Click(object? sender, RoutedEventArgs args)
        {
            _chart?.ResetViewport();
        }


        private void Chart_RewindModeChanged(object? sender, EventArgs e)
        {
            RefreshRewindButtonState();
        }


        private void RefreshRewindButtonState()
        {
            if (_chart?.IsRewindMode == true)
                RewindButton.Classes.Add("active");
            else
                RewindButton.Classes.Remove("active");
        }


        public async void JumpToDate(object? sender, RoutedEventArgs args)
        {
            DebugMessage.Write("JumpToDate clicked");

            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            if (!_chart.TryGetAvailableDateRange(
                    out DateOnly firstDate,
                    out DateOnly lastDate,
                    out DateOnly suggestedDate,
                    out TimeOnly suggestedTime))
            {
                DatasetStatusText.Text = "No indexed date is available in this dataset.";
                DatasetStatusText.Foreground = FindBrush(
                    "Color.Negative",
                    Avalonia.Media.Brushes.IndianRed);
                return;
            }

            var dialog = new JumpToDateWindow(
                firstDate,
                lastDate,
                suggestedDate,
                suggestedTime);
            DateTime? selectedUtc = await dialog.ShowDialog<DateTime?>(this);
            if (!selectedUtc.HasValue)
                return;

            long targetTimestampNs = checked(
                new DateTimeOffset(selectedUtc.Value).ToUnixTimeSeconds() *
                MarketDataFormat.NanosecondsPerSecond);
            if (_chart.JumpToTimestamp(targetTimestampNs))
            {
                DatasetStatusText.Text =
                    $"Jumped to {selectedUtc.Value:dd/MM/yyyy HH:mm} UTC.";
                DatasetStatusText.Foreground = FindBrush(
                    "Color.Positive",
                    Avalonia.Media.Brushes.LightGreen);
            }
            else
            {
                DatasetStatusText.Text =
                    $"No candle data is available at or after " +
                    $"{selectedUtc.Value:dd/MM/yyyy HH:mm} UTC that day.";
                DatasetStatusText.Foreground = FindBrush(
                    "Color.Warning",
                    Avalonia.Media.Brushes.Orange);
            }

        }


        private async void ImportDataset_Click(object? sender, RoutedEventArgs e)
        {
            string? initialSource = Directory.Exists(JsonImportWindow.OfficialMbp10SourceDirectory)
                ? JsonImportWindow.OfficialMbp10SourceDirectory
                : null;
            var window = new JsonImportWindow(_datasetsRootDirectory, initialSource);
            await window.ShowDialog(this);
            RefreshDatasetChoices();
        }

        private void DeleteDataset_Click(object? sender, RoutedEventArgs e)
        {
            if (DatasetSelector.SelectedItem is not DatasetChoice { IsDeletable: true } choice)
                return;

            if (!_deleteDatasetConfirmationPending)
            {
                _deleteDatasetConfirmationPending = true;
                DeleteDatasetButtonText.Text = "Confirm delete";
                DatasetStatusText.Text = "This permanently deletes the local .bin files and all generated caches.";
                DatasetStatusText.Foreground = FindBrush("Color.Negative", Avalonia.Media.Brushes.IndianRed);
                return;
            }

            try
            {
                if (_chart is not null &&
                    !_chart.SwitchTimeframe(_defaultDataDirectory, "1m"))
                {
                    throw new InvalidDataException(
                        "The default dataset could not be loaded before deletion.");
                }

                _activeBaseDirectory = _defaultDataDirectory;
                _activeBaseInterval = CandleIntervalSpec.Create(60);
                _activeTimeframeSlug = "1m";
                _replayTimeframeSlug = "1m";
                LocalDatasetCatalog.Delete(_datasetsRootDirectory, choice.Directory);
                RefreshDatasetChoices();
                RefreshTimeframeChoices();
                ConfigureTimeframeManager();
                ConfigureChartReplay();
                DatasetStatusText.Text = "Local binary dataset deleted.";
                DatasetStatusText.Foreground = FindBrush("Color.Positive", Avalonia.Media.Brushes.LightGreen);
            }
            catch (Exception exception)
            {
                DebugMessage.Write($"Dataset deletion failed: {exception.Message}");
                DatasetStatusText.Text = $"Deletion failed: {exception.Message}";
                DatasetStatusText.Foreground = FindBrush("Color.Negative", Avalonia.Media.Brushes.IndianRed);
                ResetDatasetDeletion();
            }
        }

        private void DatasetSelector_SelectionChanged(
            object? sender,
            SelectionChangedEventArgs e)
        {
            if (_isRefreshingDatasets ||
                DatasetSelector.SelectedItem is not DatasetChoice choice ||
                (string.Equals(_activeBaseDirectory, choice.Directory, StringComparison.OrdinalIgnoreCase) &&
                 _activeBaseInterval == choice.BaseInterval))
            {
                return;
            }

            ResetDatasetDeletion();

            string previousDirectory = _activeBaseDirectory;
            CandleIntervalSpec previousInterval = _activeBaseInterval;
            try
            {
                if (_chart is not null && !_chart.SwitchTimeframe(choice.Directory, choice.BaseInterval.Slug))
                    throw new InvalidDataException("The selected dataset is incomplete or unavailable.");

                _activeBaseDirectory = choice.Directory;
                _activeBaseInterval = choice.BaseInterval;
                _activeTimeframeSlug = choice.BaseInterval.Slug;
                _replayTimeframeSlug = choice.BaseInterval.Slug;
                RefreshTimeframeChoices();
                ConfigureTimeframeManager();
                ConfigureChartReplay();
                UpdateDatasetDeletionState();
            }
            catch (Exception exception)
            {
                _activeBaseDirectory = previousDirectory;
                _activeBaseInterval = previousInterval;
                DebugMessage.Write($"Dataset switch failed: {exception.Message}");
                RefreshDatasetChoices();
            }
        }


        private void ReplayTimeframeSelector_SelectionChanged(
            object? sender,
            SelectionChangedEventArgs e)
        {
            if (_isRefreshingTimeframes ||
                ReplayTimeframeSelector.SelectedItem is not TimeframeChoice choice)
            {
                return;
            }

            _replayTimeframeSlug = choice.Slug;
            ConfigureChartReplay();
        }


        private void RefreshTimeframeChoices()
        {
            _isRefreshingTimeframes = true;
            try
            {
                var choices = new List<TimeframeChoice>
                {
                    new(
                        _activeBaseInterval.Slug,
                        _activeBaseInterval.DisplayName,
                        _activeBaseDirectory)
                };

                foreach (TimeframeCacheInfo cache in
                         TimeframeCacheManager.List(_activeBaseDirectory))
                {
                    choices.Add(new TimeframeChoice(
                        cache.Timeframe.Slug,
                        cache.Timeframe.DisplayName,
                        cache.DirectoryPath));
                }

                ReplayTimeframeSelector.ItemsSource = choices;
                ReplayTimeframeSelector.SelectedItem =
                    choices.FirstOrDefault(choice => choice.Slug == _replayTimeframeSlug) ??
                    choices[0];
                _replayTimeframeSlug =
                    ((TimeframeChoice)ReplayTimeframeSelector.SelectedItem).Slug;
                RefreshTimeframeQuickButtons(choices);
            }
            finally
            {
                _isRefreshingTimeframes = false;
            }
        }

        private void RefreshDatasetChoices()
        {
            _isRefreshingDatasets = true;
            try
            {
                var choices = new List<DatasetChoice>
                {
                    new("default", _defaultDataDirectory, CandleIntervalSpec.Create(60), false)
                };
                choices.AddRange(LocalDatasetCatalog.List(_datasetsRootDirectory).Select(dataset =>
                    new DatasetChoice(
                        dataset.Manifest.Name,
                        dataset.DirectoryPath,
                        CandleIntervalSpec.Create(dataset.Manifest.BaseIntervalSeconds),
                        true,
                        dataset.Manifest.PrimarySymbol)));
                DatasetSelector.ItemsSource = choices;
                DatasetSelector.SelectedItem = choices.FirstOrDefault(choice =>
                    string.Equals(choice.Directory, _activeBaseDirectory, StringComparison.OrdinalIgnoreCase)) ?? choices[0];
                UpdateDatasetDeletionState();
            }
            finally
            {
                _isRefreshingDatasets = false;
            }
        }

        private sealed record DatasetChoice(
            string Name,
            string Directory,
            CandleIntervalSpec BaseInterval,
            bool IsDeletable,
            string? PrimarySymbol = null)
        {
            public override string ToString()
            {
                string contract = string.IsNullOrWhiteSpace(PrimarySymbol)
                    ? "NQ"
                    : PrimarySymbol.Trim();
                return $"NQ / {contract} ({Name} {BaseInterval.Slug})";
            }
        }

        private void UpdateDatasetDeletionState()
        {
            bool canDelete = DatasetSelector.SelectedItem is DatasetChoice { IsDeletable: true };
            DeleteDatasetButton.IsEnabled = canDelete;
            if (!canDelete)
                ResetDatasetDeletion();
        }

        private void ResetDatasetDeletion()
        {
            _deleteDatasetConfirmationPending = false;
            DeleteDatasetButtonText.Text = "Delete local";
        }

        private Avalonia.Media.IBrush FindBrush(
            string key,
            Avalonia.Media.IBrush fallback)
            => (Avalonia.Media.IBrush?)this.FindResource(key) ?? fallback;


        private sealed record TimeframeChoice(
            string Slug,
            string DisplayName,
            string Directory)
        {
            public override string ToString() => DisplayName;
        }


        private void RefreshTimeframeQuickButtonsFromSelector()
        {
            var choices = ReplayTimeframeSelector.ItemsSource?
                .OfType<TimeframeChoice>()
                .ToArray() ?? Array.Empty<TimeframeChoice>();
            RefreshTimeframeQuickButtons(choices);
        }


        private void RefreshTimeframeQuickButtons(
            IReadOnlyList<TimeframeChoice> choices)
        {
            TimeframeQuickButtons.Children.Clear();

            foreach (TimeframeChoice choice in choices)
            {
                var button = new Button
                {
                    Content = choice.Slug,
                    DataContext = choice
                };
                button.Classes.Add("timeframe-quick");
                if (choice.Slug == _activeTimeframeSlug)
                    button.Classes.Add("active");
                ToolTip.SetTip(button, choice.DisplayName);
                button.Click += TimeframeQuickButton_Click;
                TimeframeQuickButtons.Children.Add(button);
            }
        }


        private void TimeframeQuickButton_Click(
            object? sender,
            RoutedEventArgs e)
        {
            if (sender is not Button { DataContext: TimeframeChoice choice })
                return;

            if (choice.Slug == _activeTimeframeSlug)
            {
                RefreshTimeframeQuickButtonsFromSelector();
                return;
            }

            try
            {
                if (_chart is null || !_chart.SwitchTimeframe(choice.Directory, choice.Slug))
                {
                    DebugMessage.Write($"Timeframe cache unavailable: {choice.Slug}");
                    RefreshTimeframeChoices();
                    return;
                }

                _activeTimeframeSlug = choice.Slug;
                RefreshTimeframeQuickButtonsFromSelector();
                ConfigureTimeframeManager();
                ConfigureChartReplay();
            }
            catch (Exception exception)
            {
                DebugMessage.Write($"Timeframe switch failed: {exception.Message}");
                RefreshTimeframeChoices();
            }
        }


        private void ToggleSettingsPanel_Click(
            object? sender,
            RoutedEventArgs e)
        {
            bool show = !SettingsPanel.IsVisible;
            SettingsPanel.IsVisible = show;
            if (show)
                DebugPanel.IsVisible = false;
        }


        private void ToggleDebugPanel_Click(
            object? sender,
            RoutedEventArgs e)
        {
            bool show = !DebugPanel.IsVisible;
            DebugPanel.IsVisible = show;
            if (show)
                SettingsPanel.IsVisible = false;
        }


        private void ConfigureTimeframeManager()
        {
            InlineTimeframeManager.Configure(
                _activeBaseDirectory,
                _activeTimeframeSlug,
                _activeBaseInterval);
        }


        private void ConfigureChartReplay()
        {
            if (_chart is null ||
                ReplayTimeframeSelector.SelectedItem is not TimeframeChoice choice ||
                !CandleIntervalSpec.TryParseSlug(
                    choice.Slug,
                    out CandleIntervalSpec replayInterval))
            {
                return;
            }

            _chart.ConfigureReplay(
                _activeBaseDirectory,
                _activeBaseInterval.Slug,
                replayInterval.Seconds);
        }


        private void TimeframeManager_CachesChanged(object? sender, EventArgs e)
        {
            RefreshTimeframeChoices();
            ConfigureChartReplay();
        }


        private void TimeframeManager_BusyStateChanged(object? sender, EventArgs e)
        {
            bool isEnabled = !InlineTimeframeManager.IsConverting;
            DatasetSelector.IsEnabled = isEnabled;
            ReplayTimeframeSelector.IsEnabled = isEnabled;
            ReplaySpeedSelector.IsEnabled = isEnabled;
            TimeframeQuickButtons.IsEnabled = isEnabled;
            ImportDatasetButton.IsEnabled = isEnabled;
            DeleteDatasetButton.IsEnabled = isEnabled &&
                                            DatasetSelector.SelectedItem is DatasetChoice
                                            {
                                                IsDeletable: true
                                            };
        }


        private void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            for (Control? control = e.Source as Control;
                 control is not null && !ReferenceEquals(control, sender);
                 control = control.Parent as Control)
            {
                if (control is Button or ComboBox)
                    return;
            }

            BeginMoveDrag(e);
        }


        private void Minimize_Click(object? sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }


        private void Maximize_Click(object? sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }


        private void Close_Click(object? sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
