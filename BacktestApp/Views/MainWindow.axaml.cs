using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Indicators;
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
        private readonly PriceActionConfigurationStore _priceActionConfigurations = new();
        private readonly Dictionary<Guid, PriceActionGraphIndicatorAdapter>
            _priceActionGraphIndicators = [];
        private readonly PriceActionWorkspaceRuntime _priceActionRuntime = new();
        private readonly PriceActionWorkspacePersistence _priceActionPersistence;
        private readonly HashSet<Guid> _selectedPriceActionWorkspaceIds = [];
        private readonly Dictionary<Guid, PriceActionWorkspaceGraph>
            _activeSavedPriceActionGraphs = [];
        private Guid? _activePriceActionWorkspaceId;
        private PriceActionManagerWindow? _priceActionManager;
        private StrategyDefinition? _activeStrategy;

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
        internal PriceActionConfigurationStore Test_PriceActionConfigurations =>
            _priceActionConfigurations;
        internal PriceActionManagerWindow? Test_PriceActionManager => _priceActionManager;
        internal PriceActionWorkspaceRuntime Test_PriceActionRuntime => _priceActionRuntime;
        internal IReadOnlyList<SavedPriceActionWorkspace> Test_SavedPriceActionWorkspaces =>
            _priceActionPersistence.LoadAll();
        internal IReadOnlyCollection<Guid> Test_SelectedPriceActionWorkspaceIds =>
            _selectedPriceActionWorkspaceIds;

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
            _priceActionPersistence = new PriceActionWorkspacePersistence(
                priceActionStorageDirectory);
            _patterns = PatternDefinitionStore.Shared(priceActionStorageDirectory);
            InitializeComponent();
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
            var indicatorMenu = new Flyout();
            indicatorMenu.FlyoutPresenterClasses.Add("indicator-picker");
            indicatorMenu.Opening += (_, _) => PopulateIndicatorMenu(indicatorMenu);
            indicatorMenu.Closed += (_, _) => indicatorMenu.Content = null;
            IndicatorMenuButton.Flyout = indicatorMenu;
            PanelActiveIndicators.RemoveRequested += RemoveIndicator;
            _chartIndicatorWorkspace.SetAvailable(false);
            _replayPlayback = new ReplayPlaybackController(
                () => AdvanceReplayAndRefreshStrategy(1));
            _replayPlayback.StateChanged += ReplayPlayback_StateChanged;
            CvdChart.TimeViewportInteraction += (_, _) => _chart?.InvalidateVisual();
            OrderTicket.SubmitRequested += OrderTicket_SubmitRequested;
            OrderTicket.ConfigurationChanged += OrderTicket_ConfigurationChanged;
            OrderTicket.CloseRequested += OrderTicket_CloseRequested;
            WorkspaceStrategyBuilder.StrategyCreated += StrategyBuilder_StrategyCreated;
            WorkspaceStrategyBuilder.StrategyReset += StrategyBuilder_StrategyReset;
            _priceActionConfigurations.Changed += PriceActionConfigurations_Changed;
            _priceActionConfigurations.DocumentMetadataChanged +=
                PriceActionDocumentMetadata_Changed;
            LoadStartupPriceActionWorkspace();
            Closing += (_, _) =>
            {
                _priceActionConfigurations.Changed -= PriceActionConfigurations_Changed;
                _priceActionConfigurations.DocumentMetadataChanged -=
                    PriceActionDocumentMetadata_Changed;
                _bottomWorkspace.Dispose();
                _chartIndicatorWorkspace.Dispose();
                CvdChart.Dispose();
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
                _chart.LimitDraftPriceChanged -= Chart_LimitDraftPriceChanged;
                _chart.LimitDraftExitTicksChanged -= Chart_LimitDraftExitTicksChanged;
                _chart.SimulatedOrderStatisticsChanged -=
                    Chart_SimulatedOrderStatisticsChanged;
            }
            _chart = (CandleChartControl)sender!;
            CvdChart.TimeViewport = _chart.TimeViewport;
            _chart.RewindModeChanged += Chart_RewindModeChanged;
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
            RefreshStrategyResult();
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
                chart.LimitDraftPriceChanged -= Chart_LimitDraftPriceChanged;
                chart.LimitDraftExitTicksChanged -= Chart_LimitDraftExitTicksChanged;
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
            RefreshStrategyResult();
        }


        public void ClickDebugNext(object? sender, RoutedEventArgs args)
        {
            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            _chart.LoadNext();
            RefreshStrategyResult();
        }


        public void ClickReplayPrevious(object? sender, RoutedEventArgs args)
        {
            _replayPlayback.Pause();
            AdvanceReplayAndRefreshStrategy(-1);
        }


        public void ClickReplayNext(object? sender, RoutedEventArgs args)
        {
            if (_replayPlayback.IsPlaying)
                return;

            AdvanceReplayAndRefreshStrategy(1);
        }

        private bool AdvanceReplayAndRefreshStrategy(int direction)
        {
            bool advanced = _chart?.StepReplay(direction) == true;
            RefreshStrategyResult();
            return advanced;
        }

        private void StrategyBuilder_StrategyCreated(StrategyDefinition strategy)
        {
            _activeStrategy = strategy;
            RefreshStrategyResult();
        }

        private void StrategyBuilder_StrategyReset()
        {
            _activeStrategy = null;
            RefreshStrategyResult();
        }

        private void RefreshStrategyResult()
        {
            if (_activeStrategy is null)
            {
                DebugStrategyResultText.Text = "Aucune stratégie active.";
                return;
            }
            if (_chart is null ||
                !_chart.TryGetLastDisplayedStrategyContext(out StrategyEvaluationContext context))
            {
                DebugStrategyResultText.Text =
                    $"{_activeStrategy.Name} : données indisponibles";
                return;
            }

            bool result = _activeStrategy.Evaluate(context);
            DebugStrategyResultText.Text =
                $"{_activeStrategy.Name} : {(result ? "TRUE" : "FALSE")}";
            DebugMessage.Write(
                $"Strategy '{_activeStrategy.Name}' result: {(result ? "TRUE" : "FALSE")}");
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
                _replayPlayback.Pause();
                if (_chart is not null &&
                    !_chart.SwitchTimeframe(
                        _defaultDataDirectory,
                        "1m",
                        preserveReplayState: false))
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
                        preserveReplayState: false))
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
                RefreshTimeframeQuickButtonsFromSelector();
                ConfigureTimeframeManager();
                ConfigureChartReplay();
                ConfigureCvdChart();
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
        }


        private void OpenPatternEditor(PatternDocument? document)
        {
            IndicatorMenuButton.Flyout?.Hide();
            var builder = new PriceActionPatternBuilderCanvas
            {
                PatternStorage = _patterns, MarketChart = () => _chart
            };
            var editor = new Window
            {
                Title = "Pattern Builder", Width = 1100, Height = 760,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = builder
            };
            if (document != null) editor.Opened += (_, _) => builder.OpenDefinition(document);
            _ = editor.ShowDialog(this);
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

            if (_chart?.PatternIndicators is { } patterns)
            {
                var separator = new Border();
                separator.Classes.Add("indicator-picker-separator");
                items.Children.Add(separator);
                items.Children.Add(new PatternIndicatorPicker(_patterns, patterns, OpenPatternEditor));
            }

            IReadOnlyList<SavedPriceActionWorkspace> savedWorkspaces =
                LoadSavedPriceActionWorkspaces();
            if (savedWorkspaces.Count > 0)
            {
                var separator = new Border();
                separator.Classes.Add("indicator-picker-separator");
                items.Children.Add(separator);
                var section = new TextBlock
                {
                    Text = "PRICE ACTION STUDIO",
                    Margin = new Thickness(10, 0, 8, 4)
                };
                section.Classes.Add("indicator-picker-section");
                items.Children.Add(section);
            }
            foreach (SavedPriceActionWorkspace workspace in savedWorkspaces)
            {
                var toggle = new ToggleButton
                {
                    Content = workspace.Name,
                    MinWidth = 180,
                    IsChecked = _selectedPriceActionWorkspaceIds.Contains(workspace.Id)
                };
                toggle.Classes.Add("indicator-choice");
                toggle.Click += (_, _) =>
                {
                    try
                    {
                        SetSavedPriceActionWorkspaceSelected(workspace, toggle.IsChecked == true);
                    }
                    catch (System.Text.Json.JsonException error)
                    {
                        toggle.IsChecked = false;
                        toggle.Content = $"{workspace.Name} (incompatible)";
                        ToolTip.SetTip(toggle, error.Message);
                    }
                };
                var delete = new Button
                {
                    Content = new Lucide
                    {
                        Icon = LucideIconNames.Trash2,
                        Width = 14,
                        Height = 14,
                        StrokeThickness = 1.5
                    },
                    Tag = workspace.Id,
                    Width = 30,
                    Height = 28,
                    Padding = new Thickness(0)
                };
                delete.Classes.Add("terminal-icon");
                delete.Classes.Add("indicator-delete");
                AutomationProperties.SetName(
                    delete,
                    $"Delete Price Action indicator {workspace.Name}");
                delete.Click += (_, _) =>
                {
                    DeleteSavedPriceActionWorkspace(workspace.Id);
                    flyout.Hide();
                };
                var row = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto")
                };
                row.Children.Add(toggle);
                Grid.SetColumn(delete, 1);
                row.Children.Add(delete);
                items.Children.Add(row);
            }

            var scroller = new ScrollViewer
            {
                MaxHeight = 340,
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


        private void PriceActionButton_Click(object? sender, RoutedEventArgs e) =>
            OpenPriceActionManager();


        private void OpenPriceActionManager()
        {
            if (_priceActionManager is not null)
            {
                _priceActionManager.Activate();
                return;
            }

            _priceActionManager = new PriceActionManagerWindow(
                _priceActionConfigurations,
                () => _priceActionRuntime.Preview,
                _priceActionPersistence);
            var builder = _priceActionManager.FindControl<PriceActionPatternBuilderCanvas>("PatternBuilderCanvas")!;
            builder.PatternStorage = _patterns;
            builder.MarketChart = () => _chart;
            _priceActionManager.WorkspaceSaved += workspace =>
            {
                _activePriceActionWorkspaceId = workspace.Id;
                _selectedPriceActionWorkspaceIds.Add(workspace.Id);
                SynchronizeActiveSavedPriceActionGraphs();
                ApplyGraphIndicators();
                RefreshActiveIndicatorViews();
            };
            _priceActionManager.WorkspaceReset += () =>
            {
                _activePriceActionWorkspaceId = null;
                _selectedPriceActionWorkspaceIds.Clear();
                _activeSavedPriceActionGraphs.Clear();
                ApplyGraphIndicators();
                RefreshActiveIndicatorViews();
            };
            _priceActionManager.Closed += (_, _) => _priceActionManager = null;
            _priceActionManager.Show(this);
        }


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
            if (key.StartsWith("pattern:", StringComparison.Ordinal) &&
                Guid.TryParse(key.AsSpan("pattern:".Length), out var patternId))
            {
                _chart?.PatternIndicators?.Remove(patternId);
                return;
            }
            if (string.Equals(key, "price-action-draft", StringComparison.Ordinal))
            {
                _activePriceActionWorkspaceId = null;
                _priceActionConfigurations.Reset();
                ApplyGraphIndicators();
                RefreshActiveIndicatorViews();
                return;
            }
            if (TryParsePriceActionIndicatorKey(key, out Guid workspaceId))
            {
                SavedPriceActionWorkspace? workspace = _priceActionPersistence.LoadAll()
                    .FirstOrDefault(item => item.Id == workspaceId);
                if (workspace is not null)
                {
                    SetSavedPriceActionWorkspaceSelected(workspace, false);
                }
                return;
            }
            ChartIndicatorDefinition? definition = ChartIndicatorCatalog.Find(key);
            if (definition is null || !_activeIndicatorKeys.Remove(definition.Key))
                return;

            if (definition.Placement == ChartIndicatorPlacement.Chart)
            {
                _activeGraphIndicators.Remove(definition.Key);
                ApplyGraphIndicators();
            }
            else
            {
                CvdChart.Deactivate();
                bool hasPanelIndicator = ChartIndicatorCatalog.Definitions.Any(item =>
                    item.Placement == ChartIndicatorPlacement.Panel &&
                    _activeIndicatorKeys.Contains(item.Key));
                _chartIndicatorWorkspace.SetAvailable(hasPanelIndicator);
            }
            RefreshActiveIndicatorViews();
        }


        private void ApplyGraphIndicators()
        {
            if (_chart is null)
                return;
            IEnumerable<IGraphIndicator> standard = ChartIndicatorCatalog.Definitions
                .Where(definition => definition.Placement == ChartIndicatorPlacement.Chart)
                .Select(definition => _activeGraphIndicators.GetValueOrDefault(definition.Key))
                .OfType<IGraphIndicator>();
            TimeSpan timeframe = CandleIntervalSpec.TryParseSlug(
                    _activeTimeframeSlug,
                    out CandleIntervalSpec interval)
                ? TimeSpan.FromSeconds(interval.Seconds)
                : TimeSpan.FromMinutes(1);
            bool renderEditor = ShouldRenderEditorPriceActionWorkspace();
            IEnumerable<IGraphIndicator> editor = !renderEditor
                ? []
                : new IGraphIndicator[] { _priceActionRuntime }
                    .Concat(_priceActionGraphIndicators.Values);
            if (renderEditor)
            {
                _priceActionRuntime.Configure(
                    _priceActionConfigurations.Items,
                    _priceActionConfigurations.Connections,
                    PriceActionWorkspaceCatalog.CreateDefault(),
                    _priceActionGraphIndicators,
                    timeframe,
                    NqFuturesContract.TickSizeFixed /
                    (decimal)MarketDataFormat.FixedPointScale);
            }
            foreach (PriceActionWorkspaceGraph graph in
                     _activeSavedPriceActionGraphs.Values)
            {
                graph.Configure(timeframe);
            }
            IEnumerable<IGraphIndicator> saved = _activeSavedPriceActionGraphs.Values
                .SelectMany(graph => graph.Indicators);
            _chart.SetGraphIndicators(standard.Concat(editor).Concat(saved));
        }


        private void PriceActionConfigurations_Changed(object? sender, EventArgs e)
        {
            Guid[] activeIds = _priceActionConfigurations.Items.Select(item => item.Id).ToArray();
            foreach (Guid obsolete in _priceActionGraphIndicators.Keys
                         .Where(id => !activeIds.Contains(id)).ToArray())
            {
                _priceActionGraphIndicators.Remove(obsolete);
            }

            foreach (PriceActionWorkspaceConfiguration configuration in
                     _priceActionConfigurations.Items)
            {
                if (_priceActionGraphIndicators.TryGetValue(
                        configuration.Id,
                        out PriceActionGraphIndicatorAdapter? adapter))
                {
                    adapter.ConfigureName(configuration.Name);
                    adapter.ConfigureDisplay(configuration.Display);
                }
                else
                {
                    _priceActionGraphIndicators.Add(
                        configuration.Id,
                        new PriceActionGraphIndicatorAdapter(
                            configuration.Name,
                            configuration.Display));
                }
            }

            ApplyGraphIndicators();
            RefreshActiveIndicatorViews();
        }


        private void PriceActionDocumentMetadata_Changed(object? sender, EventArgs e) =>
            RefreshActiveIndicatorViews();


        private void RefreshActiveIndicatorViews()
        {
            IEnumerable<(string Key, string Name)> chartItems = ChartIndicatorCatalog.Definitions
                .Where(definition =>
                    definition.Placement == ChartIndicatorPlacement.Chart &&
                    _activeIndicatorKeys.Contains(definition.Key))
                .Select(definition => (definition.Key, definition.Name));
            if (_priceActionConfigurations.Items.Count > 0 &&
                ShouldRenderEditorPriceActionWorkspace())
            {
                chartItems = chartItems.Append((
                    _activePriceActionWorkspaceId is Guid currentId
                        ? PriceActionIndicatorKey(currentId)
                        : "price-action-draft",
                    _priceActionConfigurations.DocumentName));
            }
            chartItems = chartItems.Concat(_activeSavedPriceActionGraphs.Values
                .OrderBy(graph => graph.Name, StringComparer.OrdinalIgnoreCase)
                .Select(graph => (PriceActionIndicatorKey(graph.Id), graph.Name)));
            if (_chart?.RectangleSession is { } session && _chart.PatternIndicators is { } patterns)
            {
                chartItems = chartItems.Concat(session.Patterns
                    .Where(pair => patterns.Instances.ContainsKey(pair.Key))
                    .OrderBy(pair => pair.Value.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(pair => ($"pattern:{pair.Key}", patterns.Instances[pair.Key].Visible
                        ? pair.Value.Name : $"{pair.Value.Name} (masqué)")));
            }
            ChartActiveIndicators.SetItems(chartItems);
            PanelActiveIndicators.SetItems(ChartIndicatorCatalog.Definitions
                .Where(definition =>
                    definition.Placement == ChartIndicatorPlacement.Panel &&
                    _activeIndicatorKeys.Contains(definition.Key))
                .Select(definition => (definition.Key, definition.Name)));
        }


        internal void Test_ActivateIndicator(string key) => ActivateIndicator(key);
        internal void Test_RemoveIndicator(string key) => RemoveIndicator(key);
        internal void Test_OpenPriceActionManager() => OpenPriceActionManager();
        internal void Test_ActivateSavedPriceActionWorkspace(Guid id)
        {
            SavedPriceActionWorkspace workspace = _priceActionPersistence.LoadAll()
                .First(item => item.Id == id);
            ActivateSavedPriceActionWorkspace(workspace);
        }
        internal void Test_SetSavedPriceActionWorkspaceSelected(Guid id, bool isSelected)
        {
            SavedPriceActionWorkspace workspace = _priceActionPersistence.LoadAll()
                .First(item => item.Id == id);
            SetSavedPriceActionWorkspaceSelected(workspace, isSelected);
        }
        internal void Test_DeleteSavedPriceActionWorkspace(Guid id) =>
            DeleteSavedPriceActionWorkspace(id);


        private void LoadStartupPriceActionWorkspace()
        {
            try
            {
                IReadOnlyList<SavedPriceActionWorkspace> active =
                    _priceActionPersistence.LoadActive();
                SavedPriceActionWorkspace? workspace = _priceActionPersistence.LoadStartup() ??
                    active.FirstOrDefault();
                foreach (SavedPriceActionWorkspace selected in active)
                {
                    _selectedPriceActionWorkspaceIds.Add(selected.Id);
                }
                if (workspace is not null &&
                    _selectedPriceActionWorkspaceIds.Contains(workspace.Id))
                {
                    try
                    {
                        ImportPriceActionWorkspace(workspace);
                    }
                    catch (System.Text.Json.JsonException error)
                    {
                        _selectedPriceActionWorkspaceIds.Remove(workspace.Id);
                        DebugMessage.Write($"Price Action workspace '{workspace.Name}' skipped: {error.Message}");
                    }
                }
                SynchronizeActiveSavedPriceActionGraphs();
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or
                InvalidDataException or ArgumentException or InvalidOperationException or
                KeyNotFoundException or System.Text.Json.JsonException or
                NotSupportedException)
            {
                DebugMessage.Write(
                    $"Price Action startup configuration ignored: {exception.Message}");
            }
        }


        private IReadOnlyList<SavedPriceActionWorkspace> LoadSavedPriceActionWorkspaces()
        {
            try
            {
                return _priceActionPersistence.LoadAll();
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                DebugMessage.Write(
                    $"Price Action saved indicators unavailable: {exception.Message}");
                return [];
            }
        }


        private void ActivateSavedPriceActionWorkspace(SavedPriceActionWorkspace workspace)
        {
            SetSavedPriceActionWorkspaceSelected(workspace, true);
        }


        private void SetSavedPriceActionWorkspaceSelected(
            SavedPriceActionWorkspace workspace,
            bool isSelected)
        {
            // Validate before persisting a selection that may reference a retired component.
            var graph = isSelected && _activePriceActionWorkspaceId != workspace.Id
                ? PriceActionWorkspaceGraph.Create(workspace) : null;
            _priceActionPersistence.SetActive(workspace.Id, isSelected);
            if (isSelected)
            {
                _selectedPriceActionWorkspaceIds.Add(workspace.Id);
                if (graph is not null)
                {
                    _activeSavedPriceActionGraphs[workspace.Id] = graph;
                }
            }
            else
            {
                _selectedPriceActionWorkspaceIds.Remove(workspace.Id);
                _activeSavedPriceActionGraphs.Remove(workspace.Id);
            }
            ApplyGraphIndicators();
            RefreshActiveIndicatorViews();
        }


        private void ImportPriceActionWorkspace(SavedPriceActionWorkspace workspace)
        {
            PriceActionWorkspaceDocumentSerializer.Import(
                workspace.Json,
                _priceActionConfigurations,
                PriceActionWorkspaceCatalog.CreateDefault());
            _priceActionConfigurations.SaveDocument(workspace.Json);
            _activePriceActionWorkspaceId = workspace.Id;
        }


        private void DeleteSavedPriceActionWorkspace(Guid id)
        {
            if (!_priceActionPersistence.Delete(id))
            {
                return;
            }
            _selectedPriceActionWorkspaceIds.Remove(id);
            _activeSavedPriceActionGraphs.Remove(id);
            if (_activePriceActionWorkspaceId == id)
            {
                _activePriceActionWorkspaceId = null;
                _priceActionConfigurations.Reset();
            }
            ApplyGraphIndicators();
            RefreshActiveIndicatorViews();
        }


        private bool ShouldRenderEditorPriceActionWorkspace() =>
            _priceActionConfigurations.Items.Count > 0 &&
            (_activePriceActionWorkspaceId is null ||
             _selectedPriceActionWorkspaceIds.Contains(
                 _activePriceActionWorkspaceId.Value));


        private void SynchronizeActiveSavedPriceActionGraphs()
        {
            IReadOnlyDictionary<Guid, SavedPriceActionWorkspace> saved =
                _priceActionPersistence.LoadAll().ToDictionary(item => item.Id);
            _activeSavedPriceActionGraphs.Clear();
            foreach (Guid id in _selectedPriceActionWorkspaceIds.ToArray())
            {
                if (id != _activePriceActionWorkspaceId &&
                    saved.TryGetValue(id, out SavedPriceActionWorkspace? workspace))
                {
                    try
                    {
                        _activeSavedPriceActionGraphs.Add(id, PriceActionWorkspaceGraph.Create(workspace));
                    }
                    catch (System.Text.Json.JsonException error)
                    {
                        _selectedPriceActionWorkspaceIds.Remove(id);
                        DebugMessage.Write($"Price Action workspace '{workspace.Name}' skipped: {error.Message}");
                    }
                }
            }
        }


        private static string PriceActionIndicatorKey(Guid id) =>
            $"price-action:{id:N}";


        private static bool TryParsePriceActionIndicatorKey(string key, out Guid id)
        {
            const string prefix = "price-action:";
            id = Guid.Empty;
            return key.StartsWith(prefix, StringComparison.Ordinal) &&
                   Guid.TryParseExact(key[prefix.Length..], "N", out id);
        }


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
