using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BacktestApp.Views
{
    /// <summary>
    /// Saved strategies shown as indicators of the main chart (key <c>strategy:</c> + instance identifier) in the same
    /// indicator menu, active list and settings window as the patterns. Each instance runs the real strategy engine on
    /// the closed bars under the Replay cursor (<see cref="StrategyChartIndicators"/>) and is drawn by
    /// <see cref="StrategyChartLayer"/>; it never sends an order.
    /// </summary>
    public partial class MainWindow
    {
        internal const string StrategyKeyPrefix = "strategy:";

        private StrategyChartIndicators? _strategyIndicators;

        internal StrategyChartIndicators? Test_StrategyIndicators => _strategyIndicators;

        private void InitializeStrategyIndicators(StrategyDefinitionStore strategies)
        {
            _strategyIndicators = new StrategyChartIndicators(strategies, _patterns);
            _strategyIndicators.Changed += () =>
            {
                RefreshActiveIndicatorViews();
                ApplyStrategyLayer();
                _chart?.InvalidateVisual();
            };
            strategies.Changed += () => _strategyIndicators.DefinitionsChanged();
            _patterns.CatalogChanged += () => _strategyIndicators.DefinitionsChanged();
        }

        private static bool IsStrategyKey(string key, out Guid instanceId)
        {
            instanceId = Guid.Empty;
            return key.StartsWith(StrategyKeyPrefix, StringComparison.Ordinal) &&
                Guid.TryParse(key.AsSpan(StrategyKeyPrefix.Length), out instanceId);
        }

        /// <summary>Follows the Replay and the chart navigation (never called from rendering).</summary>
        private void SyncStrategyIndicators()
        {
            if (_chart is { } chart && _strategyIndicators is { All.Count: > 0 } indicators && chart.IsReplayCursorLoaded)
                indicators.Sync(StrategyInput(chart, false));
        }

        /// <summary>New dataset, timeframe or Replay configuration: every instance starts again on the new data.</summary>
        private void RestartStrategyIndicators()
        {
            _strategyIndicators?.Reset();
            SyncStrategyIndicators();
        }

        /// <summary>A pattern published from the Strategy Builder, added like a click in the Indicators menu.</summary>
        private string? AddPatternIndicatorFromBuilder(Guid patternId)
        {
            if (_chart?.PatternIndicators is not { } patterns) return "Aucun graphique principal.";
            try
            {
                patterns.Add(patternId);
                RefreshActiveIndicatorViews();
                _chart.InvalidateVisual();
                return null;
            }
            catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error))
            {
                return error.Message;
            }
        }

        internal Guid? AddStrategyIndicator(Guid strategyId) => AddStrategyIndicator(strategyId, out _);

        private Guid? AddStrategyIndicator(Guid strategyId, out string? error)
        {
            error = "Aucun graphique principal.";
            if (_strategyIndicators is not { } indicators) return null;
            try
            {
                var item = indicators.Add(strategyId);
                SyncStrategyIndicators();
                error = null;
                return item.InstanceId;
            }
            catch (InvalidDataException exception)
            {
                DebugMessage.Write($"Strategy indicator refused: {exception.Message}");
                error = exception.Message;
                return null;
            }
        }

        private void DrawStrategyIndicators(Avalonia.Media.DrawingContext context, Avalonia.Rect plot, Func<long, double> timeToX,
            Func<decimal, double> priceToY)
        {
            if (_strategyIndicators is not { } indicators || _chart is not { } chart) return;
            foreach (var item in indicators.All)
            {
                if (!item.Visible || indicators.Runner(item.InstanceId) is not { } runner) continue;
                StrategyChartLayer.Render(context, plot, timeToX, priceToY, runner, StrategyMarkerFilter.All, null,
                    chart.ActiveCandleDurationNanoseconds, item.MaxOccurrences);
            }
        }

        private IEnumerable<ActiveIndicatorItem> StrategyIndicatorItems()
        {
            if (_strategyIndicators is not { } indicators) yield break;
            foreach (var item in indicators.All)
            {
                string name = $"{indicators.Name(item.InstanceId)} [stratégie]";
                if (indicators.Problem(item.InstanceId) is { } problem) name += $" · {problem}";
                yield return new ActiveIndicatorItem(StrategyKeyPrefix + item.InstanceId,
                    item.Visible ? name : $"{name} (masqué)", CanDuplicate: true);
            }
        }

        private Control StrategyIndicatorMenuSection()
        {
            var section = new StackPanel { Spacing = 2 };
            var title = new TextBlock { Text = "STRATEGY BUILDER", Margin = new Avalonia.Thickness(8, 6, 8, 4) };
            title.Classes.Add("indicator-picker-title");
            section.Children.Add(title);
            IReadOnlyList<StrategyDocument> strategies;
            try { strategies = _strategyBuilderStore.LoadAll(); }
            catch (Exception exception) when (StrategyDefinitionStore.IsStorageError(exception))
            {
                section.Children.Add(new TextBlock { Text = exception.Message, Margin = new Avalonia.Thickness(8, 2) });
                return section;
            }
            if (strategies.Count == 0)
                section.Children.Add(new TextBlock { Text = "Enregistrez une stratégie pour l'afficher ici.", Margin = new Avalonia.Thickness(8, 2) });
            foreach (var strategy in strategies.Where(s => s.Kind == StrategyConstructionKind.Strategy)
                         .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var toggle = new ToggleButton
                {
                    Content = strategy.Name,
                    MinWidth = 230,
                    Name = "StrategyIndicatorToggle_" + strategy.Id.ToString("N"),
                    IsChecked = _strategyIndicators?.All.Any(i => i.StrategyId == strategy.Id) == true
                };
                ToolTip.SetTip(toggle, string.IsNullOrWhiteSpace(strategy.Description)
                    ? "Détection séquentielle des étapes sur le graphique (aucun ordre réel)" : strategy.Description);
                toggle.Classes.Add("indicator-choice");
                toggle.Click += (_, _) =>
                {
                    if (toggle.IsChecked == true)
                    {
                        if (AddStrategyIndicator(strategy.Id) is null) toggle.IsChecked = false;
                    }
                    else if (_strategyIndicators is { } indicators)
                        foreach (var item in indicators.All.Where(i => i.StrategyId == strategy.Id).ToArray())
                            indicators.Remove(item.InstanceId);
                };
                section.Children.Add(toggle);
            }
            return section;
        }

        private IndicatorSettingsRequest? StrategySettingsRequest(Guid instanceId)
        {
            if (_chart is null || _strategyIndicators?.Find(instanceId) is not { } item) return null;
            return new IndicatorSettingsRequest(_strategyIndicators.Name(instanceId),
                new IndicatorSettings(item.Visible, item.MaxOccurrences, null), _chart.ChartTimeframeSeconds, _chart.BaseIntervalSeconds,
                HasVisibility: true, HasOccurrenceLimit: true,
                FixedTimeframeReason: "Chaque étape garde le timeframe défini dans la stratégie.");
        }
    }
}
