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
/// delete) change the document explicitly; moving a step only changes the presentation layout, saved in its
/// own file. Undo and redo cover both.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    private readonly StrategyScenarioLayoutStore _layouts;
    private StrategyScenarioLayout? _layout;
    private readonly StrategyScenarioChart _chart = new() { Name = "ScenarioChart" };
    private readonly TextBlock _scenarioStatus = new() { Name = "ScenarioStatus", TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private readonly ToggleButton _selectTool = new() { Name = "ScenarioSelectButton", Margin = new Thickness(3) };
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
    // An end of a comparison being moved to another characteristic (refonte §19): the next characteristic clicked.
    private (StrategyScenarioLink Link, bool Left)? _relink;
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
    /// The scenario chart with its vertical toolbar: selection, construction, patterns, comparison (a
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
            AsItem(ButtonFor("Ajouter des bougies libres", AddFreeCandles, "ScenarioAddCandlesButton")),
            _toolAddHistory,
            Hint("Double-clic sur une zone vide : nouvelle étape à cet endroit. Clic, Ctrl+clic ou Ctrl+glisser : sélection, puis barre de création."));
        var patterns = Group("Patterns", LucideIconNames.ChartCandlestick, "ToolPatternsButton",
            MenuTitle("PATTERNS"),
            AsItem(ButtonFor("Patterns…", OpenPatternLibrary, "ScenarioPatternsButton")),
            AsItem(ButtonFor("Presets mathématiques", OpenPatternPresets, "ScenarioPresetsButton")),
            MenuSeparator(),
            MenuTitle("ÉTAPE SÉLECTIONNÉE"),
            _toolEditLocal, _toolMakeLocal, _toolPublish, _toolVariant,
            Hint("Clic droit sur une bougie : direction, paramètres, comparaisons et conditions du pattern."));
        static void ConfigureTool(ToggleButton button, LucideIconNames icon, string label, string tip)
        {
            button.Classes.Add("sb-tool");
            var glyph = new Lucide { Icon = icon, Width = 17, Height = 17, StrokeThickness = 1.6 };
            glyph[!Lucide.StrokeBrushProperty] = button[!ForegroundProperty];
            button.Content = glyph;
            ToolTip.SetTip(button, tip);
            Avalonia.Automation.AutomationProperties.SetName(button, label);
        }
        ConfigureTool(_selectTool, LucideIconNames.SquareDashedMousePointer, "Sélectionner",
            "Sélectionner pour créer un pattern, une étape ou une stratégie. Cliquez ou tracez un rectangle. Ctrl pour ajouter ou retirer. Échap pour quitter.");
        ConfigureTool(_drawRectangle, LucideIconNames.Square, "Rectangle",
            "Créer un rectangle sur les bougies locales. Cliquez un rectangle existant pour le configurer.");
        ConfigureTool(_drawLine, LucideIconNames.Minus, "Ligne horizontale",
            "Créer une ligne horizontale sur les bougies locales. Cliquez une ligne existante pour la configurer.");
        ConfigureTool(_compare, LucideIconNames.Spline, "Comparer",
            "Mode comparaison : cliquez une caractéristique (point bleu) puis une seconde, puis choisissez l'opérateur. Échap pour quitter.");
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

        var tools = new StackPanel { Children = { _selectTool, construction, _drawRectangle, _drawLine, patterns, _compare, position, framing, display } };
        var toolbar = new Border { Child = tools };
        toolbar.Classes.Add("sb-toolbar");
        foreach (var menu in new[] { construction, patterns, position, framing, display }) menu.Opened += RefreshToolStates;

        _chart.ComparisonPicking = () => _compare.IsChecked == true || _relink != null;
        _chart.DrawingPointPicked += PickDrawingPoint;
        _drawRectangle.IsCheckedChanged += (_, _) => ToggleDrawing(_drawRectangle, PatternDrawingKind.Rectangle);
        _drawLine.IsCheckedChanged += (_, _) => ToggleDrawing(_drawLine, PatternDrawingKind.HorizontalLine);
        _selectTool.IsCheckedChanged += (_, _) =>
        {
            _chart.RectangleSelection = _selectTool.IsChecked == true;
            if (!_chart.RectangleSelection) return;
            CloseDrawingPanel();
            _compare.IsChecked = false;
            _relink = null;
            _chart.Focus();
            SetScenarioStatus("Cliquez ou tracez un rectangle pour sélectionner les objets à regrouper. Ctrl+clic pour ajouter ou retirer.");
        };
        _compare.IsCheckedChanged += (_, _) =>
        {
            if (_compare.IsChecked == true)
            {
                CloseDrawingPanel();
                _selectTool.IsChecked = false;
            }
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
        _chart.StepEditRequested += id =>
        {
            if (EnterGroupAt(id)) return;
            if (_current?.Steps.FirstOrDefault(s => s.Id == id) is { } step && !Busy()) EditStep(step, false);
        };
        _chart.StepMenuRequested += ShowStepMenu;
        _chart.CandleMenuRequested += ShowCandleMenu;
        _chart.DrawingClicked = DrawingClicked;
        _chart.DrawingMenuRequested = ShowDrawingMenu;
        _chart.StepMoved += MoveStepGraphically;
        _chart.CharacteristicPicked += CharacteristicPicked;
        _chart.LinkMenuRequested += ShowLinkMenu;
        _chart.TradeLevelMoved += MoveTradeLevel;
        _chart.EmptyDoubleClicked += (time, _) => AddStepAt(time);
        _chart.KeyDown += (_, e) =>
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Z) { Undo(); e.Handled = true; }
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Y) { Redo(); e.Handled = true; }
            else if (e.Key == Key.F) { _chart.FitAll(); e.Handled = true; }
            else if (e.Key == Key.Escape)
            {
                if (_drawingPanel.IsVisible) CloseDrawingPanel();
                else ExitSelection();
                e.Handled = true;
            }
        };

        _chart.EmptyMenuRequested += ShowEmptyMenu;
        _chart.TradeMenuRequested += ShowTradeMenu;

        var panel = new DockPanel { Name = "GraphView" };
        DockPanel.SetDock(toolbar, Avalonia.Controls.Dock.Left);
        panel.Children.Add(toolbar);
        DockPanel.SetDock(_drawingPanel, Avalonia.Controls.Dock.Right);
        panel.Children.Add(_drawingPanel);
        panel.Children.Add(WorkspaceOverlay());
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
        {
            var library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);
            result = PatternGeometrySolver.Solve(PatternIllustrationBuilder.Proportioned(pattern.Sequence), library);
            // The proportions are only a matter of drawing: they never make a pattern unsolved.
            if (result.Status != GeometryStatus.Satisfied) result = PatternGeometrySolver.Solve(pattern.Sequence, library);
            _solved[key] = result;
        }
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
        PushSelection();
        RefreshUndoButtons();
        if (!scenario.Problems.IsEmpty) SetScenarioStatus(string.Join("  ·  ", scenario.Problems));
    }

    private void ExitSelection()
    {
        _selectTool.IsChecked = false;
        _compare.IsChecked = false;
        _relink = null;
        SelectElement(Guid.Empty, false);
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
    /// What the selection is on the chart: the step, its order, how it is drawn and what the automatic alignment did
    /// to it (and its illustration limits), so that a moved drawing is never mistaken for a rule.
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
        }, from < 0 ? "Objet déplacé (présentation seulement)." : "Étape déplacée : ordre d'exécution inchangé.");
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
        if (_current == null) return;
        if (_current.IndexOf(stepId) is var index && index < 0)
        {
            OpenObjectMenu(stepId, target);
            return;
        }
        if (OpenGroupMenu(stepId, target)) return;
        var step = _current.Steps[index];
        var dependents = _current.StepsReferring(stepId).Where(s => s.Id != stepId).Select(s => s.Name).ToList();
        if (_current.PositionRefers(stepId)) dependents.Add("position");
        bool confirm = _deleteStepPending == stepId;
        var element = StrategyElementRef.Step(stepId);
        bool dissociable = (StrategyElements.Capabilities(_current, element) & StrategyElementCapabilities.Dissociate) != 0;
        // Refonte §16: the essential actions of a step; its order of execution is an input, framing and display
        // are in the toolbar (their reference place), the pattern commands are listed flat (no cascade).
        var items = new List<object>
        {
            Item("Modifier…", () => { if (!Busy()) EditStep(step, false); }),
            Item("Dupliquer", () => DuplicateStep(stepId), _step == null),
            MenuInput("Ordre d'exécution", OrderChoice(step, index)),
            Item("Dissocier (bougies libres)", () => { _selection = new([element]); DissociateSelection(); }, dissociable && _step == null),
            Item("Placer automatiquement", () => ChangeLayout(l => l.With(l.Step(stepId) with { StartNanoseconds = null, ShiftY = 0 }),
                "Position automatique rétablie.")),
            new Separator()
        };
        items.AddRange(LocalPatternItems(stepId, step));
        if (step.PatternId is Guid p && _patterns.ContainsKey(p))
            items.Add(Item("Créer une variante du pattern dans la bibliothèque", () => CreateVariant(stepId), _step == null));
        items.Add(new Separator());
        items.Add(Item(confirm ? $"Confirmer la suppression{(dependents.Count > 0 ? $" (références invalides : {string.Join(", ", dependents)})" : "")}"
            : "Supprimer…", () => RequestStepDeletion(step, dependents), _step == null));
        var menu = new ContextMenu { ItemsSource = items.ToArray() };
        target.ContextMenu = menu;
        menu.Open(target);
    }

    /// <summary>
    /// Right click on an empty place of the chart (refonte §16–17): only what depends on the clicked place, adding an
    /// object there. Framing, grid, alignment, detail, time compression and display settings are in the toolbar.
    /// </summary>
    private void ShowEmptyMenu(long time, decimal price)
    {
        bool has = _current != null;
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                Item("Ajouter des bougies libres", AddFreeCandles, _step == null),
                Item("Ajouter une étape ici", () => AddStepAt(time), has && _step == null)
            }.Concat(PatternConditionItems()).ToArray()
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
                Item("Retirer la position", RemovePosition, _current?.Position != null && _step == null)
            }
        };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
    }

    /// <summary>
    /// Order of execution as a drop-down list (refonte §18, « Placer après une étape »): first, or after any other step.
    /// The choice goes through the same move as the Manuel mode's reorderable cards.
    /// </summary>
    private ComboBox OrderChoice(StrategyStep step, int index)
    {
        var options = new List<(int, string)> { (0, "En premier") };
        for (int i = 0; i < _current!.Steps.Length; i++)
        {
            if (i == index) continue;
            options.Add((i < index ? i + 1 : i, $"Après « {i + 1} · {_current.Steps[i].Name} »"));
        }
        var box = Choice("StepOrderInput", options, index, target => MoveStep(step, target));
        // The current place: after the previous step (or first).
        box.SelectedIndex = index == 0 ? 0 : options.FindIndex(o => o.Item1 == index);
        box.IsEnabled = _step == null && _current.Steps.Length > 1;
        return box;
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
        if (Scenario?.Step(stepId)?.Candle(barsAgo) == null || OpenGroupMenu(stepId, _chart)) return;
        var menu = new ContextMenu
        {
            ItemsSource = LocalCandleItems(stepId, barsAgo).DefaultIfEmpty(
                Item("Comparer à partir d'ici…", () => { _compare.IsChecked = true; })).ToArray()
        };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
    }

    // ───────────── trigger levels on the chart ─────────────

    /// <summary>
    /// A characteristic picked on the chart for a level of the trigger, <paramref name="ticks"/> signed ticks away
    /// (prices, not directions). Same command as the order ticket (<see cref="ApplyLevels"/>): the expression is
    /// stored, read at the last step, never the drawn price. Without a trigger, only the Stop Loss creates it, its
    /// direction deduced from where the level stands against the last close.
    /// </summary>
    internal string? SetTradeLevel(string level, StrategyScenarioPoint point, string name, int ticks = 0)
    {
        if (_current == null || Busy()) return "Terminez l'édition en cours.";
        var plan = _current.Position;
        if (plan == null && level != "SL")
        {
            const string message = "définissez d'abord le Stop Loss (il crée le déclencheur).";
            SetScenarioStatus($"{level} non défini : {message}");
            return message;
        }
        decimal? close = _current.Steps.IsEmpty ? null : Scenario?.Step(_current.Steps[^1].Id)?.Candles.LastOrDefault()?.Candle.Close;
        var direction = plan?.Direction ?? (close is decimal c && point.Value > c ? StrategyDirection.Short : StrategyDirection.Long);
        int against = direction == StrategyDirection.Long ? -1 : 1;
        var type = level == "Entry" || plan?.Entry == StrategyEntryKind.Limit ? OrderTicketType.Limit : OrderTicketType.Market;
        return level switch
        {
            "SL" => ApplyLevels(point, name, level, direction, type, ticks * against, null),
            "TP" => ApplyLevels(point, name, level, direction, type, null, -ticks * against),
            _ => ApplyLevels(point, name, level, direction, OrderTicketType.Limit, null, null, ticks)
        };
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
        // Refonte §16 and §18: the operator is a compact selector and the role a validation / invalidation switch;
        // modify (advanced editor) and delete stay commands. Every change keeps the node and its logical group.
        var current = link;
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                new MenuItem { Header = link.Text, IsEnabled = false },
                MenuInput("Opérateur", Segments("ComparisonOperatorInput", OperatorOptions, comparison.Operator,
                    op => EditComparison(current, c => c with { Operator = op }))),
                MenuInput("Rôle", Segments("ComparisonRoleInput", ConditionRoles, link.Invalidation, invalidation =>
                {
                    if (invalidation == current.Invalidation) return;
                    MoveComparison(current);
                    current = current with { Invalidation = invalidation };
                })),
                Item("Inverser les opérandes", () => SwapComparison(current)),
                Item("Remplacer l'opérande gauche…", () => BeginRelink(current, true)),
                Item("Remplacer l'opérande droit…", () => BeginRelink(current, false)),
                Item("Modifier dans l'éditeur…", () => { if (!Busy()) EditStep(found.Step, false); }),
                Item("Supprimer la comparaison", () => RemoveComparison(current))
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

    /// <summary>Waits for the characteristic that replaces one end of a drawn comparison (Échap cancels).</summary>
    internal void BeginRelink(StrategyScenarioLink link, bool left)
    {
        if (Busy() || Find(link) == null) return;
        _selectTool.IsChecked = false;
        _compare.IsChecked = false;
        _relink = (link, left);
        _chart.InvalidateVisual();
        SetScenarioStatus($"Cliquez la caractéristique qui remplace l'opérande {(left ? "gauche" : "droit")} de « {link.Text} » (Échap pour annuler).");
    }

    /// <summary>
    /// Moves one end of a comparison to another characteristic (refonte §19): same node, same operator, same logical
    /// group; the new reference is built and checked exactly as for a new comparison, and a refusal changes nothing.
    /// </summary>
    internal string? ReplaceComparisonEnd(StrategyScenarioLink link, bool left, (StrategyScenarioPoint Point, string Name) end)
    {
        if (Busy() || Find(link) is not { } found) return "Comparaison introuvable.";
        if (_current!.IndexOf(end.Point.StepId) < 0)
        {
            const string refusal = "un objet de bougies libre n'est pas une étape : créez d'abord une étape avec lui.";
            SetScenarioStatus("Modification refusée : " + refusal);
            return refusal;
        }
        StrategyTerm term;
        try { term = TermFor(end, found.Step); }
        catch (InvalidOperationException error)
        {
            SetScenarioStatus("Modification refusée : " + error.Message);
            return error.Message;
        }
        return EditComparison(link, c => left ? c with { Left = term } : c with { Right = term });
    }

    /// <summary>Swaps the operands, the operator being mirrored so that the comparison keeps its meaning.</summary>
    internal string? SwapComparison(StrategyScenarioLink link) => EditComparison(link, StrategyComparisonEditing.Swap);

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

    /// <summary>Commands on a picked level, shared by the candle characteristics and the drawing menu.</summary>
    private IEnumerable<object> LevelItems(StrategyScenarioPoint point, string name)
    {
        bool hasPlan = _current?.Position != null;
        yield return new MenuItem
        {
            Header = $"{Scenario?.Step(point.StepId)?.Name} · {Reference(point, name)} = {point.Value:0.##}", IsEnabled = false
        };
        yield return Item("Comparer à partir d'ici", () => { _compare.IsChecked = true; Picked(point, name); });
        // Refonte §20: the main chart's order ticket, on this dynamic reference.
        yield return Item("Définir le SL…", () => OpenLevelTicket("SL", point, name), _current != null);
        yield return Item("Définir le TP…", () => OpenLevelTicket("TP", point, name), hasPlan);
        yield return Item("Définir une entrée limite…", () => OpenLevelTicket("Entry", point, name), hasPlan);
    }

    private static string Reference(StrategyScenarioPoint point, string name) =>
        point.DrawingId != null ? point.Annotation.Label : PatternExpressionSyntax.Reference(true, point.BarsAgo, name);

    private void Picked(StrategyScenarioPoint point, string name)
    {
        if (_relink is { } relink)
        {
            _relink = null;
            ReplaceComparisonEnd(relink.Link, relink.Left, (point, name));
            return;
        }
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
            var menu = new ContextMenu { ItemsSource = LevelItems(point, name).ToArray() };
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

    /// <summary>
    /// Second characteristic picked (refonte §19): a compact selector offers every supported operator (the one that is
    /// true on the drawn candles first) and the validation / invalidation choice, then creates the comparison through
    /// the same command as the step editor.
    /// </summary>
    private void ChooseOperator((StrategyScenarioPoint Point, string Name) left, (StrategyScenarioPoint Point, string Name) right)
    {
        decimal a = left.Point.Value, b = right.Point.Value;
        string op = a > b ? ">" : a < b ? "<" : "==";
        bool invalidation = false;
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                new MenuItem { Header = $"{Reference(left.Point, left.Name)} ? {Reference(right.Point, right.Name)}", IsEnabled = false },
                MenuInput("Opérateur", Segments("NewComparisonOperatorInput", OperatorOptions, op, chosen => op = chosen)),
                MenuInput("Rôle", Segments("NewComparisonRoleInput", ConditionRoles, false, chosen => invalidation = chosen)),
                Item("Créer la comparaison", () => AddComparison(left, op, right, invalidation)),
                Item("Annuler", () => SetScenarioStatus("Comparaison abandonnée."))
            }
        };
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
        if (li < 0 || ri < 0)
        {
            // A free candle object has no step: a comparison of its own candles joins its pattern conditions.
            if (left.Point.StepId == right.Point.StepId && !invalidation && LocalStep(left.Point.StepId, out var free, out _) &&
                TryAddLocalPatternComparison(free, left, op, right, out var error)) return error;
            return Refuse(li < 0 && ri < 0 && left.Point.StepId == right.Point.StepId
                ? "un objet de bougies libre n'a que des conditions de pattern (validation, mêmes bougies)."
                : "un objet de bougies libre n'est pas une étape : créez d'abord une étape avec lui (sélection → « Créer une étape »).");
        }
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
