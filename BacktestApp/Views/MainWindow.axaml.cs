using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.IndicatorPresets;
using BacktestApp.Indicators;
using BacktestApp.Strategy;
using BacktestApp.Timeframes;
using BacktestApp.Windowing;
using DatasetTool;
using LucideAvalonia;
using LucideAvalonia.Enum;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace BacktestApp.Views
{
    public partial class MainWindow : Window
    {
        private CandleChartControl? _chart;
        private readonly PatternDefinitionStore _patterns;
        private readonly string _defaultDataDirectory;
        private readonly string _datasetsRootDirectory;
        private readonly ReplayPlaybackController _replayPlayback;
        private readonly DockableBottomPanelController _bottomWorkspace;
        private readonly DockableBottomPanelController _chartIndicatorWorkspace;
        private string _activeBaseDirectory;
        private CandleIntervalSpec _activeBaseInterval = CandleIntervalSpec.Create(60);
        private bool _isRefreshingDatasets;
        private bool _isRefreshingTimeframes;
        private bool _deleteDatasetConfirmationPending;
        private string _activeTimeframeSlug = "1m";
        private string _replayTimeframeSlug = "1m";
        private readonly HashSet<string> _activeIndicatorKeys =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, IGraphIndicator> _activeGraphIndicators =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly StrategyBuilderView _strategyBuilder;
        private readonly StrategyDefinitionStore _strategyBuilderStore;

        private static readonly string[] ReplaySpeeds =
        [
            "x0.2", "x0.5", "x1", "x2", "x5", "x10", "x20", "x50", "x100"
        ];

        internal CandleChartControl? AttachedChart => _chart;
        internal bool IsReplayPlaying => _replayPlayback.IsPlaying;
        internal TimeSpan ReplayPlaybackInterval => _replayPlayback.Interval;
        internal bool IsBottomWorkspaceDetached => _bottomWorkspace.IsDetached;
        internal bool IsChartIndicatorWorkspaceDetached =>
            _chartIndicatorWorkspace.IsDetached;
        internal bool IsChartIndicatorWorkspaceCollapsed =>
            _chartIndicatorWorkspace.IsCollapsed;
        internal IReadOnlyCollection<string> Test_ActiveIndicatorKeys =>
            _activeIndicatorKeys;
        public MainWindow()
            : this(Path.Combine("data", "bin"), null, null)
        {
        }


        internal MainWindow(
            string oneMinuteDataDirectory,
            string? datasetsRootDirectory = null)
            : this(
                oneMinuteDataDirectory,
                datasetsRootDirectory,
                Path.Combine(oneMinuteDataDirectory, ".price-action-test-library"))
        {
        }


        internal MainWindow(
            string oneMinuteDataDirectory,
            string? datasetsRootDirectory,
            string? priceActionStorageDirectory = null)
        {
            _defaultDataDirectory = Path.GetFullPath(oneMinuteDataDirectory);
            _activeBaseDirectory = _defaultDataDirectory;
            _datasetsRootDirectory = Path.GetFullPath(
                datasetsRootDirectory ??
                Path.Combine(Path.GetDirectoryName(_defaultDataDirectory)!, "datasets"));
            _patterns = PatternDefinitionStore.Shared(priceActionStorageDirectory);
            InitializeComponent();
            _strategyBuilderStore = new StrategyDefinitionStore(priceActionStorageDirectory);
            _strategyBuilder = new StrategyBuilderView(_strategyBuilderStore, _patterns);
            InitializeStrategyIndicators(_strategyBuilderStore);
            _strategyBuilder.ReplaySource = () => _chart is { } chart ? StrategyInput(chart, false) : null;
            _strategyBuilder.FastSource = () => _chart is { } chart ? StrategyInput(chart, true) : null;
            _strategyBuilder.TimeframeSource = () => _chart is { BaseIntervalSeconds: int baseSeconds } chart
                ? new StrategyTimeframes(baseSeconds, chart.ChartTimeframeSeconds)
                : null;
            _strategyBuilder.SessionChanged += ApplyStrategyLayer;
            _strategyBuilder.NavigateToTime = timestamp => _chart?.CenterOnTimestamp(timestamp) == true;
            _strategyBuilder.MarketChart = () => _chart;
            _strategyBuilder.AddStrategyIndicator = id => AddStrategyIndicator(id, out string? error) is null ? error : null;
            _bottomWorkspace = new DockableBottomPanelController(
                this,
                MainLayout,
                BottomWorkspacePanel,
                BottomWorkspaceSplitter,
                MainLayout.RowDefinitions[2],
                MainLayout.RowDefinitions[3]);
            _bottomWorkspace.StateChanged += BottomWorkspace_StateChanged;
            _chartIndicatorWorkspace = new DockableBottomPanelController(
                this,
                ChartAndAxesGroup,
                ChartIndicatorPanel,
                ChartIndicatorSplitter,
                ChartAndAxesGroup.RowDefinitions[1],
                ChartAndAxesGroup.RowDefinitions[2]);
            _chartIndicatorWorkspace.StateChanged +=
                ChartIndicatorWorkspace_StateChanged;
            BottomWorkspacePanel.ToggleDetachRequested += (_, _) =>
                _bottomWorkspace.Toggle();
            BottomWorkspacePanel.ToggleCollapseRequested += (_, _) =>
                _bottomWorkspace.ToggleCollapsed();
            BottomWorkspacePanel.HeaderPointerPressed += (_, e) =>
                _bottomWorkspace.BeginFloatingMove(e);
            ChartIndicatorPanel.ToggleDetachRequested += (_, _) =>
                _chartIndicatorWorkspace.Toggle();
            ChartIndicatorPanel.ToggleCollapseRequested += (_, _) =>
                _chartIndicatorWorkspace.ToggleCollapsed();
            ChartIndicatorPanel.HeaderPointerPressed += (_, e) =>
                _chartIndicatorWorkspace.BeginFloatingMove(e);
            ChartActiveIndicators.RemoveRequested += RemoveIndicator;
            ChartActiveIndicators.SettingsRequested += key => _ = OpenIndicatorSettings(key);
            ChartActiveIndicators.DuplicateRequested += DuplicateIndicator;
            var indicatorMenu = new Flyout();
            indicatorMenu.FlyoutPresenterClasses.Add("indicator-picker");
            indicatorMenu.Opening += (_, _) => PopulateIndicatorMenu(indicatorMenu);
            indicatorMenu.Closed += (_, _) => indicatorMenu.Content = null;
            IndicatorMenuButton.Flyout = indicatorMenu;
            PanelActiveIndicators.RemoveRequested += RemoveIndicator;
            PanelActiveIndicators.SettingsRequested += key => _ = OpenIndicatorSettings(key);
            _chartIndicatorWorkspace.SetAvailable(false);
            _replayPlayback = new ReplayPlaybackController(
                () => AdvanceReplay(1));
            _replayPlayback.StateChanged += ReplayPlayback_StateChanged;
            CvdChart.TimeViewportInteraction += (_, _) => _chart?.InvalidateVisual();
            IndicatorPresetPanel.TimeViewportInteraction += (_, _) => _chart?.InvalidateVisual();
            OrderTicket.SubmitRequested += OrderTicket_SubmitRequested;
            OrderTicket.ConfigurationChanged += OrderTicket_ConfigurationChanged;
            OrderTicket.CloseRequested += OrderTicket_CloseRequested;
            Closing += (_, _) =>
            {
                _bottomWorkspace.Dispose();
                _chartIndicatorWorkspace.Dispose();
                CvdChart.Dispose();
                ActiveFootprint?.Connect(null, null, null, null);
                _presetTradeLoading?.Cancel();
            };
            Closed += (_, _) => _replayPlayback.Dispose();
            InlineTimeframeManager.CachesChanged += TimeframeManager_CachesChanged;
            InlineTimeframeManager.CloseRequested += (_, _) => SettingsPanel.IsVisible = false;
            InlineTimeframeManager.BusyStateChanged += TimeframeManager_BusyStateChanged;
            ReplaySpeedSelector.ItemsSource = ReplaySpeeds;
            ReplaySpeedSelector.SelectedItem = "x1";
            RefreshDatasetChoices();
            RefreshTimeframeChoices();
            ConfigureTimeframeManager();
            ConfigureChartReplay();
            RefreshActiveIndicatorViews();
        }


        private void Chart_Attached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (_chart is not null)
            {
                _chart.PatternIndicators?.Dispose();
                _chart.RewindModeChanged -= Chart_RewindModeChanged;
                _chart.ManualToolStateChanged -= Chart_ManualToolStateChanged;
                _chart.LimitDraftPriceChanged -= Chart_LimitDraftPriceChanged;
                _chart.LimitDraftExitTicksChanged -= Chart_LimitDraftExitTicksChanged;
                _chart.SimulatedOrderStatisticsChanged -=
                    Chart_SimulatedOrderStatisticsChanged;
            }
            _chart = (CandleChartControl)sender!;
            CvdChart.TimeViewport = _chart.TimeViewport;
            IndicatorPresetPanel.TimeViewport = _chart.TimeViewport;
            _chart.RewindModeChanged += Chart_RewindModeChanged;
            _chart.ManualToolStateChanged += Chart_ManualToolStateChanged;
            RefreshLineToolButton();
            _chart.LimitDraftPriceChanged += Chart_LimitDraftPriceChanged;
            _chart.LimitDraftExitTicksChanged += Chart_LimitDraftExitTicksChanged;
            _chart.SimulatedOrderStatisticsChanged +=
                Chart_SimulatedOrderStatisticsChanged;
            RefreshOrderStatistics(_chart.SimulatedOrderStatistics);
            ApplyGraphIndicators();
            RefreshRewindButtonState();
            ConfigureChartReplay();
            var patterns = new PatternChartIndicators(_chart, _patterns);
            patterns.Changed += RefreshActiveIndicatorViews;
            RefreshActiveIndicatorViews();
            ApplyStrategyLayer();
            DebugMessage.Write($"Attached: Name = {_chart.Name}");
        }


        private void Chart_Detached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (sender is CandleChartControl chart && ReferenceEquals(_chart, chart))
            {
                _replayPlayback.Pause();
                IndicatorMenuButton.Flyout?.Hide();
                chart.PatternIndicators?.Dispose();
                chart.RewindModeChanged -= Chart_RewindModeChanged;
                chart.ManualToolStateChanged -= Chart_ManualToolStateChanged;
                chart.LimitDraftPriceChanged -= Chart_LimitDraftPriceChanged;
                chart.LimitDraftExitTicksChanged -= Chart_LimitDraftExitTicksChanged;
                _chart = null;
                RefreshLineToolButton();
            }
            DebugMessage.Write("Chart detached");
        }


        private void ToggleLineTool_Click(object? sender, RoutedEventArgs e) =>
            _chart?.ToggleLineTool();

        private void ToggleRectangleTool_Click(object? sender, RoutedEventArgs e) =>
            _chart?.ToggleRectangleTool();

        private void ToggleRiskRewardTool_Click(object? sender, RoutedEventArgs e) =>
            _chart?.ToggleRiskRewardTool();

        private void ToggleFibonacciTool_Click(object? sender, RoutedEventArgs e) =>
            _chart?.ToggleFibonacciTool();

        private void Chart_ManualToolStateChanged(object? sender, EventArgs e) =>
            RefreshLineToolButton();

        private void RefreshLineToolButton()
        {
            LineToolButton.Classes.Set("active", _chart?.IsLineToolActive == true);
            RectangleToolButton.Classes.Set("active", _chart?.IsRectangleToolActive == true);
            RiskRewardToolButton.Classes.Set("active", _chart?.IsRiskRewardToolActive == true);
            FibonacciToolButton.Classes.Set("active", _chart?.IsFibonacciToolActive == true);
        }

        public void ClickDebugPrevious(object? sender, RoutedEventArgs args)
        {
            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            _chart.LoadPrevious();
            SyncStrategy();
        }


        public void ClickDebugNext(object? sender, RoutedEventArgs args)
        {
            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            _chart.LoadNext();
            SyncStrategy();
        }


        public void ClickReplayPrevious(object? sender, RoutedEventArgs args)
        {
            _replayPlayback.Pause();
            AdvanceReplay(-1);
        }


        public void ClickReplayNext(object? sender, RoutedEventArgs args)
        {
            if (_replayPlayback.IsPlaying)
                return;

            AdvanceReplay(1);
        }

        private bool AdvanceReplay(int direction)
        {
            bool advanced = _chart?.StepReplay(direction) == true;
            SyncStrategy();
            return advanced;
        }

        private void SyncStrategy()
        {
            // After "Voir sur le graphique" the window may show older history: its last
            // bar is not the replay cursor, and syncing would rewind the visual run.
            if (_chart?.IsReplayCursorLoaded != false)
                _strategyBuilder.SyncReplay();
            SyncStrategyIndicators();
            _chart?.InvalidateVisual();
        }

        private void ApplyStrategyLayer()
        {
            if (_chart is not { } chart) return;
            var view = _strategyBuilder;
            var runner = view.DisplayedRunner;
            // The Strategy Builder's run, then the strategies added as indicators (each with its own settings).
            // No layer at all while there is nothing to draw.
            if (runner == null && view.MarketTest == null && _strategyIndicators is not { All.Count: > 0 })
            {
                chart.StrategyLayer = null;
                return;
            }
            chart.StrategyLayer = (context, plot, timeToX, priceToY) =>
            {
                if (runner != null)
                    StrategyChartLayer.Render(context, plot, timeToX, priceToY, runner, view.MarkerFilter, view.HighlightedAttempt,
                        chart.ActiveCandleDurationNanoseconds);
                DrawStrategyIndicators(context, plot, timeToX, priceToY);
                view.MarketTest?.Render(context, plot, timeToX, priceToY, chart.ActiveCandleDurationNanoseconds);
            };
        }

        /// <summary>
        /// Input of the strategy engine: the dataset's base series under the Replay cursor
        /// (whole loaded contract file for the fast backtest, copied for its worker thread),
        /// with the timeframe the chart displays. Without readable base data the chart's own
        /// bars are used, as before multi-timeframe support.
        /// </summary>
        private static StrategyReplayInput StrategyInput(CandleChartControl chart, bool wholeFile)
        {
            if (chart.BaseIntervalSeconds is int baseSeconds && chart.CaptureClosedBaseHistory() is { } bars)
                return new(wholeFile ? bars.ToArray() : bars, TimeframeCatalog.Nanoseconds(baseSeconds), chart.ChartTimeframeSeconds);
            return new(wholeFile ? chart.CaptureClosedFileHistory() : chart.CaptureClosedHistory(), chart.ActiveCandleDurationNanoseconds);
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
            if (_replayPlayback.IsPlaying)
                _replayPlayback.Pause();
            else
                _replayPlayback.Start();
        }


        private void ReplayPlayback_StateChanged(object? sender, EventArgs e)
        {
            bool isPlaying = _replayPlayback.IsPlaying;
            PlayIcon.IsVisible = !isPlaying;
            PauseIcon.IsVisible = isPlaying;

            if (isPlaying)
                PlayButton.Classes.Add("active");
            else
                PlayButton.Classes.Remove("active");

            NextButton.IsEnabled = !isPlaying && !InlineTimeframeManager.IsConverting;
            string action = isPlaying ? "Pause replay" : "Play replay";
            ToolTip.SetTip(PlayButton, action);
            AutomationProperties.SetName(PlayButton, action);
        }


        private void ReplaySpeedSelector_SelectionChanged(
            object? sender,
            SelectionChangedEventArgs e)
        {
            if (ReplaySpeedSelector.SelectedItem is not string selection ||
                selection.Length < 2 ||
                !double.TryParse(
                    selection.AsSpan(1),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double speed))
            {
                return;
            }

            _replayPlayback.SetSpeed(speed);
        }


        internal void Test_AdvanceReplayPlayback()
            => _replayPlayback.AdvanceOnce();


        private void ResetChartView_Click(object? sender, RoutedEventArgs args)
        {
            _chart?.ResetViewport();
        }


        private void BuyMarketOrder_Click(object? sender, RoutedEventArgs args)
        {
            _chart?.PlaceMarketOrderAtLastDisplayedPrice(SimulatedOrderSide.Buy);
        }


        private void SellMarketOrder_Click(object? sender, RoutedEventArgs args)
        {
            _chart?.PlaceMarketOrderAtLastDisplayedPrice(SimulatedOrderSide.Sell);
        }


        private void BuyLimitOrder_Click(object? sender, RoutedEventArgs args)
        {
            _chart?.PlaceLimitOrderAtContextPrice(SimulatedOrderSide.Buy);
        }


        private void SellLimitOrder_Click(object? sender, RoutedEventArgs args)
        {
            _chart?.PlaceLimitOrderAtContextPrice(SimulatedOrderSide.Sell);
        }


        private void CloseAllSimulatedOrders_Click(object? sender, RoutedEventArgs args)
        {
            _chart?.CloseAllSimulatedOrders();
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

            if (WindowManager.TryActivate(this, nameof(JumpToDateWindow)))
                return;
            var dialog = WindowManager.Open(this, new JumpToDateWindow(
                firstDate,
                lastDate,
                suggestedDate,
                suggestedTime), nameof(JumpToDateWindow));
            DateTime? selectedUtc = await dialog.Result;
            // The window is modeless: the chart may have been detached meanwhile.
            if (!selectedUtc.HasValue || _chart is null)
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
            if (WindowManager.TryActivate(this, nameof(JsonImportWindow)))
                return;
            string? initialSource = Directory.Exists(JsonImportWindow.OfficialMbp10SourceDirectory)
                ? JsonImportWindow.OfficialMbp10SourceDirectory
                : null;
            var window = WindowManager.Open(this,
                new JsonImportWindow(_datasetsRootDirectory, initialSource), nameof(JsonImportWindow));
            await window.Closed;
            if (IsVisible)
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
                _replayPlayback.Pause();
                if (_chart is not null &&
                    !_chart.SwitchTimeframe(
                        _defaultDataDirectory,
                        "1m",
                        preserveReplayState: false,
                        drawingContext: _defaultDataDirectory))
                {
                    throw new InvalidDataException(
                        "The default dataset could not be loaded before deletion.");
                }

                _activeBaseDirectory = _defaultDataDirectory;
                _activeBaseInterval = CandleIntervalSpec.Create(60);
                _activeTimeframeSlug = "1m";
                _replayTimeframeSlug = "1m";
                ApplyGraphIndicators();
                LocalDatasetCatalog.Delete(_datasetsRootDirectory, choice.Directory);
                RefreshDatasetChoices();
                RefreshTimeframeChoices();
                ConfigureTimeframeManager();
                ConfigureChartReplay();
                ConfigureCvdChart();
                ConfigurePresetTrades();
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
                _replayPlayback.Pause();
                if (_chart is not null && !_chart.SwitchTimeframe(
                        choice.Directory,
                        choice.BaseInterval.Slug,
                        preserveReplayState: false,
                        drawingContext: choice.Directory))
                    throw new InvalidDataException("The selected dataset is incomplete or unavailable.");

                _activeBaseDirectory = choice.Directory;
                _activeBaseInterval = choice.BaseInterval;
                _activeTimeframeSlug = choice.BaseInterval.Slug;
                _replayTimeframeSlug = choice.BaseInterval.Slug;
                ApplyGraphIndicators();
                RefreshTimeframeChoices();
                ConfigureTimeframeManager();
                ConfigureChartReplay();
                ConfigureCvdChart();
                ConfigurePresetTrades();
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
                    new(
                        "default",
                        _defaultDataDirectory,
                        CandleIntervalSpec.Create(60),
                        false,
                        SourceSchema: "ohlcv")
                };
                choices.AddRange(LocalDatasetCatalog.List(_datasetsRootDirectory).Select(dataset =>
                    new DatasetChoice(
                        dataset.Manifest.Name,
                        dataset.DirectoryPath,
                        CandleIntervalSpec.Create(dataset.Manifest.BaseIntervalSeconds),
                        true,
                        dataset.Manifest.PrimarySymbol,
                        dataset.Manifest.SourceSchema)));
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
            string? PrimarySymbol = null,
            string SourceSchema = "ohlcv")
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
                ApplyGraphIndicators();
                RefreshActiveIndicatorViews();
                RefreshTimeframeQuickButtonsFromSelector();
                ConfigureTimeframeManager();
                ConfigureChartReplay();
                ConfigureCvdChart();
                ConfigurePresetTrades();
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


        private void OpenSellOrderTicket_Click(
            object? sender,
            RoutedEventArgs e) =>
            OpenOrderTicket(SimulatedOrderSide.Sell);


        private void OpenBuyOrderTicket_Click(
            object? sender,
            RoutedEventArgs e) =>
            OpenOrderTicket(SimulatedOrderSide.Buy);


        private void OpenOrderTicket(SimulatedOrderSide side)
        {
            SettingsPanel.IsVisible = false;
            DebugPanel.IsVisible = false;
            _bottomWorkspace.CollapseForOverlay();
            _chartIndicatorWorkspace.CollapseForOverlay();
            _chart?.CancelLimitDraft();
            string instrument = DatasetSelector.SelectedItem?.ToString() ?? "NQ";
            OrderTicket.Open(
                side,
                instrument,
                _chart?.GetCurrentOrderPriceFixed() ?? 0);
            Dispatcher.UIThread.Post(
                OrderTicket.InvalidateVisual,
                DispatcherPriority.Render);
        }


        private void OrderTicket_SubmitRequested(object? sender, EventArgs e)
        {
            bool submitted = OrderTicket.SelectedType switch
            {
                OrderTicketType.Market =>
                    _chart?.PlaceMarketOrderAtLastDisplayedPrice(
                        OrderTicket.SelectedSide,
                        stopLossTicks: OrderTicket.EnabledStopLossTicks,
                        takeProfitTicks: OrderTicket.EnabledTakeProfitTicks,
                        quantity: OrderTicket.Quantity) == true,
                OrderTicketType.Limit =>
                    _chart?.ConfirmLimitDraft(
                        OrderTicket.SelectedSide,
                        OrderTicket.EntryPriceFixed,
                        OrderTicket.EnabledStopLossTicks,
                        OrderTicket.EnabledTakeProfitTicks,
                        OrderTicket.Quantity) == true,
                _ => false
            };
            if (!submitted)
            {
                return;
            }

            OrderTicket.Close();
        }


        private void OrderTicket_ConfigurationChanged(object? sender, EventArgs e)
        {
            if (_chart is null)
                return;

            if (OrderTicket.SelectedType == OrderTicketType.Limit)
            {
                _chart.BeginOrUpdateLimitDraft(
                    OrderTicket.SelectedSide,
                    OrderTicket.EntryPriceFixed,
                    OrderTicket.Quantity);
                _chart.SynchronizeLimitDraftExits(
                    OrderTicket.EnabledStopLossTicks,
                    OrderTicket.EnabledTakeProfitTicks);
            }
            else
            {
                _chart.CancelLimitDraft();
            }
        }


        private void OrderTicket_CloseRequested(object? sender, EventArgs e)
        {
            _chart?.CancelLimitDraft();
            _bottomWorkspace.RestoreAfterOverlay();
            _chartIndicatorWorkspace.RestoreAfterOverlay();
        }


        private void Chart_LimitDraftPriceChanged(long priceFixed) =>
            OrderTicket.UpdateLimitPriceFromChart(priceFixed);


        private void Chart_LimitDraftExitTicksChanged(
            SimulatedOrderAxisKind kind,
            int? ticks) =>
            OrderTicket.UpdateLimitExitFromChart(kind, ticks);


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
            RestartStrategyIndicators();
        }


        private void OpenPatternEditor(PatternDocument? document)
        {
            IndicatorMenuButton.Flyout?.Hide();
            var builder = new PriceActionPatternBuilderCanvas
            {
                PatternStorage = _patterns, MarketChart = () => _chart
            };
            var editor = new PopupWindow
            {
                Title = "Pattern Builder", Width = 1100, Height = 760, Content = builder
            };
            if (document != null) editor.Opened += (_, _) => builder.OpenDefinition(document);
            WindowManager.Open(this, editor);
        }

        private void PopulateIndicatorMenu(Flyout flyout)
        {
            var items = new StackPanel
            {
                Spacing = 2,
                MinWidth = 250
            };
            var header = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 7,
                Margin = new Thickness(8, 4, 8, 6)
            };
            header.Children.Add(new Lucide
            {
                Icon = LucideIconNames.ChartNoAxesCombined,
                Width = 14,
                Height = 14,
                StrokeThickness = 1.5,
                StrokeBrush = Application.Current?.FindResource(
                    "Color.Accent") as Avalonia.Media.IBrush
            });
            var title = new TextBlock
            {
                Text = "INDICATORS",
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            title.Classes.Add("indicator-picker-title");
            header.Children.Add(title);
            items.Children.Add(header);
            foreach (ChartIndicatorDefinition definition in
                     ChartIndicatorCatalog.Definitions)
            {
                var toggle = new ToggleButton
                {
                    Content = definition.Name,
                    MinWidth = 230,
                    IsChecked = _activeIndicatorKeys.Contains(definition.Key)
                };
                toggle.Classes.Add("indicator-choice");
                toggle.Click += (_, _) =>
                {
                    if (toggle.IsChecked == true)
                    {
                        ActivateIndicator(definition.Key);
                    }
                    else
                    {
                        RemoveIndicator(definition.Key);
                    }
                };
                items.Children.Add(toggle);
            }

            var presetSeparator = new Border();
            presetSeparator.Classes.Add("indicator-picker-separator");
            items.Children.Add(presetSeparator);
            items.Children.Add(IndicatorPresetMenuSection());

            if (_chart?.PatternIndicators is { } patterns)
            {
                var separator = new Border();
                separator.Classes.Add("indicator-picker-separator");
                items.Children.Add(separator);
                items.Children.Add(new PatternIndicatorPicker(_patterns, patterns, OpenPatternEditor));
            }

            var strategySeparator = new Border();
            strategySeparator.Classes.Add("indicator-picker-separator");
            items.Children.Add(strategySeparator);
            items.Children.Add(StrategyIndicatorMenuSection());

            var scroller = new ScrollViewer
            {
                MaxHeight = 420,
                MinWidth = 266,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives
                    .ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives
                    .ScrollBarVisibility.Disabled,
                Content = items
            };
            var surface = new Border
            {
                Child = scroller
            };
            surface.Classes.Add("indicator-picker-surface");
            flyout.Content = surface;
        }


        private void IndicatorPresetButton_Click(object? sender, RoutedEventArgs e) =>
            OpenIndicatorPresets();

        private IndicatorPresetLibrary? _indicatorPresets;
        private IndicatorPresetStore? _indicatorPresetStore = new();

        private IndicatorPresetLibrary IndicatorPresets()
        {
            if (_indicatorPresets is null)
            {
                try { _indicatorPresets = _indicatorPresetStore!.Load(); }
                catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException or InvalidDataException
                                                      or UnauthorizedAccessException)
                {
                    // An unreadable library is never overwritten: this session works in memory on the defaults.
                    Debug.WriteLine("Indicator presets unreadable: " + exception.Message);
                    _indicatorPresets = new IndicatorPresetLibrary();
                    _indicatorPresetStore = null;
                }
            }
            return _indicatorPresets;
        }

        private void OpenIndicatorPresets() =>
            WindowManager.OpenOrActivate(this, nameof(IndicatorPresetWindow), () =>
            {
                var window = new IndicatorPresetWindow(IndicatorPresets(), _indicatorPresetStore, IndicatorPreviewSourceFromChart);
                window.AddToChartRequested += preset => AddIndicatorPreset(preset.Id);
                window.Changed += RefreshIndicatorPresetInstances;
                return window;
            });

        // Candles of the main chart (whole loaded contract file, up to the replay cursor) and their dataset.
        private IndicatorPreviewSource? IndicatorPreviewSourceFromChart()
        {
            if (_chart is null) return null;
            var candles = _chart.CaptureClosedFileHistory()
                .Select(c => new IndicatorCandle(c.TimestampNanoseconds, (double)c.Open, (double)c.High, (double)c.Low, (double)c.Close, (double)c.Volume))
                .ToArray();
            if (candles.Length == 0) return null;
            var dataset = DatasetSelector.SelectedItem as DatasetChoice;
            string label = $"{dataset?.ToString() ?? "NQ"} · {_chart.TimeframeDisplayName}";
            return new IndicatorPreviewSource(label, candles, _chart.ActiveCandleDurationNanoseconds,
                dataset?.Directory, dataset?.SourceSchema);
        }

        private void PriceActionButton_Click(object? sender, RoutedEventArgs e) =>
            OpenPriceActionManager();

        /// <summary>The Strategy Builder, shown in its own window (one instance, reopened with its state).</summary>
        internal StrategyBuilderView StrategyBuilder => _strategyBuilder;

        private void StrategyBuilderButton_Click(object? sender, RoutedEventArgs e) =>
            OpenStrategyBuilder();

        internal PopupHandle OpenStrategyBuilder() =>
            WindowManager.OpenOrActivate(this, nameof(StrategyBuilderWindow), () => new StrategyBuilderWindow(_strategyBuilder));


        private void OpenPriceActionManager() =>
            WindowManager.OpenOrActivate(this, nameof(PriceActionManagerWindow), () =>
            {
                var manager = new PriceActionManagerWindow();
                var builder = manager.FindControl<PriceActionPatternBuilderCanvas>("PatternBuilderCanvas")!;
                builder.PatternStorage = _patterns;
                builder.MarketChart = () => _chart;
                return manager;
            });


        private void ActivateIndicator(string key)
        {
            ChartIndicatorDefinition? definition = ChartIndicatorCatalog.Find(key);
            if (definition is null || !_activeIndicatorKeys.Add(definition.Key))
                return;

            if (definition.Placement == ChartIndicatorPlacement.Chart)
            {
                _activeGraphIndicators.Add(
                    definition.Key,
                    definition.CreateGraphIndicator!());
                if (definition.Key == "footprint") ConnectFootprint();
                ApplyGraphIndicators();
            }
            else
            {
                _chartIndicatorWorkspace.SetAvailable(true);
                ConfigureCvdChart();
            }
            RefreshActiveIndicatorViews();
        }


        private void RemoveIndicator(string key)
        {
            if (key.StartsWith(PresetKeyPrefix, StringComparison.Ordinal))
            {
                RemoveIndicatorPreset(key);
                return;
            }
            if (IsStrategyKey(key, out var strategyInstance))
            {
                _strategyIndicators?.Remove(strategyInstance);
                return;
            }
            if (key.StartsWith("pattern:", StringComparison.Ordinal) &&
                Guid.TryParse(key.AsSpan("pattern:".Length), out var patternId))
            {
                // One instance is removed; the other instances of the definition stay.
                if (_chart?.PatternIndicators is { } patterns)
                {
                    if (patterns.Find(patternId) != null) patterns.RemoveInstance(patternId);
                    else patterns.Remove(patternId);
                }
                return;
            }
            ChartIndicatorDefinition? definition = ChartIndicatorCatalog.Find(key);
            if (definition is null || !_activeIndicatorKeys.Remove(definition.Key))
                return;

            if (definition.Placement == ChartIndicatorPlacement.Chart)
            {
                if (definition.Key == "footprint") ActiveFootprint?.Connect(null, null, null, null);
                _activeGraphIndicators.Remove(definition.Key);
                ApplyGraphIndicators();
            }
            else
            {
                CvdChart.Deactivate();
                _chartIndicatorWorkspace.SetAvailable(HasPanelIndicator());
            }
            RefreshActiveIndicatorViews();
        }


        private FootprintIndicator? ActiveFootprint =>
            _activeGraphIndicators.GetValueOrDefault("footprint") as FootprintIndicator;

        private void ConnectFootprint()
        {
            var dataset = DatasetSelector.SelectedItem as DatasetChoice;
            ActiveFootprint?.Connect(dataset?.Directory, dataset?.SourceSchema, dataset?.PrimarySymbol,
                () => _chart?.InvalidateVisual());
        }

        private void ApplyGraphIndicators()
        {
            if (_chart is null)
                return;
            IEnumerable<IGraphIndicator> standard = ChartIndicatorCatalog.Definitions
                .Where(definition => definition.Placement == ChartIndicatorPlacement.Chart)
                .Select(definition => _activeGraphIndicators.GetValueOrDefault(definition.Key))
                .OfType<IGraphIndicator>();
            _chart.SetGraphIndicators(standard.Concat(_presetInstances.Values));
        }


        private string TimeframeTag(int? seconds)
        {
            if (seconds is int value) return TimeframeCatalog.Label(value);
            int chart = _chart?.ChartTimeframeSeconds ?? 60;
            return $"{TimeframeCatalog.Label(chart)} · graphique";
        }

        private void RefreshActiveIndicatorViews()
        {
            var chartItems = ChartIndicatorCatalog.Definitions
                .Where(definition =>
                    definition.Placement == ChartIndicatorPlacement.Chart &&
                    _activeIndicatorKeys.Contains(definition.Key))
                .Select(definition => new ActiveIndicatorItem(definition.Key,
                    $"{definition.Name} [{TimeframeTag(_activeGraphIndicators.TryGetValue(definition.Key, out var indicator) ? _chart?.GraphIndicatorTimeframe(indicator) : null)}]"))
                .ToList();
            if (_chart?.PatternIndicators is { } patterns)
            {
                foreach (var instance in patterns.All
                             .Select(item => (Item: item, Name: _chart.RectangleName(item.DefinitionId) ?? "?"))
                             .OrderBy(pair => pair.Name, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(pair => pair.Item.TimeframeSeconds ?? 0))
                {
                    var item = instance.Item;
                    string tag = TimeframeTag(item.TimeframeSeconds);
                    if (item.TimeframeSeconds is int fixedSeconds && _chart.FixedSession(fixedSeconds).Error != null)
                        tag += " · indisponible";
                    string name = $"{instance.Name} [{tag}]";
                    chartItems.Add(new ActiveIndicatorItem($"pattern:{item.InstanceId}",
                        item.Visible ? name : $"{name} (masqué)", CanDuplicate: true));
                }
            }
            chartItems.AddRange(StrategyIndicatorItems());
            foreach (var (key, instance) in _presetInstances)
            {
                string tag = TimeframeTag(_chart?.GraphIndicatorTimeframe(instance));
                chartItems.Add(new ActiveIndicatorItem(key, $"{instance.Name} [{tag}]{PresetStatus(instance)}"));
            }
            ChartActiveIndicators.SetItems(chartItems);
            PanelActiveIndicators.SetItems(ChartIndicatorCatalog.Definitions
                .Where(definition =>
                    definition.Placement == ChartIndicatorPlacement.Panel &&
                    _activeIndicatorKeys.Contains(definition.Key))
                .Select(definition => (definition.Key, definition.Name)));
        }

        /// <summary>Right click → Paramètres on the active indicator list: common settings window of the instance.</summary>
        internal async System.Threading.Tasks.Task OpenIndicatorSettings(string key)
        {
            if (_chart is null) return;
            var request = IndicatorSettingsRequestFor(key);
            if (request is null) return;
            var handle = WindowManager.Open(this, new IndicatorSettingsWindow(request), $"indicator-settings:{key}");
            if (await handle.Result is IndicatorSettings settings) ApplyIndicatorSettings(key, settings);
        }

        internal IndicatorSettingsRequest? IndicatorSettingsRequestFor(string key)
        {
            if (_chart is null) return null;
            int chart = _chart.ChartTimeframeSeconds;
            int? baseSeconds = _chart.BaseIntervalSeconds;
            if (IsStrategyKey(key, out var strategyInstance)) return StrategySettingsRequest(strategyInstance);
            if (key.StartsWith("pattern:", StringComparison.Ordinal) &&
                Guid.TryParse(key.AsSpan("pattern:".Length), out var instanceId))
            {
                if (_chart.PatternIndicators?.Find(instanceId) is not { } instance) return null;
                return new IndicatorSettingsRequest(_chart.RectangleName(instance.DefinitionId) ?? "Pattern",
                    new IndicatorSettings(instance.Visible, instance.MaxOccurrences, instance.TimeframeSeconds),
                    chart, baseSeconds, HasVisibility: true, HasOccurrenceLimit: true);
            }
            if (_presetInstances.TryGetValue(key, out var preset))
                return new IndicatorSettingsRequest(preset.Name,
                    new IndicatorSettings(true, null, _chart.GraphIndicatorTimeframe(preset)), chart, baseSeconds,
                    HasVisibility: false, HasOccurrenceLimit: false);
            if (ChartIndicatorCatalog.Find(key) is not { } definition) return null;
            if (definition.Placement != ChartIndicatorPlacement.Chart ||
                !_activeGraphIndicators.TryGetValue(definition.Key, out var indicator))
                return new IndicatorSettingsRequest(definition.Name, new IndicatorSettings(true, null, null), chart, baseSeconds,
                    HasVisibility: false, HasOccurrenceLimit: false,
                    FixedTimeframeReason: "Cet indicateur de panneau suit le timeframe du graphique (agrégation dédiée).");
            if (indicator is FootprintIndicator footprint)
                return new IndicatorSettingsRequest(definition.Name,
                    new IndicatorSettings(true, null, null, footprint.Options), chart, baseSeconds,
                    false, false, "Footprint suit les bougies du graphique.");
            return new IndicatorSettingsRequest(definition.Name,
                new IndicatorSettings(true, null, _chart.GraphIndicatorTimeframe(indicator)), chart, baseSeconds,
                HasVisibility: false, HasOccurrenceLimit: false);
        }

        /// <summary>Applies validated settings to one instance only, then refreshes the list.</summary>
        internal void ApplyIndicatorSettings(string key, IndicatorSettings settings)
        {
            if (_chart is null) return;
            try
            {
                if (key == "footprint" && settings.Footprint is { } options)
                    ActiveFootprint?.Configure(options);
                else if (IsStrategyKey(key, out var strategyInstance))
                    _strategyIndicators?.Configure(strategyInstance, settings.Visible, settings.MaxOccurrences);
                else if (key.StartsWith("pattern:", StringComparison.Ordinal) &&
                    Guid.TryParse(key.AsSpan("pattern:".Length), out var instanceId))
                    _chart.PatternIndicators?.Configure(instanceId, settings);
                else if ((_presetInstances.TryGetValue(key, out var presetIndicator) ? presetIndicator : null) is IGraphIndicator indicator ||
                         (ChartIndicatorCatalog.Find(key) is { Placement: ChartIndicatorPlacement.Chart } definition &&
                          _activeGraphIndicators.TryGetValue(definition.Key, out indicator)))
                {
                    if (settings.TimeframeSeconds is int seconds &&
                        TimeframeCatalog.Availability(seconds, _chart.BaseIntervalSeconds) is { IsAvailable: false } availability)
                        throw new InvalidOperationException($"{TimeframeCatalog.Label(seconds)} indisponible : {availability.Reason}");
                    _chart.SetGraphIndicatorTimeframe(indicator, settings.TimeframeSeconds);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException || PatternDefinitionStore.IsDefinitionError(exception))
            {
                DebugMessage.Write($"Indicator settings refused: {exception.Message}");
            }
            RefreshActiveIndicatorViews();
        }

        private void DuplicateIndicator(string key)
        {
            if (IsStrategyKey(key, out var strategyInstance))
            {
                if (_strategyIndicators?.Find(strategyInstance) is { } existing)
                {
                    _strategyIndicators.Add(existing.StrategyId, existing);
                    SyncStrategyIndicators();
                }
                return;
            }
            if (_chart?.PatternIndicators is not { } patterns ||
                !key.StartsWith("pattern:", StringComparison.Ordinal) ||
                !Guid.TryParse(key.AsSpan("pattern:".Length), out var instanceId) ||
                patterns.Find(instanceId) is not { } instance)
                return;
            try { patterns.AddInstance(instance.DefinitionId, instance.TimeframeSeconds, instance); }
            catch (Exception exception) when (exception is InvalidOperationException || PatternDefinitionStore.IsDefinitionError(exception))
            {
                DebugMessage.Write($"Indicator duplication refused: {exception.Message}");
            }
        }

        internal void Test_DuplicateIndicator(string key) => DuplicateIndicator(key);

        internal void Test_ActivateIndicator(string key) => ActivateIndicator(key);
        internal void Test_RemoveIndicator(string key) => RemoveIndicator(key);
        private void ConfigureCvdChart()
        {
            if (!_activeIndicatorKeys.Contains("cvd"))
                return;
            if (DatasetSelector.SelectedItem is not DatasetChoice dataset ||
                !CandleIntervalSpec.TryParseSlug(
                    _activeTimeframeSlug,
                    out CandleIntervalSpec interval))
            {
                return;
            }

            CvdChart.ConfigureDataset(
                dataset.Directory,
                dataset.SourceSchema,
                interval.Seconds,
                dataset.PrimarySymbol);
        }


        private void TimeframeManager_CachesChanged(object? sender, EventArgs e)
        {
            RefreshTimeframeChoices();
            ConfigureChartReplay();
        }


        private void TimeframeManager_BusyStateChanged(object? sender, EventArgs e)
        {
            bool isEnabled = !InlineTimeframeManager.IsConverting;
            if (!isEnabled)
                _replayPlayback.Pause();

            DatasetSelector.IsEnabled = isEnabled;
            ReplayTimeframeSelector.IsEnabled = isEnabled;
            ReplaySpeedSelector.IsEnabled = isEnabled;
            TimeframeQuickButtons.IsEnabled = isEnabled;
            ImportDatasetButton.IsEnabled = isEnabled;
            PreviousButton.IsEnabled = isEnabled;
            PlayButton.IsEnabled = isEnabled;
            NextButton.IsEnabled = isEnabled && !_replayPlayback.IsPlaying;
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


        private void BottomWorkspace_StateChanged(object? sender, EventArgs e)
        {
            BottomWorkspacePanel.SetDetached(_bottomWorkspace.IsDetached);
            BottomWorkspacePanel.SetCollapsed(_bottomWorkspace.IsCollapsed);
        }


        private void ChartIndicatorWorkspace_StateChanged(
            object? sender,
            EventArgs e)
        {
            ChartIndicatorPanel.SetDetached(
                _chartIndicatorWorkspace.IsDetached);
            ChartIndicatorPanel.SetCollapsed(
                _chartIndicatorWorkspace.IsCollapsed);
        }


        private void Chart_SimulatedOrderStatisticsChanged(
            SimulatedOrderStatistics statistics) =>
            RefreshOrderStatistics(statistics);


        private void RefreshOrderStatistics(SimulatedOrderStatistics statistics)
        {
            StopLossCountText.Text = statistics.StopLossCount.ToString(
                CultureInfo.InvariantCulture);
            StopLossPercentageText.Text = statistics.StopLossPercentage.ToString(
                "0.0 ' %'",
                CultureInfo.InvariantCulture);
            TakeProfitCountText.Text = statistics.TakeProfitCount.ToString(
                CultureInfo.InvariantCulture);
            TakeProfitPercentageText.Text = statistics.TakeProfitPercentage.ToString(
                "0.0 ' %'",
                CultureInfo.InvariantCulture);
            InvalidTradeCountText.Text = statistics.InvalidCount.ToString(
                CultureInfo.InvariantCulture);
            InvalidTradePercentageText.Text = statistics.InvalidPercentage.ToString(
                "0.0 ' %'",
                CultureInfo.InvariantCulture);
            NetOutcomeValueText.Text =
                (statistics.NetStopLossTakeProfitValueFixed /
                    (decimal)MarketDataFormat.FixedPointScale)
                .ToString("0.00", CultureInfo.InvariantCulture);
        }


        private void ResetOrderStatistics_Click(object? sender, RoutedEventArgs e)
        {
            if (_chart is not null)
                _chart.ResetSimulatedOrderStatistics();
            else
                RefreshOrderStatistics(default);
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
