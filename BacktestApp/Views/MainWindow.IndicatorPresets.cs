using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.IndicatorPresets;
using DatasetTool;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BacktestApp.Views
{
    /// <summary>
    /// Indicator Presets on the main chart: instances (<see cref="IndicatorPresetChartIndicator"/>) added from the
    /// indicator menu or from the Indicator Preset window, drawn on the candles (overlay outputs) and in the
    /// « Indicator Presets » tab of the INDICATORS panel (panel outputs). Trades are read on demand from the trades,
    /// MBO or MBP-10 stores of the selected dataset, for the last days shown, and shared by every instance.
    /// </summary>
    public partial class MainWindow
    {
        internal const string PresetKeyPrefix = "preset:";

        private readonly Dictionary<string, IndicatorPresetChartIndicator> _presetInstances = new(StringComparer.Ordinal);
        private readonly Dictionary<DateOnly, TradeTape> _presetTrades = new();
        private readonly HashSet<DateOnly> _presetTradeDaysLoading = new();
        private string? _presetTradeDataset;
        private string? _presetTradeStatus;
        private CancellationTokenSource? _presetTradeLoading;

        internal IReadOnlyDictionary<string, IndicatorPresetChartIndicator> Test_PresetInstances => _presetInstances;

        internal IndicatorPresetPanelControl Test_IndicatorPresetPanel => IndicatorPresetPanel;

        internal Task? Test_PresetTradeLoading { get; private set; }

        /// <summary>Tests work on their own library, never on the user's file.</summary>
        internal void Test_SetIndicatorPresets(IndicatorPresetLibrary library)
        {
            _indicatorPresets = library;
            _indicatorPresetStore = null;
        }

        /// <summary>Adds an instance of a library preset to the main chart (its default parameters); returns its key.</summary>
        internal string? AddIndicatorPreset(Guid presetId)
        {
            var library = IndicatorPresets();
            if (library.Get(presetId) is not { } preset) return null;
            IndicatorPresetChartIndicator instance;
            try { instance = CreatePresetInstance(Guid.NewGuid(), preset); }
            catch (IndicatorCompileException exception)
            {
                DebugMessage.Write($"Indicator preset {preset.Name} refused: {IndicatorPresetLibrary.Describe(exception)}");
                return null;
            }
            string key = PresetKeyPrefix + instance.InstanceId.ToString("N");
            _presetInstances.Add(key, instance);
            ApplyGraphIndicators();
            RefreshIndicatorPresetPanel(selectTab: instance.Preset.Outputs.Any(o => o.Visible && !o.IsOverlay));
            RefreshActiveIndicatorViews();
            return key;
        }

        private IndicatorPresetChartIndicator CreatePresetInstance(Guid instanceId, IndicatorPresetDefinition preset)
        {
            var library = IndicatorPresets();
            IndicatorPresetChartIndicator? created = null;
            // A later library change may break a dependency: the instance keeps the definitions it was built with.
            var snapshot = new IndicatorPresetLibrary(library.Items);
            created = new IndicatorPresetChartIndicator(instanceId, preset, () => snapshot.Compile(preset), IndicatorSessionCalendar.CmeEquityFutures,
                () => (_chart?.GraphIndicatorTimeframe(created!) ?? _chart?.ChartTimeframeSeconds ?? 60) *
                      MarketDataFormat.NanosecondsPerSecond);
            created.TradesNeeded += OnPresetTradesNeeded;
            ApplyPresetTrades(created);
            return created;
        }

        private void RemoveIndicatorPreset(string key)
        {
            if (!_presetInstances.Remove(key, out var instance)) return;
            instance.TradesNeeded -= OnPresetTradesNeeded;
            ApplyGraphIndicators();
            RefreshIndicatorPresetPanel(selectTab: false);
            RefreshActiveIndicatorViews();
        }

        /// <summary>Removes every instance of a preset (toggle of the indicator menu).</summary>
        private void RemoveIndicatorPresetInstances(Guid presetId)
        {
            foreach (var key in _presetInstances.Where(p => p.Value.Preset.Id == presetId).Select(p => p.Key).ToArray())
                RemoveIndicatorPreset(key);
        }

        /// <summary>After a library change: instances follow their preset and the presets it uses; deleted presets leave the chart.</summary>
        internal void RefreshIndicatorPresetInstances()
        {
            if (_indicatorPresets is null || _presetInstances.Count == 0) return;
            bool changed = false;
            foreach (var (key, instance) in _presetInstances.ToArray())
            {
                var preset = _indicatorPresets.Get(instance.Preset.Id);
                if (preset is null)
                {
                    _presetInstances.Remove(key);
                    changed = true;
                    continue;
                }
                // Rebuilt even when only a preset it uses changed (its own definition may be identical).
                try
                {
                    int? timeframe = _chart?.GraphIndicatorTimeframe(instance);
                    var replacement = CreatePresetInstance(instance.InstanceId, preset);
                    instance.TradesNeeded -= OnPresetTradesNeeded;
                    _presetInstances[key] = replacement;
                    if (timeframe is int seconds) _chart?.SetGraphIndicatorTimeframe(replacement, seconds);
                    changed = true;
                }
                catch (IndicatorCompileException exception)
                {
                    DebugMessage.Write($"Indicator preset {preset.Name} kept unchanged: {IndicatorPresetLibrary.Describe(exception)}");
                }
            }
            if (!changed) return;
            ApplyGraphIndicators();
            RefreshIndicatorPresetPanel(selectTab: false);
            RefreshActiveIndicatorViews();
        }

        private bool HasPanelIndicator() =>
            ChartIndicatorCatalog.Definitions.Any(item => item.Placement == ChartIndicatorPlacement.Panel && _activeIndicatorKeys.Contains(item.Key)) ||
            IndicatorPresetPanel.PaneNames.Count > 0;

        private void RefreshIndicatorPresetPanel(bool selectTab)
        {
            IndicatorPresetPanel.SetIndicators(_presetInstances.Values);
            bool hasPanes = IndicatorPresetPanel.PaneNames.Count > 0;
            IndicatorPresetTab.IsVisible = hasPanes;
            _chartIndicatorWorkspace.SetAvailable(HasPanelIndicator());
            if (hasPanes && selectTab) ChartIndicatorTabs.SelectedItem = IndicatorPresetTab;
            else if (!hasPanes && ReferenceEquals(ChartIndicatorTabs.SelectedItem, IndicatorPresetTab))
                ChartIndicatorTabs.SelectedItem = CvdIndicatorTab;
        }

        private string PresetStatus(IndicatorPresetChartIndicator instance)
        {
            if (!instance.Program.ReadsTrades) return "";
            if (_presetTradeStatus != null) return " · " + _presetTradeStatus;
            if (DatasetSelector.SelectedItem is not DatasetChoice dataset || !TradeTapeCache.IsSupported(dataset.SourceSchema))
                return " · sans trades (dataset sans trades/MBO/MBP-10)";
            return _presetTrades.Count == 0 ? " · trades non chargés" : "";
        }

        // ----- Trades ------------------------------------------------------------------------

        /// <summary>A dataset change drops the trades of the previous one; instances ask again for their days.</summary>
        private void ConfigurePresetTrades()
        {
            string? dataset = (DatasetSelector.SelectedItem as DatasetChoice)?.Directory;
            if (string.Equals(dataset, _presetTradeDataset, StringComparison.OrdinalIgnoreCase)) return;
            _presetTradeLoading?.Cancel();
            _presetTradeLoading = null;
            _presetTradeDataset = dataset;
            ConnectFootprint();
            _presetTrades.Clear();
            _presetTradeDaysLoading.Clear();
            _presetTradeStatus = null;
            foreach (var (key, instance) in _presetInstances.ToArray())
            {
                // A new instance forgets the days asked for the previous dataset.
                try
                {
                    int? timeframe = _chart?.GraphIndicatorTimeframe(instance);
                    instance.TradesNeeded -= OnPresetTradesNeeded;
                    var replacement = CreatePresetInstance(instance.InstanceId, instance.Preset);
                    _presetInstances[key] = replacement;
                    if (timeframe is int seconds) _chart?.SetGraphIndicatorTimeframe(replacement, seconds);
                }
                catch (IndicatorCompileException) { }
            }
            if (_presetInstances.Count == 0) return;
            ApplyGraphIndicators();
            RefreshIndicatorPresetPanel(selectTab: false);
            RefreshActiveIndicatorViews();
        }

        private void ApplyPresetTrades(IndicatorPresetChartIndicator instance)
        {
            if (!instance.Program.ReadsTrades || _presetTrades.Count == 0)
            {
                instance.SetTrades(null, []);
                return;
            }
            // The front contract of each day: the most traded outright.
            var days = _presetTrades.OrderBy(p => p.Key).ToArray();
            var tape = TradeTape.Concat(days.Select(p => p.Value.MostTradedOutright() is { } symbol ? p.Value.Select(symbol) : TradeTape.Empty));
            instance.SetTrades(tape, days.Select(p => IndicatorPresetChartIndicator.DayRange(p.Key)).ToArray());
        }

        private void OnPresetTradesNeeded(IndicatorPresetChartIndicator instance, IReadOnlyList<DateOnly> days)
        {
            // Raised while the chart renders: the loading starts after the frame.
            Dispatcher.UIThread.Post(() => LoadPresetTrades(days));
        }

        private void LoadPresetTrades(IReadOnlyList<DateOnly> days)
        {
            if (DatasetSelector.SelectedItem is not DatasetChoice dataset || !TradeTapeCache.IsSupported(dataset.SourceSchema)) return;
            var files = TradeTapeCache.SourceFiles(dataset.Directory, dataset.SourceSchema)
                .Select(path => (Path: path, Day: TradeTapeCache.SourceDate(path)))
                .Where(f => f.Day is DateOnly day && days.Contains(day) && !_presetTrades.ContainsKey(day) && !_presetTradeDaysLoading.Contains(day))
                .Select(f => (f.Path, Day: f.Day!.Value))
                .ToArray();
            if (files.Length == 0) return;
            foreach (var (_, day) in files) _presetTradeDaysLoading.Add(day);
            var cancellation = _presetTradeLoading ??= new CancellationTokenSource();
            string schema = dataset.SourceSchema;
            string directory = dataset.Directory;
            Test_PresetTradeLoading = LoadAsync();

            async Task LoadAsync()
            {
                try
                {
                    for (int i = 0; i < files.Length; i++)
                    {
                        var (path, day) = files[i];
                        string label = $"trades {day:dd/MM}";
                        SetStatus(label + "…");
                        var tape = await Task.Run(() => TradeTapeCache.Load(path, schema, cancellation.Token,
                            percent => Dispatcher.UIThread.Post(() =>
                            {
                                if (!cancellation.IsCancellationRequested) SetStatus($"{label} {percent} %");
                            })), cancellation.Token);
                        if (cancellation.IsCancellationRequested ||
                            !string.Equals(directory, _presetTradeDataset, StringComparison.OrdinalIgnoreCase)) return;
                        _presetTrades[day] = tape;
                        _presetTradeDaysLoading.Remove(day);
                    }
                    SetStatus(null);
                    foreach (var instance in _presetInstances.Values) ApplyPresetTrades(instance);
                    ApplyGraphIndicators();
                    RefreshIndicatorPresetPanel(selectTab: false);
                }
                catch (OperationCanceledException)
                {
                    SetStatus(null);
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException
                                                      or System.Text.Json.JsonException)
                {
                    SetStatus("trades illisibles : " + exception.Message);
                }
                finally
                {
                    foreach (var (_, day) in files) _presetTradeDaysLoading.Remove(day);
                }
            }
        }

        private void SetStatus(string? status)
        {
            if (_presetTradeStatus == status) return;
            _presetTradeStatus = status;
            RefreshActiveIndicatorViews();
        }

        // ----- Indicator menu --------------------------------------------------------------------

        /// <summary>Section of the indicator menu: one toggle per preset of the library.</summary>
        private Control IndicatorPresetMenuSection()
        {
            var section = new StackPanel { Spacing = 2 };
            var title = new TextBlock { Text = "INDICATOR PRESETS", Margin = new Avalonia.Thickness(8, 6, 8, 4) };
            title.Classes.Add("indicator-picker-title");
            section.Children.Add(title);
            foreach (var preset in IndicatorPresets().Items)
            {
                var toggle = new ToggleButton
                {
                    Content = preset.Name,
                    MinWidth = 230,
                    Name = "IndicatorPresetToggle_" + preset.Id.ToString("N"),
                    IsChecked = _presetInstances.Values.Any(i => i.Preset.Id == preset.Id)
                };
                ToolTip.SetTip(toggle, string.IsNullOrWhiteSpace(preset.Description) ? preset.Category : preset.Description);
                toggle.Classes.Add("indicator-choice");
                toggle.Click += (_, _) =>
                {
                    if (toggle.IsChecked == true)
                    {
                        if (AddIndicatorPreset(preset.Id) is null) toggle.IsChecked = false;
                    }
                    else RemoveIndicatorPresetInstances(preset.Id);
                };
                section.Children.Add(toggle);
            }
            return section;
        }
    }
}
