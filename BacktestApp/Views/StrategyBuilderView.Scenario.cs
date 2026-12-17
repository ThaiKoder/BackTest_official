using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Timeframes;
using LucideAvalonia;
using LucideAvalonia.Enum;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Common X/Y scenario chart of the Strategy Builder: the same <see cref="StrategyDocument"/> as the step
/// cards, drawn and edited graphically. Business commands (add a step, a comparison, reorder, duplicate,
/// delete) change the document explicitly; moving a step or retouching a candle only changes the
/// presentation layout, saved in its own file. Undo and redo cover both.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    private readonly StrategyScenarioLayoutStore _layouts;
    private StrategyScenarioLayout? _layout;
    private readonly StrategyScenarioChart _chart = new() { Name = "ScenarioChart" };
    private readonly TextBlock _scenarioStatus = new() { Name = "ScenarioStatus", TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private readonly ToggleButton _compare = new() { Content = "Comparer", Name = "ScenarioCompareButton", Margin = new Thickness(3) };
    private readonly ComboBox _timeAxis = new()
    {
        Name = "ScenarioTimeAxisInput", ItemsSource = new[] { "Temps proportionnel", "Temps compressé" }, SelectedIndex = 0, Margin = new Thickness(3)
    };
    private readonly ComboBox _comparisonFilter = new()
    {
        Name = "ScenarioComparisonFilterInput",
        ItemsSource = new[] { "Toutes les comparaisons", "Comparaisons de l'étape", "Aucune comparaison", "Comparaisons de la bougie" },
        SelectedIndex = 0, Margin = new Thickness(3)
    };
    private readonly CheckBox _detailed = new() { Content = "Détaillé", Name = "ScenarioDetailInput", IsChecked = true, Margin = new Thickness(3) };
    private readonly CheckBox _autoAlign = new() { Content = "Alignement auto", Name = "ScenarioAutoAlignInput", IsChecked = true, Margin = new Thickness(3) };
    private readonly CheckBox _grid = new() { Content = "Grille", Name = "ScenarioGridInput", IsChecked = true, Margin = new Thickness(3) };
    private long? _pendingStart;
    private readonly NumericUpDown _priceOffset = new()
    {
        Name = "ScenarioPriceOffsetInput", Minimum = -1_000_000, Maximum = 1_000_000, Increment = 100, Value = 0, Width = 130,
        Margin = new Thickness(3), FormatString = "0.##"
    };
    private Button? _undo, _redo;
    private readonly Stack<Snapshot> _undoStack = new();
    private readonly Stack<Snapshot> _redoStack = new();
    private readonly Dictionary<(Guid, string), GeometryResult> _solved = [];
    private (StrategyScenarioPoint Point, string Name)? _firstOperand;
    private Guid? _deleteStepPending;
    private Guid? _selectedStep;
    private bool _simulated;

    private sealed record Snapshot(StrategyDocument? Strategy, StrategyScenarioLayout? Layout, bool Dirty);

    /// <summary>Current scenario (null without strategy).</summary>
    internal StrategyScenario? Scenario => _chart.Scenario;

    internal StrategyScenarioLayout? Layout => _layout;

    internal StrategyScenarioChart ScenarioChart => _chart;

    internal Guid? SelectedStepId => _selectedStep;

    internal bool CanUndo => _undoStack.Count > 0;

    // Contextual commands of the toolbar groups (enabled for the selected step, explained otherwise).
    private readonly Button _toolAddHistory = new() { Name = "ToolAddHistoryCandleButton" };
    private readonly Button _toolEditLocal = new() { Name = "ToolEditLocalPatternButton" };
    private readonly Button _toolMakeLocal = new() { Name = "ToolMakeLocalPatternButton" };
    private readonly Button _toolPublish = new() { Name = "ToolPublishPatternButton" };
    private readonly Button _toolVariant = new() { Name = "ToolVariantButton" };
    private readonly Button _toolRemovePosition = new() { Name = "ToolRemovePositionButton" };
    private readonly Button _toolFitStep = new() { Name = "ScenarioFitStepButton" };
    private MenuButton? _displayMenu;

    /// <summary>
    /// The scenario chart with its vertical toolbar of six groups: construction, patterns, comparison (a
    /// toggle), position, framing and display. Each group opens its commands beside it; the chart keeps
    /// the rest of the surface.
    /// </summary>
    private Control ScenarioPanel()
    {
        Bind(_toolAddHistory, "Ajouter une bougie historique au pattern", () =>
        {
            if (PatternTarget() is { } step) ResizeLocalPattern(step.Id, LocalStep(step.Id, out _, out var p) ? p.Sequence.PreviousCandleCount + 1 : 0);
        });
        Bind(_toolEditLocal, "Modifier le pattern local…", () => { if (PatternTarget() is { } step) EditLocalPattern(step.Id); });
        Bind(_toolMakeLocal, "Rendre le pattern local", () => { if (PatternTarget() is { } step) MakePatternLocal(step.Id); });
        Bind(_toolPublish, "Enregistrer comme pattern de la bibliothèque", () => { if (PatternTarget() is { } step) PublishLocalPattern(step.Id); });
        Bind(_toolVariant, "Créer une variante dans la bibliothèque", () => { if (PatternTarget() is { } step) CreateVariant(step.Id); });
        Bind(_toolRemovePosition, "Retirer la position", RemovePosition);
        Bind(_toolFitStep, "Centrer l'étape", () => { if (_selectedStep is Guid id) _chart.FitStep(id); });

        var construction = Group("Construction", LucideIconNames.Plus, "ToolConstructionButton",
            MenuTitle("CONSTRUCTION"),
            AsItem(ButtonFor("Ajouter une étape", AddStepFromChart, "ScenarioAddStepButton")),
            AsItem(ButtonFor("Ajouter une étape bougies", AddCandleStep, "ScenarioAddCandleStepButton")),
            _toolAddHistory,
            Hint("Double-clic sur une zone vide : nouvelle étape à cet endroit."));
        var patterns = Group("Patterns", LucideIconNames.ChartCandlestick, "ToolPatternsButton",
            MenuTitle("PATTERNS"),
            AsItem(ButtonFor("Patterns…", OpenPatternLibrary, "ScenarioPatternsButton")),
            AsItem(ButtonFor("Presets mathématiques", OpenPatternPresets, "ScenarioPresetsButton")),
            MenuSeparator(),
            MenuTitle("ÉTAPE SÉLECTIONNÉE"),
            _toolEditLocal, _toolMakeLocal, _toolPublish, _toolVariant,
            Hint("Clic droit sur une bougie : direction, paramètres, comparaisons et conditions du pattern."));
        _compare.Classes.Add("sb-tool");
        var compareIcon = new Lucide { Icon = LucideIconNames.Spline, Width = 17, Height = 17, StrokeThickness = 1.6 };
        compareIcon[!Lucide.StrokeBrushProperty] = _compare[!ForegroundProperty];
        _compare.Content = compareIcon;
        string compareTip = "Mode comparaison : cliquez une caractéristique (point bleu) puis une seconde, puis choisissez l'opérateur. Échap pour quitter.";
        ToolTip.SetTip(_compare, compareTip);
        Avalonia.Automation.AutomationProperties.SetName(_compare, "Comparer");
        var position = Group("Position", LucideIconNames.Target, "ToolPositionButton",
            MenuTitle("POSITION"),
            AsItem(ButtonFor("Configurer la position…", EditPosition, "ScenarioTriggerButton")),
            _toolRemovePosition,
            AsItem(ButtonFor("Centrer le RR", () => _chart.FitTrade(), "ToolFitTradeButton")),
            Hint("Clic sur une caractéristique : Stop Loss, Take Profit ou entrée limite, au niveau ou à ± ticks. Les niveaux se déplacent sur le graphique."));
        var framing = Group("Cadrage", LucideIconNames.Scan, "ToolFramingButton",
            MenuTitle("CADRAGE"),
            AsItem(ButtonFor("Tout afficher (F)", () => _chart.FitAll(), "ScenarioFitButton")),
            _toolFitStep,
            AsItem(ButtonFor("Centrer la sélection", () => _chart.FitSelection(), "ScenarioFitSelectionButton")),
            AsItem(ButtonFor("Centrer le RR", () => _chart.FitTrade(), "ScenarioFitTradeButton")),
            MenuSeparator(),
            AsItem(ButtonFor("Réinitialiser l'aperçu", ResetPreview, "ScenarioResetButton")),
            Hint("Molette : zoom horizontal · Ctrl+molette : vertical · Maj+molette : défilement · glisser un axe : zoom."));
        foreach (var box in new Control[] { _timeAxis, _comparisonFilter }) box.HorizontalAlignment = HorizontalAlignment.Stretch;
        var offset = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4),
            Children = { new TextBlock { Text = "Référence de prix", VerticalAlignment = VerticalAlignment.Center, Width = 120 }, _priceOffset }
        };
        var display = Group("Affichage", LucideIconNames.SlidersHorizontal, "ToolDisplayButton",
            MenuTitle("AXE DU TEMPS"), _timeAxis,
            MenuTitle("COMPARAISONS AFFICHÉES"), _comparisonFilter,
            MenuSeparator(), _detailed, _autoAlign, _grid, offset);
        _displayMenu = display;

        var tools = new StackPanel { Children = { construction, patterns, _compare, position, framing, display } };
        var toolbar = new Border { Child = tools };
        toolbar.Classes.Add("sb-toolbar");
        foreach (var menu in new[] { construction, patterns, position, framing, display }) menu.Opened += RefreshToolStates;

        _compare.IsCheckedChanged += (_, _) =>
        {
            _firstOperand = null;
            _chart.PendingPoint = null;
            _chart.InvalidateVisual();
            SetScenarioStatus(_compare.IsChecked == true
                ? "Comparaison : cliquez une première caractéristique (point bleu) puis une seconde, puis choisissez l'opérateur."
                : "Mode sélection.");
        };
        _timeAxis.SelectionChanged += (_, _) => EditView(v => v with
        {
            TimeAxis = _timeAxis.SelectedIndex == 1 ? StrategyTimeAxisMode.Compressed : StrategyTimeAxisMode.Proportional
        });
        _comparisonFilter.SelectionChanged += (_, _) => EditView(v => v with { Comparisons = (StrategyComparisonFilter)Math.Max(0, _comparisonFilter.SelectedIndex) });
        _detailed.IsCheckedChanged += (_, _) => EditView(v => v with { Detailed = _detailed.IsChecked == true });
        _autoAlign.IsCheckedChanged += (_, _) => EditView(v => v with { ManualOnly = _autoAlign.IsChecked != true }, rebuild: true);
        _grid.IsCheckedChanged += (_, _) => EditView(v => v with { Grid = _grid.IsChecked == true });
        _priceOffset.ValueChanged += (_, _) => EditView(v => v with { PriceOffset = _priceOffset.Value ?? 0 }, rebuild: true);

        _chart.StepSelected += id =>
        {
            SelectStep(id, false);
            if (id is Guid selected && Selection(selected) is { } summary) SetScenarioStatus(summary);
        };
        _chart.StepEditRequested += id => { if (_current?.Steps.FirstOrDefault(s => s.Id == id) is { } step && !Busy()) EditStep(step, false); };
        _chart.StepMenuRequested += ShowStepMenu;
        _chart.CandleMenuRequested += ShowCandleMenu;
        _chart.StepMoved += MoveStepGraphically;
        _chart.CandleEdited += RetouchCandle;
        _chart.CharacteristicPicked += CharacteristicPicked;
        _chart.LinkMenuRequested += ShowLinkMenu;
        _chart.TradeLevelMoved += MoveTradeLevel;
        _chart.EmptyDoubleClicked += (time, _) => AddStepAt(time);
        _chart.KeyDown += (_, e) =>
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Z) { Undo(); e.Handled = true; }
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Y) { Redo(); e.Handled = true; }
            else if (e.Key == Key.F) { _chart.FitAll(); e.Handled = true; }
            else if (e.Key == Key.Escape) { _compare.IsChecked = false; e.Handled = true; }
        };

        _chart.EmptyMenuRequested += ShowEmptyMenu;
        _chart.TradeMenuRequested += ShowTradeMenu;

        var panel = new DockPanel { Name = "GraphView" };
        DockPanel.SetDock(toolbar, Avalonia.Controls.Dock.Left);
        panel.Children.Add(toolbar);
        panel.Children.Add(_chart);
        return panel;

        MenuButton Group(string label, LucideIconNames icon, string name, params Control[] items)
        {
            var lucide = new Lucide { Icon = icon, Width = 17, Height = 17, StrokeThickness = 1.6 };
            var menu = new MenuButton(label, lucide, new StackPanel { Width = 300 }, PlacementMode.RightEdgeAlignedTop, name);
            var list = (StackPanel)menu.MenuPanel;
            foreach (var item in items) list.Children.Add(item);
            menu.Trigger.Classes.Add("sb-tool");
            lucide[!Lucide.StrokeBrushProperty] = menu.Trigger[!ForegroundProperty];
            return menu;
        }

        static TextBlock Hint(string text)
        {
            var block = Muted(text);
            block.Margin = new Thickness(8, 4, 8, 2);
            block.MaxWidth = 264;
            return block;
        }
    }

    private static void Bind(Button button, string label, Action click)
    {
        button.Content = label;
        AsItem(button);
        button.Click += (_, _) => click();
    }

    /// <summary>
    /// Enables the commands that act on the selected step (its pattern, its candles) and the position, and
    /// explains in the tooltip why a command is unavailable instead of hiding it.
    /// </summary>
    private void RefreshToolStates()
    {
        var target = PatternTarget();
        bool idle = _step == null;
        bool local = target != null && LocalStep(target.Id, out _, out _);
        bool saved = target?.PatternId is Guid p && _patterns.ContainsKey(p) && _current?.IsLocalPattern(p) != true;
        string why = target == null ? "Ajoutez ou sélectionnez une étape." : !idle ? "Terminez l'édition en cours." : "";
        Set(_toolAddHistory, idle && local, why.Length > 0 ? why : "L'étape sélectionnée doit porter un pattern local (construction, « Ajouter une étape bougies » ou « Rendre le pattern local »).");
        Set(_toolEditLocal, idle && local, why.Length > 0 ? why : "L'étape sélectionnée n'a pas de pattern local.");
        Set(_toolPublish, idle && local, why.Length > 0 ? why : "L'étape sélectionnée n'a pas de pattern local.");
        Set(_toolMakeLocal, idle && saved, why.Length > 0 ? why : "L'étape sélectionnée doit utiliser un pattern enregistré dans la bibliothèque.");
        Set(_toolVariant, idle && saved, why.Length > 0 ? why : "L'étape sélectionnée doit utiliser un pattern enregistré dans la bibliothèque.");
        Set(_toolRemovePosition, idle && _current?.Position != null, !idle ? "Terminez l'édition en cours." : "Aucune position configurée.");
        Set(_toolFitStep, _selectedStep != null, "Sélectionnez une étape.");

        static void Set(Button button, bool enabled, string reason)
        {
            button.IsEnabled = enabled;
            ToolTip.SetTip(button, enabled ? null : reason);
            // A disabled control receives no pointer: its tooltip must show anyway.
            ToolTip.SetShowOnDisabled(button, true);
        }
    }

    /// <summary>« Paramètres d'affichage… » of the « ⋯ » menu: the display group of the toolbar, in graph mode.</summary>
    private void OpenDisplaySettings()
    {
        SetMode(true);
        Dispatcher.UIThread.Post(() => { if (_displayMenu != null) _displayMenu.IsOpen = true; }, DispatcherPriority.Background);
    }

    private void SetScenarioStatus(string text)
    {
        _scenarioStatus.Text = text;
        ShowMessage(text);
    }

    // ───────────── layout and undo ─────────────

    private Guid? _framed;

    private void LoadLayout()
    {
        _layout = _current == null ? null : _layouts.Load(_current.Id);
        // The camera of the previous document would show an empty area of the new one (a reload after saving keeps it).
        if (_current?.Id != _framed)
        {
            _framed = _current?.Id;
            _chart.RequestFit();
        }
        _undoStack.Clear();
        _redoStack.Clear();
        _firstOperand = null;
        _simulated = false;
        SyncViewInputs();
    }

    private void SyncViewInputs()
    {
        bool was = _syncing;
        _syncing = true;
        var view = _layout?.Display ?? new();
        _timeAxis.SelectedIndex = view.TimeAxis == StrategyTimeAxisMode.Compressed ? 1 : 0;
        _comparisonFilter.SelectedIndex = (int)view.Comparisons;
        _detailed.IsChecked = view.Detailed;
        _autoAlign.IsChecked = !view.ManualOnly;
        _grid.IsChecked = view.Grid;
        _priceOffset.Value = view.PriceOffset;
        _syncing = was;
    }

    /// <summary>Records the state before a change, for undo; a new change clears the redo history.</summary>
    private void Remember()
    {
        _undoStack.Push(new(_current, _layout, _dirty));
        _redoStack.Clear();
        RefreshUndoButtons();
    }

    private void RefreshUndoButtons()
    {
        if (_undo != null) _undo.IsEnabled = _undoStack.Count > 0;
        if (_redo != null) _redo.IsEnabled = _redoStack.Count > 0;
    }

    internal void Undo() => Restore(_undoStack, _redoStack, "Annulé.");

    internal void Redo() => Restore(_redoStack, _undoStack, "Rétabli.");

    private void Restore(Stack<Snapshot> from, Stack<Snapshot> to, string message)
    {
        if (from.Count == 0 || Busy()) return;
        to.Push(new(_current, _layout, _dirty));
        var snapshot = from.Pop();
        _current = snapshot.Strategy;
        _layout = snapshot.Layout;
        _dirty = snapshot.Dirty;
        SyncViewInputs();
        RefreshList();
        RefreshHeader();
        ShowFlow();
        RefreshUndoButtons();
        SetScenarioStatus(message);
    }

    /// <summary>Applies a presentation-only change: the strategy itself is untouched.</summary>
    private void ChangeLayout(Func<StrategyScenarioLayout, StrategyScenarioLayout> edit, string message)
    {
        if (_current == null) return;
        Remember();
        _layout = edit(_layout ?? StrategyScenarioLayout.For(_current.Id));
        _dirty = true;
        RefreshHeader();
        RefreshScenario();
        SetScenarioStatus(message);
    }

    private void EditView(Func<StrategyScenarioView, StrategyScenarioView> edit, bool rebuild = false)
    {
        if (_syncing || _current == null) return;
        var layout = _layout ?? StrategyScenarioLayout.For(_current.Id);
        var view = edit(layout.Display);
        // Controls also raise their events when they are attached or synchronised: nothing changed, nothing to save.
        if (view == layout.Display) return;
        _layout = layout with { View = view };
        _dirty = true;
        RefreshHeader();
        _chart.SetView(_layout.Display);
        if (rebuild) RefreshScenario();
    }

    // ───────────── scenario ─────────────

    private GeometryResult Solve(PatternDocument pattern)
    {
        // A saved pattern is identified by its version; a local pattern, which has none, by its content.
        Guid id = pattern.Sequence.Id;
        var key = (id, _current?.Locals.FirstOrDefault(p => p.Id == id)?.Json ?? _patternVersions.GetValueOrDefault(id).ToString("O"));
        if (_solved.Count > 512) _solved.Clear();
        if (!_solved.TryGetValue(key, out var result))
            _solved[key] = result = PatternGeometrySolver.Solve(pattern.Sequence, PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions));
        return result;
    }

    private string NameOf(Guid id)
    {
        var scope = new StrategyEditorScope(_presets, Resolved, _current?.Steps.Select(s => s.Info).ToArray() ?? [], Frames?.BaseSeconds);
        return scope.Name(id);
    }

    /// <summary>Rebuilds the drawing from the business definition and the layout (never the other way round).</summary>
    private void RefreshScenario()
    {
        if (_current == null)
        {
            _chart.Scenario = null;
            _chart.Trade = null;
            _chart.Marks = [];
            return;
        }
        _layout ??= StrategyScenarioLayout.For(_current.Id);
        var scenario = StrategyScenario.Build(_current, _layout, _patterns, _presets, Frames?.ChartSeconds, Solve, NameOf);
        _chart.SetView(_layout.Display);
        _chart.Scenario = scenario;
        if (!_simulated)
        {
            _chart.Marks = [];
            _chart.Trade = scenario.Trade(_current.Position);
            _chart.ModeText = "CONSTRUCTION · prix et heures illustratifs";
        }
        if (_selectedStep is Guid selected && scenario.Step(selected) == null) _selectedStep = null;
        _chart.SelectStep(_selectedStep);
        RefreshUndoButtons();
        if (!scenario.Problems.IsEmpty) SetScenarioStatus(string.Join("  ·  ", scenario.Problems));
    }

    private void SelectStep(Guid? id, bool fromList)
    {
        _selectedStep = id;
        if (fromList) _chart.SelectStep(id);
        foreach (var card in _body.Children.OfType<Border>().Where(b => b.Name?.StartsWith("StepCard", StringComparison.Ordinal) == true))
        {
            bool selected = card.Tag is Guid tag && tag == id;
            card.BorderThickness = new Thickness(selected ? 2 : 1);
            card.Classes.Set("selected", selected);
        }
        if (id is Guid step && _manualView.IsVisible && _body.Children.OfType<Border>().FirstOrDefault(b => b.Tag is Guid tag && tag == step) is { } shown)
            shown.BringIntoView();
        RefreshToolStates();
    }

    /// <summary>
    /// What the selection is on the chart: the step, its order, how it is drawn and what the preview did to it
    /// (automatic alignment, lock, illustration limits), so that a moved or retouched drawing is never mistaken for a rule.
    /// </summary>
    internal string? Selection(Guid stepId)
    {
        if (Scenario?.Step(stepId) is not { } drawn) return null;
        var parts = new List<string>
        {
            $"Étape {drawn.Index + 1} · {drawn.Name}",
            drawn.Kind switch
            {
                StrategyScenarioStepKind.Pattern => "pattern",
                StrategyScenarioStepKind.Candles => $"{drawn.Candles.Length} bougie(s)",
                _ => "zone de temps"
            }
        };
        if (drawn.Adjustment != null) parts.Add("alignée automatiquement pour illustrer ses comparaisons");
        if (drawn.Locked) parts.Add("aperçu verrouillé");
        if (drawn.Candles.Any(c => c.Edited)) parts.Add("bougies retouchées à la main (illustration)");
        var issues = Scenario.Problems.Where(p => p.StartsWith(drawn.Name + " :", StringComparison.Ordinal)).ToArray();
        if (issues.Length > 0) parts.Add(string.Join(" ", issues));
        return string.Join(" · ", parts) + ".";
    }

    // ───────────── step commands ─────────────

    private void AddStepFromChart()
    {
        if (_current == null || Busy()) return;
        EditStep(StrategyStep.New($"Étape {_current.Steps.Length + 1}"), true);
    }

    /// <summary>New step whose illustrative start is the place double-clicked on the chart (no time condition is created).</summary>
    internal void AddStepAt(long start)
    {
        if (_current == null || Busy()) return;
        EditStep(StrategyStep.New($"Étape {_current.Steps.Length + 1}"), true);
        _pendingStart = start;
        SetScenarioStatus("Nouvelle étape : elle sera placée à l'endroit choisi (position illustrative, aucune condition horaire).");
    }

    /// <summary>Gives a step just added from the chart its chosen illustrative position.</summary>
    private void PlaceNewStep(Guid stepId)
    {
        if (_pendingStart is not long start || _current == null) return;
        _pendingStart = null;
        _layout = (_layout ?? StrategyScenarioLayout.For(_current.Id)).With((_layout ?? StrategyScenarioLayout.For(_current.Id)).Step(stepId) with
        {
            StartNanoseconds = start
        });
    }

    /// <summary>
    /// A step dragged on the chart: its drawing moves and, when it passes another step on the time axis, the
    /// execution order follows its new place (one undoable action). Conditions are never rewritten.
    /// </summary>
    private void MoveStepGraphically(Guid stepId, long start, decimal shift)
    {
        if (_current == null) return;
        int from = _current.IndexOf(stepId);
        ChangeLayout(layout =>
        {
            var step = layout.Step(stepId);
            return layout.With(step with { StartNanoseconds = start, ShiftY = step.ShiftY + shift });
        }, "Étape déplacée : ordre d'exécution inchangé.");
        if (Scenario is not { } scenario || from < 0) return;
        // Time order of the drawing; simultaneous steps (a time zone and its first step) keep their business order.
        int to = scenario.Steps.OrderBy(s => s.StartNanoseconds).ThenBy(s => s.Index).Select(s => s.StepId).ToList().IndexOf(stepId);
        if (to < 0 || to == from) return;
        Change(_current.MoveStep(stepId, to), remember: false);
        ShowFlow();
        int problems = Diagnostics.Count;
        SetScenarioStatus($"Étape déplacée en position {to + 1} : l'ordre d'exécution suit le graphique." +
            (problems == 0 ? "" : $" {problems} anomalie(s) signalée(s), rien n'a été corrigé automatiquement."));
    }

    /// <summary>
    /// After a change of order from the list: the moved step returns to automatic placement, and if explicit
    /// positions still contradict the new order, every step does, so that the chart always shows the real order.
    /// </summary>
    private void FollowOrder(Guid movedStepId)
    {
        if (_current == null || _layout == null) return;
        _layout = _layout.With(_layout.Step(movedStepId) with { StartNanoseconds = null });
        RefreshScenario();
        if (Scenario is not { } scenario) return;
        var drawn = scenario.Steps.OrderBy(s => s.StartNanoseconds).ThenBy(s => s.Index).Select(s => s.StepId);
        if (drawn.SequenceEqual(_current.Steps.Select(s => s.Id))) return;
        _layout = _layout with { Steps = _layout.StepLayouts.Select(s => s with { StartNanoseconds = null }).ToImmutableArray() };
        RefreshScenario();
    }

    private void RetouchCandle(Guid stepId, StrategyCandleEdit delta) => ChangeLayout(layout =>
    {
        var step = layout.Step(stepId);
        return layout.With(step.WithEdit(step.Edit(delta.BarsAgo).Plus(delta)));
    }, "Bougie retouchée : prévisualisation seulement, aucune condition créée ni modifiée.");

    private void ResetPreview()
    {
        if (_layout == null) return;
        if (_selectedStep is Guid id)
            ChangeLayout(l => l.With(l.Step(id).ResetPreview()), "Aperçu de l'étape réinitialisé (conditions conservées).");
        else
            ChangeLayout(l => l with { Steps = l.StepLayouts.Select(s => s.ResetPreview()).ToImmutableArray() },
                "Aperçu réinitialisé (conditions conservées).");
    }

    private MenuItem AddPreviousCandleItem(Guid stepId) =>
        Item("Ajouter une bougie précédente", () => ChangeLayout(l => l.With(l.Step(stepId) with
        {
            PreviousCandles = Scenario?.Step(stepId)?.Candles.Length ?? 1
        }), "Une bougie précédente de plus est affichée (illustration)."));

    private MenuItem Item(string header, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private void ShowStepMenu(Guid stepId) => OpenStepMenu(stepId, _chart);

    /// <summary>The step menu, from a right click on the chart or from the « ⋯ » of its card (same commands).</summary>
    private void OpenStepMenu(Guid stepId, Control target)
    {
        if (_current == null || _current.IndexOf(stepId) is var index && index < 0) return;
        var step = _current.Steps[index];
        var dependents = _current.StepsReferring(stepId).Where(s => s.Id != stepId).Select(s => s.Name).ToList();
        if (_current.PositionRefers(stepId)) dependents.Add("position");
        bool confirm = _deleteStepPending == stepId;
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                Item("Modifier…", () => { if (!Busy()) EditStep(step, false); }),
                Item("Centrer", () => _chart.FitStep(stepId)),
                Item("Dupliquer", () => DuplicateStep(stepId), _step == null),
                Item("Monter (ordre d'exécution)", () => MoveStep(step, index - 1), index > 0 && _step == null),
                Item("Descendre (ordre d'exécution)", () => MoveStep(step, index + 1), index < _current.Steps.Length - 1 && _step == null),
                Item("Placer automatiquement", () => ChangeLayout(l => l.With(l.Step(stepId) with { StartNanoseconds = null }),
                    "Position automatique rétablie.")),
                AddPreviousCandleItem(stepId),
                Item("Retirer une bougie précédente", () => ChangeLayout(l => l.With(l.Step(stepId) with
                {
                    PreviousCandles = l.Step(stepId).PreviousCandles is > 1 and var p ? p - 1 : null
                }), "Une bougie précédente de moins est affichée (illustration)."), _layout?.Step(stepId).PreviousCandles != null),
                Item("Réinitialiser l'aperçu", () => ChangeLayout(l => l.With(l.Step(stepId).ResetPreview()), "Aperçu de l'étape réinitialisé.")),
                Item(_layout?.Step(stepId).Locked == true ? "Déverrouiller l'aperçu" : "Verrouiller l'aperçu (pas d'alignement auto)",
                    () => ChangeLayout(l => l.With(l.Step(stepId) with { Locked = !l.Step(stepId).Locked }),
                        "Verrou graphique modifié : il protège l'illustration, jamais les conditions.")),
                PlaceAfterMenu(step, index),
                Item("Créer une variante du pattern dans la bibliothèque", () => CreateVariant(stepId), step.PatternId is Guid p && _patterns.ContainsKey(p) && _step == null),
                new MenuItem { Header = "Pattern de l'étape", ItemsSource = LocalPatternItems(stepId, step).ToArray(), IsEnabled = step.PatternId != null },
                Item(confirm ? $"Confirmer la suppression{(dependents.Count > 0 ? $" (références invalides : {string.Join(", ", dependents)})" : "")}"
                    : "Supprimer…", () => RequestStepDeletion(step, dependents), _step == null)
            }
        };
        target.ContextMenu = menu;
        menu.Open(target);
    }

    /// <summary>Right click on an empty place of the chart: add a step there, framing and display.</summary>
    private void ShowEmptyMenu(long time, decimal price)
    {
        bool has = _current != null;
        string Check(bool on, string label) => (on ? "✓ " : "") + label;
        var view = _layout?.Display ?? new();
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                Item("Ajouter une étape ici", () => AddStepAt(time), has && _step == null),
                Item("Ajouter une étape bougies", AddCandleStep, has && _step == null),
                new Separator(),
                Item("Tout afficher", () => _chart.FitAll()),
                Item("Centrer la sélection", () => _chart.FitSelection()),
                Item("Centrer le RR", () => _chart.FitTrade(), _current?.Position != null),
                Item("Réinitialiser l'aperçu", ResetPreview, _layout != null),
                new Separator(),
                Item(Check(view.TimeAxis == StrategyTimeAxisMode.Compressed, "Temps compressé"),
                    () => _timeAxis.SelectedIndex = _timeAxis.SelectedIndex == 1 ? 0 : 1, has),
                Item(Check(view.Detailed, "Détaillé"), () => _detailed.IsChecked = _detailed.IsChecked != true, has),
                Item(Check(!view.ManualOnly, "Alignement auto"), () => _autoAlign.IsChecked = _autoAlign.IsChecked != true, has),
                Item(Check(view.Grid, "Grille"), () => _grid.IsChecked = _grid.IsChecked != true, has),
                Item("Paramètres d'affichage…", OpenDisplaySettings)
            }
        };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
    }

    /// <summary>Right click on the RR zone or on one of its levels: the position commands.</summary>
    private void ShowTradeMenu()
    {
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                Item("Configurer la position…", EditPosition, _current != null && _step == null),
                Item("Centrer la position", () => _chart.FitTrade()),
                Item("Retirer la position", RemovePosition, _current?.Position != null && _step == null)
            }
        };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
    }

    /// <summary>Connections: the step is explicitly placed after another one in the business order.</summary>
    private MenuItem PlaceAfterMenu(StrategyStep step, int index)
    {
        var targets = new List<MenuItem> { Item("En premier", () => MoveStep(step, 0), index > 0 && _step == null) };
        for (int i = 0; i < _current!.Steps.Length; i++)
        {
            if (i == index) continue;
            int target = i < index ? i + 1 : i;
            var other = _current.Steps[i];
            targets.Add(Item($"Après « {i + 1} · {other.Name} »", () => MoveStep(step, target), target != index && _step == null));
        }
        return new MenuItem { Header = "Placer après… (ordre d'exécution)", ItemsSource = targets };
    }

    /// <summary>
    /// Local specialisation of the trigger pattern of a step: the pattern is copied under a new identifier and
    /// the step (and the references to its occurrence) use the copy; the original and the other strategies
    /// are never changed. The copy is then edited in Price Action Studio like any pattern.
    /// </summary>
    internal void CreateVariant(Guid stepId)
    {
        if (_current == null || Busy() || _current.Steps.FirstOrDefault(s => s.Id == stepId) is not { PatternId: Guid original } step ||
            !_patterns.TryGetValue(original, out var pattern)) return;
        Guid id = Guid.NewGuid();
        string name = pattern.Name + " (variante)";
        var copy = pattern with { Name = name, Sequence = pattern.Sequence with { Id = id } };
        try { copy.Save(_patternStore); }
        catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error) || error is System.IO.IOException or UnauthorizedAccessException)
        {
            SetScenarioStatus($"Variante non créée : {error.Message}");
            return;
        }
        LoadPatterns();
        StrategyTerm Rewrite(StrategyTerm term) => term with
        {
            Occurrence = term.Occurrence is { Selector: StrategyOccurrenceSelector.Step } r && r.StepId == stepId && r.PatternId == original
                ? r with { PatternId = id } : term.Occurrence,
            Left = term.Left == null ? null : Rewrite(term.Left),
            Right = term.Right == null ? null : Rewrite(term.Right)
        };
        StrategyCondition Map(StrategyCondition node) => node with
        {
            Comparison = node.Comparison is { } c ? c with { Left = Rewrite(c.Left), Right = Rewrite(c.Right) } : null,
            Children = node.Children.Select(Map).ToImmutableArray()
        };
        var steps = _current.Steps.Select(s => (s.Id == stepId ? s with { PatternId = id } : s) with
        {
            Validation = Map(s.Validation), Invalidation = Map(s.Invalidation)
        }).ToImmutableArray();
        var position = _current.Position is { } plan ? plan with
        {
            EntryPrice = plan.EntryPrice == null ? null : Rewrite(plan.EntryPrice), StopLoss = Rewrite(plan.StopLoss),
            TakeProfit = plan.TakeProfit == null ? null : Rewrite(plan.TakeProfit)
        } : null;
        Change(_current with { Steps = steps, Position = position });
        ShowFlow();
        SetScenarioStatus($"Variante « {name} » créée et utilisée par « {step.Name} » : le pattern original n'est pas modifié. " +
            "Modifiez la variante dans Price Action Studio.");
    }

    private void RequestStepDeletion(StrategyStep step, IReadOnlyList<string> dependents)
    {
        if (_deleteStepPending != step.Id)
        {
            _deleteStepPending = step.Id;
            SetScenarioStatus(dependents.Count == 0
                ? $"Supprimer « {step.Name} » ? Rouvrez le menu et confirmez."
                : $"« {step.Name} » est référencée par : {string.Join(", ", dependents)}. Ces références ne seront pas supprimées " +
                  "mais signalées comme invalides. Rouvrez le menu et confirmez.");
            return;
        }
        _deleteStepPending = null;
        RemoveStep(step);
    }

    internal void DuplicateStep(Guid stepId)
    {
        if (_current == null || Busy()) return;
        var document = _current.DuplicateStep(stepId, out var copy);
        // A local pattern is copied with the step: editing one copy never changes the other.
        if (copy.PatternId is Guid local && document.IsLocalPattern(local) &&
            document.WithLocalPatterns(new Dictionary<Guid, PatternDocument>()).TryGetValue(local, out var pattern))
        {
            var own = pattern.Duplicate(pattern.Name);
            var renamed = copy with { PatternId = own.Sequence.Id };
            document = document.ReplaceStep(renamed).WithLocalPattern(own);
            copy = renamed;
        }
        var source = (_layout ?? StrategyScenarioLayout.For(_current.Id)).Step(stepId);
        Change(document);
        _layout = (_layout ?? StrategyScenarioLayout.For(_current.Id)).With(source with { StepId = copy.Id, StartNanoseconds = null });
        _selectedStep = copy.Id;
        ShowFlow();
        SetScenarioStatus($"Étape dupliquée : « {copy.Name} » (nouvel identifiant, placée après l'originale).");
    }

    private void ShowCandleMenu(Guid stepId, int barsAgo)
    {
        var candle = Scenario?.Step(stepId)?.Candle(barsAgo);
        if (candle == null) return;
        bool both = candle.Candle.Direction == MarketData.Core.PriceAction.CandleDirectionConstraint.Both;
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                Item("Inverser l'orientation (Both reste Both)", () => RetouchCandle(stepId, new(barsAgo, Inverted: true)), both),
                Item("Réinitialiser cette bougie", () => ChangeLayout(l => l.With(l.Step(stepId).WithEdit(new(barsAgo))),
                    "Bougie réinitialisée (conditions conservées).")),
                AddPreviousCandleItem(stepId),
                Item("Retouches numériques…", () =>
                {
                    var flyout = new Flyout { Content = RetouchEditor(stepId, barsAgo), Placement = PlacementMode.Pointer };
                    flyout.ShowAt(_chart);
                }),
                Item("Comparer à partir d'ici…", () => { _compare.IsChecked = true; })
            }.Concat(LocalCandleItems(stepId, barsAgo)).ToArray()
        };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
    }

    /// <summary>Numeric editor of the four Deltas of a candle's manual retouch (same values as the handles).</summary>
    internal Control RetouchEditor(Guid stepId, int barsAgo)
    {
        var edit = (_layout ?? StrategyScenarioLayout.For(_current?.Id ?? Guid.Empty)).Step(stepId).Edit(barsAgo);
        NumericUpDown Input(string name, decimal value) => new()
        {
            Name = name, Value = value, Increment = FuturesInstrument.Nq.TickSize, Minimum = -1_000_000, Maximum = 1_000_000,
            FormatString = "0.##", Width = 130
        };
        var y = Input("RetouchDeltaY", edit.DeltaY);
        var body = Input("RetouchDeltaBody", edit.DeltaBody);
        var upper = Input("RetouchDeltaUpperWick", edit.DeltaUpperWick);
        var lower = Input("RetouchDeltaLowerWick", edit.DeltaLowerWick);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto") };
        var rows = new (string Label, NumericUpDown Input)[] { ("DeltaY (translation)", y), ("DeltaBody (corps)", body),
            ("DeltaUpperWick (mèche haute)", upper), ("DeltaLowerWick (mèche basse)", lower) };
        for (int i = 0; i < rows.Length; i++)
        {
            var label = new TextBlock { Text = rows[i].Label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) };
            Grid.SetRow(label, i);
            Grid.SetRow(rows[i].Input, i);
            Grid.SetColumn(rows[i].Input, 1);
            grid.Children.Add(label);
            grid.Children.Add(rows[i].Input);
        }
        var apply = ButtonFor("Appliquer", () => ChangeLayout(l => l.With(l.Step(stepId).WithEdit(edit with
        {
            DeltaY = y.Value ?? 0, DeltaBody = body.Value ?? 0, DeltaUpperWick = upper.Value ?? 0, DeltaLowerWick = lower.Value ?? 0
        })), "Bougie retouchée (valeurs numériques) : prévisualisation seulement."), "RetouchApplyButton");
        return new StackPanel
        {
            Spacing = 6,
            Children = { new TextBlock { Text = barsAgo == 0 ? "Retouches de N" : $"Retouches de N-{barsAgo}", FontWeight = FontWeight.SemiBold }, grid, apply }
        };
    }

    // ───────────── trigger levels on the chart ─────────────

    /// <summary>
    /// Uses a characteristic picked on the chart for a level of the trigger, read at the last step (the moment the
    /// position is built), with an optional offset in ticks. The expression is stored, never the drawn price.
    /// </summary>
    internal string? SetTradeLevel(string level, StrategyScenarioPoint point, string name, int ticks = 0)
    {
        if (_current == null || Busy()) return "Terminez l'édition en cours.";
        if (_current.Steps.IsEmpty) return Refuse("ajoutez d'abord une étape.");
        var last = _current.Steps[^1];
        StrategyTerm term;
        try { term = TermFor((point, name), last); }
        catch (InvalidOperationException error) { return Refuse(error.Message); }
        if (ticks != 0)
            term = StrategyTerm.Binary(ticks > 0 ? StrategyTermKind.Add : StrategyTermKind.Subtract, term,
                StrategyTerm.Binary(StrategyTermKind.Multiply, StrategyTerm.Const(Math.Abs(ticks)), new StrategyTerm(StrategyTermKind.TickSize)));
        var plan = _current.Position;
        StrategyPositionPlan next;
        switch (level)
        {
            case "SL" when plan == null:
                decimal? close = Scenario?.Step(last.Id)?.Candles.LastOrDefault()?.Candle.Close;
                var direction = close is decimal c && point.Value > c ? StrategyDirection.Short : StrategyDirection.Long;
                next = new StrategyPositionPlan(direction, StrategyEntryKind.MarketNextOpen, null, term, null, RiskReward: 2);
                break;
            case "SL": next = plan! with { StopLoss = term }; break;
            case "TP" when plan != null: next = plan with { TakeProfit = term, RiskReward = null }; break;
            case "Entry" when plan != null: next = plan with { Entry = StrategyEntryKind.Limit, EntryPrice = term }; break;
            default: return Refuse("définissez d'abord le Stop Loss (il crée le déclencheur).");
        }
        var candidate = _current with { Position = next };
        var problems = candidate.Diagnose(_patterns, _presets, Frames).Where(d => d.Message.StartsWith("Position ·")).ToArray();
        if (problems.Length != 0) return Refuse(string.Join(" ", problems.Select(p => p.Message)));
        Change(candidate);
        ShowFlow();
        SetScenarioStatus($"{level} défini : {term.Describe(NameOf)} (expression lue à la dernière étape ; modifiable avec « Déclencheur »).");
        return null;

        string Refuse(string message)
        {
            SetScenarioStatus($"{level} non défini : {message}");
            return message;
        }
    }

    private MenuItem LevelMenu(string header, string level, StrategyScenarioPoint point, string name, bool enabled)
    {
        var offsets = new[] { 0, -1, -2, 1, 2 }.Select(t => Item(t == 0 ? "Au niveau" : $"{(t > 0 ? "+" : "−")} {Math.Abs(t)} tick(s)",
            () => SetTradeLevel(level, point, name, t))).ToArray();
        return new MenuItem { Header = header, ItemsSource = offsets, IsEnabled = enabled };
    }

    /// <summary>
    /// A level of the trigger dragged on the chart: a constant becomes the new value, the RR ratio of a TP
    /// expressed in R is recomputed; a level computed by an expression is never replaced by a drawn price.
    /// </summary>
    internal void MoveTradeLevel(string level, decimal price)
    {
        if (_current?.Position is not { } plan || Busy()) return;
        var trade = _chart.Trade;
        StrategyPositionPlan? next = null;
        string message;
        var term = level switch { "Entry" => plan.EntryPrice, "SL" => plan.StopLoss, _ => plan.TakeProfit };
        if (level == "Entry" && plan.Entry == StrategyEntryKind.MarketNextOpen)
            message = "Entrée au marché : le prix d'exécution dépend du marché, il ne se déplace pas.";
        else if (level == "TP" && plan.TakeProfit == null && trade is { Entry: decimal e, StopLoss: decimal sl } && e != sl)
        {
            decimal ratio = Math.Round(Math.Abs(price - e) / Math.Abs(e - sl), 2);
            next = ratio > 0 ? plan with { RiskReward = ratio } : null;
            message = next == null ? "Ratio nul refusé." : $"Paramètre modifié : TP à {ratio} R (le TP reste exprimé en risque initial).";
        }
        else if (term is { Kind: StrategyTermKind.Constant })
        {
            var value = StrategyTerm.Const(price);
            next = level switch { "Entry" => plan with { EntryPrice = value }, "SL" => plan with { StopLoss = value }, _ => plan with { TakeProfit = value } };
            message = $"Valeur constante modifiée : {level} = {price:0.##}.";
        }
        else
            message = $"{level} dynamique ({term?.Describe(NameOf)}) : déplacement illustratif non appliqué ; modifiez l'expression avec « Déclencheur ».";
        if (next != null)
        {
            var candidate = _current with { Position = next };
            var problems = candidate.Diagnose(_patterns, _presets, Frames).Where(d => d.Message.StartsWith("Position ·")).ToArray();
            if (problems.Length == 0)
            {
                Change(candidate);
                ShowFlow();
            }
            else message = "Refusé : " + string.Join(" ", problems.Select(p => p.Message));
        }
        _chart.InvalidateVisual();
        SetScenarioStatus(message);
    }

    // ───────────── comparisons drawn on the chart: edit and delete ─────────────

    private (StrategyStep Step, StrategyCondition Node)? Find(StrategyScenarioLink link)
    {
        if (_current == null || _current.IndexOf(link.OwnerStepId) is var index && index < 0) return null;
        var step = _current.Steps[index];
        var root = link.Invalidation ? step.Invalidation : step.Validation;
        return root.Nodes().FirstOrDefault(n => n.Id == link.ConditionId) is { } node ? (step, node) : null;
    }

    private static StrategyStep WithRoot(StrategyStep step, bool invalidation, StrategyCondition root) =>
        invalidation ? step with { Invalidation = root } : step with { Validation = root };

    private static StrategyCondition Without(StrategyCondition root, Guid id) => root.Id == id ? StrategyCondition.None() : root.Remove(id);

    private void ShowLinkMenu(StrategyScenarioLink link)
    {
        if (Find(link) is not { } found) return;
        var comparison = found.Node.Comparison!;
        var operators = StrategyComparison.Operators.Select(op => Item(op == comparison.Operator ? $"✓ {op}" : op,
            () => EditComparison(link, c => c with { Operator = op }))).ToArray();
        string mirrored = comparison.Operator switch { ">" => "<", ">=" => "<=", "<" => ">", "<=" => ">=", var same => same };
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                new MenuItem { Header = link.Text, IsEnabled = false },
                new MenuItem { Header = "Opérateur", ItemsSource = operators },
                Item("Inverser les opérandes", () => EditComparison(link, c => new StrategyComparison(c.Right, mirrored, c.Left))),
                Item(link.Invalidation ? "Déplacer en validation" : "Déplacer en invalidation", () => MoveComparison(link)),
                Item("Modifier dans l'éditeur…", () => { if (!Busy()) EditStep(found.Step, false); }),
                Item("Centrer", () => _chart.FitLink(link)),
                Item("Supprimer la comparaison", () => RemoveComparison(link))
            }
        };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
    }

    /// <summary>Changes a comparison drawn on the chart (same node, same identifier), checked by the real evaluator.</summary>
    internal string? EditComparison(StrategyScenarioLink link, Func<StrategyComparison, StrategyComparison> edit)
    {
        if (Busy() || Find(link) is not { } found) return "Comparaison introuvable.";
        var comparison = edit(found.Node.Comparison!);
        try { StrategyExpressionEvaluator.Check(comparison, _presets, found.Step.Mode, ScopeFor(found.Step).References); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            SetScenarioStatus("Modification refusée : " + error.Message);
            return error.Message;
        }
        var root = link.Invalidation ? found.Step.Invalidation : found.Step.Validation;
        Change(_current!.ReplaceStep(WithRoot(found.Step, link.Invalidation, root.Replace(found.Node with { Comparison = comparison }))));
        ShowFlow();
        SetScenarioStatus($"Comparaison modifiée : {comparison.Describe(NameOf)}");
        return null;
    }

    /// <summary>Removes a comparison; the candles and objects it reads are kept.</summary>
    internal void RemoveComparison(StrategyScenarioLink link)
    {
        if (Busy() || Find(link) is not { } found) return;
        var root = link.Invalidation ? found.Step.Invalidation : found.Step.Validation;
        Change(_current!.ReplaceStep(WithRoot(found.Step, link.Invalidation, Without(root, found.Node.Id))));
        ShowFlow();
        SetScenarioStatus($"Comparaison supprimée de « {found.Step.Name} » : {link.Text} (bougies et objets conservés).");
    }

    /// <summary>Moves a comparison between the validation and the invalidation of its step (AND with the others).</summary>
    internal void MoveComparison(StrategyScenarioLink link)
    {
        if (Busy() || Find(link) is not { } found) return;
        var from = link.Invalidation ? found.Step.Invalidation : found.Step.Validation;
        var to = link.Invalidation ? found.Step.Validation : found.Step.Invalidation;
        var step = WithRoot(found.Step, link.Invalidation, Without(from, found.Node.Id));
        step = WithRoot(step, !link.Invalidation, to.And(found.Node));
        Change(_current!.ReplaceStep(step));
        ShowFlow();
        SetScenarioStatus($"Comparaison déplacée en {(link.Invalidation ? "validation" : "invalidation")} : {link.Text}");
    }

    // ───────────── comparisons built on the chart ─────────────

    private void CharacteristicPicked(StrategyScenarioPoint point, IReadOnlyList<string> names)
    {
        if (names.Count > 1)
        {
            // Several characteristics share the position (Close and BodyHigh…): the user chooses.
            var menu = new ContextMenu { ItemsSource = names.Select(n => Item(Reference(point, n), () => Picked(point, n))).ToArray() };
            _chart.ContextMenu = menu;
            menu.Open(_chart);
            return;
        }
        Picked(point, names[0]);
    }

    private static string Reference(StrategyScenarioPoint point, string name) =>
        point.DrawingId != null ? point.Annotation.Label : PatternExpressionSyntax.Reference(true, point.BarsAgo, name);

    private void Picked(StrategyScenarioPoint point, string name)
    {
        string label = $"{Scenario?.Step(point.StepId)?.Name} · {Reference(point, name)} = {point.Value:0.##}";
        if (_compare.IsChecked != true)
        {
            if (_step != null && StrategyTermEditor.ActiveFormula is { } formula && point.DrawingId == null && point.StepId == _step.Id)
            {
                StrategyTermEditor.Insert(formula, Reference(point, name));
                SetScenarioStatus($"Inséré dans la formule : {Reference(point, name)}");
                return;
            }
            SetScenarioStatus(label);
            bool hasPlan = _current?.Position != null;
            var menu = new ContextMenu
            {
                ItemsSource = new object[]
                {
                    new MenuItem { Header = label, IsEnabled = false },
                    Item("Comparer à partir d'ici", () => { _compare.IsChecked = true; Picked(point, name); }),
                    LevelMenu("Stop Loss du déclencheur", "SL", point, name, _current != null),
                    LevelMenu("Take Profit du déclencheur", "TP", point, name, hasPlan),
                    LevelMenu("Entrée limite du déclencheur", "Entry", point, name, hasPlan),
                    Item("Centrer", () => _chart.FitSelection())
                }
            };
            _chart.ContextMenu = menu;
            menu.Open(_chart);
            return;
        }
        if (_firstOperand is not { } first)
        {
            _firstOperand = (point, name);
            _chart.PendingPoint = point with { Annotation = point.Annotation with { Label = Reference(point, name) } };
            _chart.InvalidateVisual();
            SetScenarioStatus($"Premier opérande : {label}. Cliquez la seconde caractéristique.");
            return;
        }
        _firstOperand = null;
        _chart.PendingPoint = null;
        ChooseOperator(first, (point, name));
    }

    private void ChooseOperator((StrategyScenarioPoint Point, string Name) left, (StrategyScenarioPoint Point, string Name) right)
    {
        decimal a = left.Point.Value, b = right.Point.Value;
        string suggested = a > b ? ">" : a < b ? "<" : "==";
        var operators = StrategyComparison.Operators.OrderBy(o => o == suggested ? 0 : 1).ToArray();
        var validation = operators.Select(op => Item($"{Reference(left.Point, left.Name)} {op} {Reference(right.Point, right.Name)}",
            () => AddComparison(left, op, right, false))).ToArray();
        var invalidation = new MenuItem
        {
            Header = "En condition d'invalidation",
            ItemsSource = operators.Select(op => Item(op, () => AddComparison(left, op, right, true))).ToArray()
        };
        var menu = new ContextMenu { ItemsSource = validation.Cast<object>().Append(invalidation).Append(Item("Annuler", () => { })).ToArray() };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
    }

    /// <summary>
    /// Builds the real comparison from two picked characteristics and adds it (AND) to the later step in
    /// business order, the only one allowed to read both. Nothing is created when a side cannot be expressed.
    /// </summary>
    internal string? AddComparison((StrategyScenarioPoint Point, string Name) left, string op, (StrategyScenarioPoint Point, string Name) right,
        bool invalidation)
    {
        if (_current == null || Busy()) return "Terminez l'édition en cours.";
        int li = _current.IndexOf(left.Point.StepId), ri = _current.IndexOf(right.Point.StepId);
        if (li < 0 || ri < 0) return Refuse("Étape introuvable.");
        var owner = _current.Steps[Math.Max(li, ri)];
        if (!invalidation && TryAddLocalPatternComparison(owner, left, op, right, out var refused)) return refused;
        try
        {
            var comparison = new StrategyComparison(TermFor(left, owner), op, TermFor(right, owner));
            StrategyExpressionEvaluator.Check(comparison, _presets, owner.Mode, ScopeFor(owner).References);
            var root = invalidation ? owner.Invalidation : owner.Validation;
            root = root.And(StrategyCondition.Leaf(comparison));
            var updated = invalidation ? owner with { Invalidation = root } : owner with { Validation = root };
            Change(_current.ReplaceStep(updated));
            _selectedStep = owner.Id;
            ShowFlow();
            _compare.IsChecked = false;
            SetScenarioStatus($"Comparaison ajoutée à « {owner.Name} » ({(invalidation ? "invalidation" : "validation")}) : {comparison.Describe(NameOf)}");
            return null;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            return Refuse(error.Message);
        }

        string Refuse(string message)
        {
            SetScenarioStatus("Comparaison non créée : " + message);
            return message;
        }
    }

    /// <summary>
    /// Two characteristics of the same step whose pattern is local (a construction or « + Étape bougies »): the
    /// comparison joins the pattern's own conditions, as « Ajouter une comparaison… » of the candle menu does, so the
    /// Delta solver adapts the candles. Returns false when the comparison is not a pattern condition (another step, a
    /// drawing, a saved pattern, an illustrative candle outside the pattern): it then stays a strategy comparison.
    /// </summary>
    private bool TryAddLocalPatternComparison(StrategyStep owner, (StrategyScenarioPoint Point, string Name) left, string op,
        (StrategyScenarioPoint Point, string Name) right, out string? error)
    {
        error = null;
        if (left.Point.StepId != owner.Id || right.Point.StepId != owner.Id || left.Point.DrawingId != null ||
            right.Point.DrawingId != null || !LocalStep(owner.Id, out _, out var pattern)) return false;
        var candles = pattern.Sequence.Candles;
        if (candles.FirstOrDefault(c => c.BarsAgo == Math.Min(left.Point.BarsAgo, right.Point.BarsAgo)) is not { } candle ||
            candles.All(c => c.BarsAgo != Math.Max(left.Point.BarsAgo, right.Point.BarsAgo))) return false;
        var library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);
        var syntax = new PatternExpressionSyntax(library);
        var a = syntax.Parse(PatternExpressionSyntax.Reference(true, left.Point.BarsAgo, left.Name));
        var b = syntax.Parse(PatternExpressionSyntax.Reference(true, right.Point.BarsAgo, right.Name));
        if (a.Term is not { } leftTerm || b.Term is not { } rightTerm) return false;
        var rule = new PatternRule(Guid.NewGuid(), new PatternComparison(candle.Id, leftTerm, op, rightTerm), []);
        var root = library.Conditions;
        // Same place as the rule window's new comparison: an AND of the existing conditions and the new one.
        root = root.Comparison == null && !root.UseOr && !root.Negated
            ? root with { Children = root.Children.Add(rule) }
            : PatternRule.Group([root, rule]);
        string text = new PatternComparison(candle.Id, leftTerm, op, rightTerm).Describe(library);
        if (!ApplyLocalConditions(owner.Id, pattern.Sequence.Id, library, root))
        {
            error = "Comparaison non ajoutée au pattern local.";
            return true;
        }
        _selectedStep = owner.Id;
        _compare.IsChecked = false;
        SetScenarioStatus($"Condition ajoutée au pattern local de « {owner.Name} » : {text} (les bougies s'adaptent).");
        return true;
    }

    private StrategyTerm TermFor((StrategyScenarioPoint Point, string Name) side, StrategyStep owner)
    {
        var point = side.Point;
        var step = _current!.Steps[_current.IndexOf(point.StepId)];
        if (point.DrawingId is Guid drawing)
        {
            if (step.Id == owner.Id || step.PatternId is not Guid pattern)
                throw new InvalidOperationException("un dessin de pattern se lit depuis une étape suivante (occurrence retenue).");
            var field = side.Name == "Bottom" ? StrategyObjectField.Bottom : StrategyObjectField.Top;
            return StrategyTerm.Object(StrategyTerm.FromStep(step.Id, pattern), drawing, field);
        }
        var library = step.Id == owner.Id ? _presets
            : Resolved.TryGetValue(step.PatternId ?? Guid.Empty, out var source)
                ? PatternPresetLibrary.FromDefinitions(source.Presets, source.Conditions) : _presets;
        var parsed = new PatternExpressionSyntax(library).Parse(PatternExpressionSyntax.Reference(true, point.BarsAgo, side.Name));
        if (parsed.Term is not { } price)
            throw new InvalidOperationException($"« {side.Name} » n'est pas une caractéristique utilisable ici ({parsed.Diagnostic?.Message}).");
        if (step.Id == owner.Id) return StrategyTerm.Of(price);
        if (step.PatternId is not Guid id)
            throw new InvalidOperationException($"l'étape « {step.Name} » n'a pas de pattern : ses bougies ne sont pas référençables " +
                "depuis une autre étape (seul son instant de validation l'est).");
        return StrategyTerm.AtOccurrence(StrategyTerm.FromStep(step.Id, id), price);
    }

    // ───────────── graphic simulation on the real engine ─────────────

    /// <summary>
    /// Runs the real <see cref="StrategyRunner"/> on the synthetic series of the scenario and shows what it did.
    /// It illustrates the configuration; it is not a statistical result and never touches historical data.
    /// </summary>
    internal void Simulate()
    {
        if (_current == null || Scenario is not { } scenario) return;
        var series = scenario.ToSeries(Frames?.ChartSeconds);
        if (series.Bars.IsEmpty)
        {
            SetScenarioStatus(string.Join(" ", series.Problems));
            return;
        }
        StrategyRunner runner;
        try
        {
            runner = new StrategyRunner(_current, _patterns, _presets, FuturesInstrument.Nq,
                TimeframeCatalog.Nanoseconds(series.BaseSeconds), Frames?.ChartSeconds is int chart && chart % series.BaseSeconds == 0 ? chart : StrategyScenario.DefaultSeconds)
            { EvaluateFromNanoseconds = series.EvaluateFromNanoseconds };
            StrategyFastBacktest.Run(runner, series.Bars, 0);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            SetScenarioStatus("Simulation impossible : " + error.Message);
            return;
        }
        var attempt = runner.Attempts.FirstOrDefault(a => a.AllStepsValidated(_current.Steps.Length)) ?? runner.Attempts.LastOrDefault();
        var marks = new List<StrategyScenarioMark>();
        if (attempt != null)
            foreach (var transition in attempt.Transitions)
            {
                int number = transition.StepId is Guid sid ? _current.IndexOf(sid) + 1 : 0;
                string? text = transition.Kind switch
                {
                    StrategyTransitionKind.Validated => $"✓ {number}",
                    StrategyTransitionKind.Invalidated => $"✗ {number} invalidée",
                    StrategyTransitionKind.Expired => $"✗ {number} expirée",
                    StrategyTransitionKind.PersistenceBroken => $"✗ {number} persistance",
                    StrategyTransitionKind.EntryFilled => "Entrée exécutée",
                    StrategyTransitionKind.Exited => "Sortie",
                    StrategyTransitionKind.Rejected => "Ordre refusé",
                    _ => null
                };
                if (text != null)
                    marks.Add(new(transition.TimeNanoseconds, transition.StepId,
                        transition.Kind is StrategyTransitionKind.Invalidated or StrategyTransitionKind.Expired or
                            StrategyTransitionKind.PersistenceBroken or StrategyTransitionKind.Rejected, text));
            }
        _simulated = true;
        _chart.Marks = marks;
        _chart.ModeText = "SIMULATION · moteur réel sur bougies synthétiques — illustration, pas un résultat statistique";
        if (attempt?.Position is { } position)
        {
            decimal? entry = position.EntryPrice ?? position.LimitPrice ?? position.ReferencePrice;
            long start = position.FilledAtNanoseconds ?? position.PlacedAtNanoseconds;
            _chart.Trade = new StrategyScenarioTrade(position.Direction, position.Quantity, start,
                start + (scenario.End - scenario.Start) / 4 + 1, entry, position.StopLoss, position.TakeProfit, true,
                "Niveaux calculés par le moteur");
        }
        int validated = attempt?.Bindings.Length ?? 0;
        SetScenarioStatus(attempt == null
            ? "Simulation : l'étape 1 n'est jamais validée sur ce scénario."
            : $"Simulation : {validated}/{_current.Steps.Length} étape(s) validée(s) · résultat {attempt.Outcome}" +
              (attempt.Reason is { } reason ? $" ({reason})" : "") + (series.Problems.IsEmpty ? "" : " · " + string.Join(" ", series.Problems)));
    }
}
