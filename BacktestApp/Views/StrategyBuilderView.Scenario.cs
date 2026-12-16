using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Timeframes;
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
        Name = "ScenarioComparisonFilterInput", ItemsSource = new[] { "Toutes les comparaisons", "Comparaisons de l'étape", "Aucune comparaison" },
        SelectedIndex = 0, Margin = new Thickness(3)
    };
    private readonly CheckBox _detailed = new() { Content = "Détaillé", Name = "ScenarioDetailInput", IsChecked = true, Margin = new Thickness(3) };
    private readonly NumericUpDown _priceOffset = new()
    {
        Name = "ScenarioPriceOffsetInput", Minimum = -1_000_000, Maximum = 1_000_000, Increment = 100, Value = 0, Width = 130,
        Margin = new Thickness(3), FormatString = "0.##"
    };
    private Button? _undo, _redo;
    private readonly Stack<Snapshot> _undoStack = new();
    private readonly Stack<Snapshot> _redoStack = new();
    private readonly Dictionary<(Guid, DateTimeOffset), GeometryResult> _solved = [];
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

    private Control ScenarioPanel()
    {
        _undo = ButtonFor("↶ Annuler", Undo, "ScenarioUndoButton");
        _redo = ButtonFor("↷ Rétablir", Redo, "ScenarioRedoButton");
        var toolbar = new WrapPanel
        {
            Children =
            {
                ButtonFor("+ Étape", AddStepFromChart, "ScenarioAddStepButton"),
                PatternLibraryButton(),
                _compare,
                ButtonFor("Déclencheur", EditPosition, "ScenarioTriggerButton"),
                _undo, _redo,
                ButtonFor("Tout afficher", () => _chart.FitAll(), "ScenarioFitButton"),
                ButtonFor("Centrer l'étape", () => { if (_selectedStep is Guid id) _chart.FitStep(id); }, "ScenarioFitStepButton"),
                ButtonFor("Centrer le RR", () => _chart.FitTrade(), "ScenarioFitTradeButton"),
                ButtonFor("Réinitialiser l'aperçu", ResetPreview, "ScenarioResetButton"),
                ButtonFor("Simuler", Simulate, "ScenarioSimulateButton"),
                ButtonFor("Construction", () => { _simulated = false; RefreshScenario(); }, "ScenarioConstructionButton"),
                _timeAxis, _comparisonFilter, _detailed,
                new TextBlock { Text = "Référence de prix", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) },
                _priceOffset
            }
        };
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
        _priceOffset.ValueChanged += (_, _) => EditView(v => v with { PriceOffset = _priceOffset.Value ?? 0 }, rebuild: true);

        _chart.StepSelected += id => SelectStep(id, false);
        _chart.StepEditRequested += id => { if (_current?.Steps.FirstOrDefault(s => s.Id == id) is { } step && !Busy()) EditStep(step, false); };
        _chart.StepMenuRequested += ShowStepMenu;
        _chart.CandleMenuRequested += ShowCandleMenu;
        _chart.StepMoved += MoveStepGraphically;
        _chart.CandleEdited += RetouchCandle;
        _chart.CharacteristicPicked += CharacteristicPicked;
        _chart.KeyDown += (_, e) =>
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Z) { Undo(); e.Handled = true; }
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Y) { Redo(); e.Handled = true; }
            else if (e.Key == Key.F) { _chart.FitAll(); e.Handled = true; }
            else if (e.Key == Key.Escape) { _compare.IsChecked = false; e.Handled = true; }
        };

        var chartBorder = new Border { Child = _chart, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
        chartBorder[!Border.BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Color.Surface.Elevated");
        var panel = new DockPanel();
        DockPanel.SetDock(toolbar, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(_scenarioStatus, Avalonia.Controls.Dock.Bottom);
        panel.Children.Add(toolbar);
        panel.Children.Add(_scenarioStatus);
        panel.Children.Add(chartBorder);
        return panel;
    }

    private void SetScenarioStatus(string text) => _scenarioStatus.Text = text;

    // ───────────── layout and undo ─────────────

    private void LoadLayout()
    {
        _layout = _current == null ? null : _layouts.Load(_current.Id);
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
        var key = (pattern.Sequence.Id, _patternVersions.GetValueOrDefault(pattern.Sequence.Id));
        if (!_solved.TryGetValue(key, out var result))
            _solved[key] = result = PatternGeometrySolver.Solve(pattern.Sequence, PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions));
        return result;
    }

    private string NameOf(Guid id)
    {
        var scope = new StrategyEditorScope(_presets, _patterns, _current?.Steps.Select(s => s.Info).ToArray() ?? [], Frames?.BaseSeconds);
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
            card.BorderThickness = new Thickness(card.Tag is Guid tag && tag == id ? 2 : 1);
        if (id is Guid step && _body.Children.OfType<Border>().FirstOrDefault(b => b.Tag is Guid tag && tag == step) is { } selected)
            selected.BringIntoView();
    }

    // ───────────── step commands ─────────────

    private void AddStepFromChart()
    {
        if (_current == null || Busy()) return;
        EditStep(StrategyStep.New($"Étape {_current.Steps.Length + 1}"), true);
    }

    private Control PatternLibraryButton()
    {
        var button = new Button { Content = "+ Pattern…", Name = "ScenarioAddPatternButton", Margin = new Thickness(3) };
        button.Click += (_, _) =>
        {
            if (_current == null || Busy()) return;
            var flyout = new Flyout { Content = PatternGallery(), Placement = PlacementMode.BottomEdgeAlignedLeft };
            flyout.ShowAt(button);
        };
        return button;
    }

    /// <summary>Saved patterns as a grid of thumbnails drawn from their own candles (same renderer as Price Action Studio).</summary>
    internal Control PatternGallery()
    {
        var grid = new WrapPanel { Name = "ScenarioPatternGallery", MaxWidth = 640 };
        foreach (var pattern in _patterns.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var thumbnail = new PatternIllustrationControl(PatternAnnotationStyle.Thumbnail)
            {
                Illustration = new PatternIllustration(pattern.Sequence.Candles.OrderByDescending(c => c.BarsAgo).ToArray(), [],
                    pattern.Sequence.Candles.Count, null),
                Width = 132, Height = 74
            };
            var asStep = ButtonFor("Nouvelle étape", () => AddPatternStep(pattern), $"AddPatternStep_{pattern.Name}");
            var asCondition = ButtonFor("Condition de l'étape", () => AddPatternCondition(pattern), $"AddPatternCondition_{pattern.Name}");
            asCondition.IsEnabled = _selectedStep != null;
            grid.Children.Add(new Border
            {
                Margin = new Thickness(4), Padding = new Thickness(6), CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(ChartPalette.Surface),
                Child = new StackPanel
                {
                    Width = 140, Spacing = 2,
                    Children =
                    {
                        thumbnail,
                        new TextBlock { Text = pattern.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = $"{pattern.Sequence.Candles.Count} bougie(s) · {pattern.Rectangles.Length} dessin(s)", FontSize = 10 },
                        asStep, asCondition
                    }
                }
            });
        }
        if (grid.Children.Count == 0) grid.Children.Add(Muted("Aucun pattern enregistré : créez-en un dans Price Action Studio."));
        return new ScrollViewer { Content = grid, MaxHeight = 460 };
    }

    /// <summary>New step triggered by a saved pattern, referenced by identifier (the pattern itself is never copied).</summary>
    internal void AddPatternStep(PatternDocument pattern)
    {
        if (_current == null || Busy()) return;
        var step = StrategyStep.New(pattern.Name) with
        {
            PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event, Mode = StrategyEvaluationMode.OnBarClose
        };
        Change(_current.AddStep(step));
        _selectedStep = step.Id;
        ShowFlow();
        SetScenarioStatus($"Étape « {step.Name} » ajoutée : détection du pattern enregistré, sans copie de sa définition.");
    }

    /// <summary>
    /// Adds a pattern to the selected step as a supplementary condition: its latest occurrence must have the
    /// step's N as its own N. A step keeps a single trigger pattern, as in the engine.
    /// </summary>
    internal void AddPatternCondition(PatternDocument pattern)
    {
        if (_current == null || Busy() || _selectedStep is not Guid id || _current.Steps.FirstOrDefault(s => s.Id == id) is not { } step) return;
        var comparison = new StrategyComparison(
            StrategyTerm.OccurrenceField(new StrategyOccurrenceReference(pattern.Sequence.Id), StrategyObjectField.BarTime), "==",
            StrategyTerm.OpenOf());
        try { StrategyExpressionEvaluator.Check(comparison, _presets, step.Mode, ScopeFor(step).References); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            SetScenarioStatus($"Condition refusée : {error.Message}");
            return;
        }
        var updated = step with { Validation = step.Validation.And(StrategyCondition.Leaf(comparison)) };
        Change(_current.ReplaceStep(updated));
        ShowFlow();
        SetScenarioStatus($"Condition ajoutée à « {step.Name} » : pattern « {pattern.Name} » détecté sur N (AND avec les conditions existantes).");
    }

    private void MoveStepGraphically(Guid stepId, long start, decimal shift)
    {
        var before = _current?.Steps.Select(s => s.Id).ToArray();
        ChangeLayout(layout =>
        {
            var step = layout.Step(stepId);
            return layout.With(step with { StartNanoseconds = start, ShiftY = step.ShiftY + shift });
        }, "Étape déplacée : disposition seulement, conditions et ordre d'exécution inchangés.");
        if (Scenario is { } scenario && before != null)
        {
            var drawn = scenario.Steps.OrderBy(s => s.StartNanoseconds).Select(s => s.StepId).ToArray();
            if (!drawn.SequenceEqual(before))
                SetScenarioStatus("Étape déplacée. Attention : la position sur l'axe ne suit plus l'ordre d'exécution (flèches rouges) ; " +
                    "utilisez Monter/Descendre pour changer l'ordre réel.");
        }
    }

    private void RetouchCandle(Guid stepId, StrategyCandleEdit delta) => ChangeLayout(layout =>
    {
        var step = layout.Step(stepId);
        var edit = step.Edit(delta.BarsAgo);
        return layout.With(step.WithEdit(edit with
        {
            DeltaY = edit.DeltaY + delta.DeltaY, DeltaBody = edit.DeltaBody + delta.DeltaBody,
            DeltaUpperWick = edit.DeltaUpperWick + delta.DeltaUpperWick, DeltaLowerWick = edit.DeltaLowerWick + delta.DeltaLowerWick,
            Inverted = edit.Inverted ^ delta.Inverted
        }));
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

    private MenuItem Item(string header, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private void ShowStepMenu(Guid stepId)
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
                Item("Ajouter une bougie précédente", () => ChangeLayout(l => l.With(l.Step(stepId) with
                {
                    PreviousCandles = (Scenario?.Step(stepId)?.Candles.Length ?? 1)
                }), "Une bougie précédente de plus est affichée (illustration).")),
                Item("Réinitialiser l'aperçu", () => ChangeLayout(l => l.With(l.Step(stepId).ResetPreview()), "Aperçu de l'étape réinitialisé.")),
                Item(confirm ? $"Confirmer la suppression{(dependents.Count > 0 ? $" (références invalides : {string.Join(", ", dependents)})" : "")}"
                    : "Supprimer…", () => RequestStepDeletion(step, dependents), _step == null)
            }
        };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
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
                Item("Ajouter une bougie précédente", () => ChangeLayout(l => l.With(l.Step(stepId) with
                {
                    PreviousCandles = (Scenario?.Step(stepId)?.Candles.Length ?? 1)
                }), "Une bougie précédente de plus est affichée (illustration).")),
                Item("Comparer à partir d'ici…", () => { _compare.IsChecked = true; })
            }
        };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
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
            SetScenarioStatus(label + " · activez « Comparer » pour en faire une condition.");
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
            : _patterns.TryGetValue(step.PatternId ?? Guid.Empty, out var source)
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
