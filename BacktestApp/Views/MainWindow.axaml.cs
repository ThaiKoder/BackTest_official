using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using BacktestApp.Controls;
using DatasetTool;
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
        private readonly string _oneMinuteDataDirectory;
        private bool _isRefreshingTimeframes;
        private string _activeTimeframeSlug = "1m";

        internal CandleChartControl? AttachedChart => _chart;

        public MainWindow()
            : this(Path.Combine("data", "bin"))
        {
        }


        internal MainWindow(string oneMinuteDataDirectory)
        {
            _oneMinuteDataDirectory = Path.GetFullPath(oneMinuteDataDirectory);
            InitializeComponent();
            RefreshTimeframeChoices();
        }


        private void Chart_Attached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            _chart = (CandleChartControl)sender!;
            DebugMessage.Write($"Attached: Name = {_chart.Name}");
        }


        private void Chart_Detached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (ReferenceEquals(_chart, sender)) _chart = null;
            DebugMessage.Write("Chart detached");
        }


        public void ClickPrevious(object? sender, RoutedEventArgs args)
        {
            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            _chart.LoadPrevious();
        }


        public void ClickNext(object? sender, RoutedEventArgs args)
        {
            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            _chart.LoadNext();
        }


        public void JumpToDate(object? sender, RoutedEventArgs args)
        {

            DebugMessage.Write("JumpToDate clicked");

            if (_chart == null)
            {
                DebugMessage.Write("Chart pas encore attache (dock/onglet pas actif / recreation)");
                return;
            }

            uint targetYmd = 20100704;
            _chart.JumpToDate(targetYmd);

        }


        private async void ConvertTimeframes_Click(object? sender, RoutedEventArgs e)
        {
            var window = new TimeframeConversionWindow(_oneMinuteDataDirectory);
            await window.ShowDialog(this);
            RefreshTimeframeChoices();
        }


        private void TimeframeSelector_SelectionChanged(
            object? sender,
            SelectionChangedEventArgs e)
        {
            if (_isRefreshingTimeframes ||
                _chart is null ||
                TimeframeSelector.SelectedItem is not TimeframeChoice choice ||
                choice.Slug == _activeTimeframeSlug)
            {
                return;
            }

            try
            {
                if (!_chart.SwitchTimeframe(choice.Directory, choice.Slug))
                {
                    DebugMessage.Write($"Timeframe cache unavailable: {choice.Slug}");
                    RefreshTimeframeChoices();
                    return;
                }

                _activeTimeframeSlug = choice.Slug;
            }
            catch (Exception exception)
            {
                DebugMessage.Write($"Timeframe switch failed: {exception.Message}");
                RefreshTimeframeChoices();
            }
        }


        private void RefreshTimeframeChoices()
        {
            _isRefreshingTimeframes = true;
            try
            {
                var choices = new List<TimeframeChoice>
                {
                    new("1m", "1 minute", _oneMinuteDataDirectory)
                };

                string cacheRoot = Path.Combine(_oneMinuteDataDirectory, "timeframes");
                foreach (TimeframeSpec timeframe in BinaryTimeframeConverter.SupportedTimeframes)
                {
                    string directory = Path.Combine(cacheRoot, timeframe.Slug);
                    if (!File.Exists(Path.Combine(directory, "_index.bin")) ||
                        !Directory.Exists(directory) ||
                        !Directory.EnumerateFiles(
                            directory,
                            $"*.ohlcv-{timeframe.Slug}.bin",
                            SearchOption.TopDirectoryOnly).Any())
                    {
                        continue;
                    }

                    choices.Add(new TimeframeChoice(
                        timeframe.Slug,
                        timeframe.DisplayName,
                        directory));
                }

                TimeframeSelector.ItemsSource = choices;
                TimeframeSelector.SelectedItem =
                    choices.FirstOrDefault(choice => choice.Slug == _activeTimeframeSlug) ??
                    choices[0];
            }
            finally
            {
                _isRefreshingTimeframes = false;
            }
        }


        private sealed record TimeframeChoice(
            string Slug,
            string DisplayName,
            string Directory)
        {
            public override string ToString() => Slug;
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
